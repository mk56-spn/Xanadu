using System;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Frame lists run on the GPU (Docs/xslang/frame-lists.md §9 step 3): each call a dispatch in row order, each branch a
/// test step's word that gates the calls beneath it, results read by the tests after them, loops written out with their
/// counters passed, updates from many threads as atomics, and <c>Start</c> run only on a new world.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameListGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        enum Parity { Odd, Even };
        singleton Probe { uint ran; uint after; uint twice; uint never; uint nested; uint many; uint most; uint sum; uint starts; uint frames; uint odd; uint even; uint seen[4]; }

        void Start() { Begin(); }
        void Frame(Probe p)
        {
            Tick();
            if (p.ran == 0u) { Once(); After(); }
            Twice();
            Twice();
            if (Empty()) Never();
            for (uint d = 0; d < 3; d++)
            {
                Put(d);
                if (d != 1u) { if (p.frames > 1u) Nested(d); }
            }
            Count();
            switch (Which()) { case Parity.Odd: Odd(); break; default: Even(); break; }
        }

        void Begin(ref Probe p) { p.starts++; }
        void Tick(ref Probe p) { p.frames++; }
        void Once(ref Probe p) { p.ran = 1u; }
        void After(ref Probe p) { p.after++; }
        void Twice(ref Probe p) { p.twice++; }
        [Threads(0)] bool Empty(uint i) { return true; }
        void Never(ref Probe p) { p.never++; }
        [Threads(1)] void Put(uint i, ref Probe p, uint k) { p.seen[k] += k + 10u; }
        [Threads(1)] void Nested(uint i, ref Probe p, uint k) { p.nested += 1u << k; }
        [Threads(1000)] void Count(uint i, ref Probe p)
        {
            uint at = p.many++;
            p.most = max(p.most, at);
            p.sum += at;
        }
        Parity Which(Probe p) { return p.frames % 2u == 1u ? Parity.Odd : Parity.Even; }
        void Odd(ref Probe p) { p.odd++; }
        void Even(ref Probe p) { p.even++; }
        """;

    private static readonly string Probe = FrameCompiler.SingletonBuffer("Probe");

    private enum Field { Ran, After, Twice, Never, Nested, Many, Most, Sum, Starts, Frames, Odd, Even, Seen }

    [Test]
    public void ARowRunsItsCallsUnderTheirBranches()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("frames.xs", Source)]);
        uint[] probe = Run(plan, frames: 3, reloadAfter: 2);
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
        Assert.That(steps.Count(s => s.Start), Is.EqualTo(1));
        // A frame's dispatches: the clear of its result words, Tick, a test with Once and After, Twice twice, Empty with its
        // test and Never, three rounds of Put, two tests and Nested, then Count, and Which with its test, Odd and Even.
        Assert.That(steps.Count(s => !s.Start), Is.EqualTo(1 + 1 + 3 + 2 + 3 + 3 * 4 + 1 + 4));
    }

    /// <summary>The probe after <paramref name="frames"/> frames, the plan loaded again keeping the world after <paramref name="reloadAfter"/>.</summary>
    private static uint[] Run(SpinePlan plan, int frames, int reloadAfter)
    {
        uint[] probe = [];
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Texture.Create2D(device, "spine:frames-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            byte[]? bytes = null;
            for (long run = 0; run < frames; run++)
            {
                if (run == reloadAfter)
                    world.Load(plan, keep: true);
                if (run == frames - 1)
                    world.Bridge.RequestBuffer(Probe);
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run);
                bytes ??= world.Bridge.TakeBuffer(Probe);
            }
            Assert.That(bytes, Is.Not.Null, "the probe came back");
            probe = MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
            return 0;
        });
        return probe;
    }
}
