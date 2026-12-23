using System;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Frame lists run on the GPU (Docs/xslang/frame-lists.md §8): each call a dispatch in row order, each branch a
/// test step's word that gates the calls beneath it, results read by the tests after them, loops written out with their
/// counters passed, updates from many threads as atomics, and <c>Start</c> run only on a new world.
/// </summary>
[TestFixture]
public sealed class FrameListGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        enum Parity { Odd, Even };
        singleton Probe { uint ran; uint after; uint twice; uint never; uint nested; uint many; uint most; uint sum; uint starts; uint frames; uint odd; uint even; uint seen[4]; uint asked; }

        void Start() { Begin(); }
        void Frame()
        {
            Tick();
            if (Probe.ran == 0u) { Once(); After(); }
            Twice();
            Twice();
            if (Empty()) Never();
            for (uint d = 0; d < 3; d++)
            {
                Put(d);
                if (d != 1u) { if (Probe.frames > 1u) Nested(d); }
            }
            Count();
            switch (Which()) { case Parity.Odd: Odd(); break; default: Even(); break; }
        }

        void Begin() { Probe.starts++; }
        void Tick() { Probe.frames++; }
        void Once() { Probe.ran = 1u; }
        void After() { Probe.after++; }
        void Twice() { Probe.twice++; }
        [Threads(0)] bool Empty(uint i) { return true; }
        void Never() { Probe.never++; }
        [Threads(1)] void Put(uint i, uint k) { Probe.seen[k] += k + 10u; }
        [Threads(1)] void Nested(uint i, uint k) { Probe.nested += 1u << k; }
        [Threads(1000)] void Count(uint i)
        {
            uint at = Probe.many++;
            Probe.most = max(Probe.most, at);
            Probe.sum += at;
        }
        Parity Which() { Probe.asked++; return Probe.frames % 2u == 1u ? Parity.Odd : Parity.Even; }
        void Odd() { Probe.odd++; }
        void Even() { Probe.even++; }
        """;

    private enum Field { Ran, After, Twice, Never, Nested, Many, Most, Sum, Starts, Frames, Odd, Even, Seen }

    [Test]
    public void ARowRunsItsCallsUnderTheirBranches()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("frames.xs", Source)]);
        uint[] probe = FrameProbe.Run(plan, frames: 3, reloadAfter: 2);
        uint At(Field f) => probe[(int)f];

        Assert.That(At(Field.Frames), Is.EqualTo(3u));
        Assert.That(At(Field.Starts), Is.EqualTo(1u), "Start ran on the new world only, not after the reload that kept it");
        Assert.That((At(Field.Ran), At(Field.After)), Is.EqualTo((1u, 1u)), "a block runs whole though its first call changes its condition");
        Assert.That(At(Field.Twice), Is.EqualTo(6u), "a system called twice runs twice");
        Assert.That(At(Field.Never), Is.EqualTo(0u), "a bool from no threads is false");
        Assert.That(probe[(int)Field.Seen..((int)Field.Seen + 4)], Is.EqualTo(new[] { 30u, 33u, 36u, 0u }), "each round passes its counter");
        Assert.That(At(Field.Nested), Is.EqualTo(2u * (1u + 4u)), "nested branches in a loop, frames 2 and 3, rounds 0 and 2");
        Assert.That(At(Field.Many), Is.EqualTo(3000u));
        Assert.That(At(Field.Most), Is.EqualTo(2999u));
        Assert.That(At(Field.Sum), Is.EqualTo(2999u * 3000u / 2u), "each thread's f++ is its own value");
        Assert.That((At(Field.Odd), At(Field.Even)), Is.EqualTo((2u, 1u)), "a switch on an enum result, its default for what no case names");
    }

    [Test]
    public void AGatedCallKeepsItsArgsBatched()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("frames.xs", Source)]);
        Doll1Step[] steps = [.. plan.Doll1Steps.Where(s => !s.Name.StartsWith("spine_cpu", StringComparison.Ordinal))];
        Doll1Step[] ownArgs = [.. steps.Where(s => s.Args is not null)];
        Assert.That(ownArgs.Select(s => s.Name), Is.Empty, "no call pays a second dispatch for its args");
        Doll1Step never = steps.Single(s => s.Name.StartsWith("Never__", StringComparison.Ordinal));
        Assert.That(never.Batched, Is.True);
        Assert.That(never.Path, Is.EqualTo("Frame/Never"));
        Assert.That(SpineGraph.Nodes(plan), Does.Contain("Frame/Twice"));
        Assert.That(SpineGraph.Nodes(plan), Does.Contain("Frame/Put[d=2]"));
        Assert.That(steps.Count(s => s.Start is not null), Is.EqualTo(1));
        // A frame's dispatches: the clear of its result words, Tick, a test with Once and After, Twice twice, Empty with its
        // test and Never, three rounds of Put, two tests and Nested, then Count, and Which with its test, Odd and Even.
        Assert.That(steps.Count(s => s.Start is null), Is.EqualTo(1 + 1 + 3 + 2 + 3 + 3 * 4 + 1 + 4));
    }

    private const string Loops = """
        singleton Probe { uint seen; uint last; uint nested; uint held; }
        component Held { uint amount; }
        void Frame() { for (uint d = 2; d < 6; d++) Mark(d); for (uint r = 0; r < 2; r++) if (Probe.last > r) Rounds(); }
        void Rounds() { for (uint k = 1; k < 4; k++) { Nest(k); Hold(k); } }
        void Start() { cmd.Spawn(Held(10)); }
        void Hold(in Held h, uint k) { Probe.held += h.amount * k; }
        void Mark(uint d) { Probe.seen = Probe.seen * 10 + d; Probe.last = d; }
        [Threads(5)] void Nest(uint i, uint k) { if (i == 4) Probe.nested += k * k; }
        """;

    [Test]
    public void ALoopsCallsShareOneShaderAndKeepTheirNumbers()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("loops.xs", Loops)]);
        Doll1Step[] Of(string system) => [.. plan.Doll1Steps.Where(s => s.Name.StartsWith(system, StringComparison.Ordinal))];
        Assert.That(Of("Mark__").Select(s => s.FirstRound), Is.EqualTo(new uint[] { 2, 3, 4, 5 }));
        Assert.That(Of("Mark__").Select(s => s.Shader).Distinct().Count(), Is.EqualTo(1));
        Assert.That(Of("Nest__").Select(s => s.Shader).Distinct().Count(), Is.EqualTo(1));
        Assert.That(Of("Hold__").Select(s => s.Shader).Distinct().Count(), Is.EqualTo(1));
        Assert.That(FrameProbe.Run(plan, frames: 1), Is.EqualTo(new uint[] { 2345, 5, 28, 120 }));
    }
}
