using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;

namespace Xanadu.Slang.Tests;

/// <summary>A <c>FixedStep</c> on the GPU (Docs/xslang/frame-lists.md §7.1): the same steps however long the frames are.</summary>
[TestFixture]
public sealed class FixedStepGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static uint[] Run(string source, IReadOnlyList<double> ends)
    {
        uint[] seen = [];
        FrameProbe.Play(SpineBackend.CompileFrames([("step.xs", source)]), probe => seen = probe.Run(ends));
        return seen;
    }

    private static float Float(uint word) => BitConverter.UInt32BitsToSingle(word);

    private const string Counts = """
        component Age { uint steps; }
        prefab Thing { Age; }
        event Tick { uint step; }
        event Begun { uint n; }
        singleton Probe { uint steps; uint inStep; uint wrong; uint inFrame; uint sum; uint begun; uint even; uint things; uint age; float time; float dt; float blend; uint begunLate; uint lost; }
        singleton Game { uint frame; uint shown; }

        void Start() { cmd.Emit(Begun(7u)); }
        void FixedStep()
        {
            Count();
            Listen();
            Begin();
            if (Probe.steps % 2u == 0u) Even();
            Make();
            Grow();
        }
        void Count() { Probe.steps++; Probe.time = time; Probe.dt = dt; cmd.Emit(Tick(Probe.steps)); }
        void Listen(Tick t) { Probe.inStep++; if (t.step != Probe.steps) Probe.wrong++; }
        void Begin(Begun b) { Probe.begun += b.n; if (Probe.steps != 1u) Probe.begunLate++; }
        void Even() { Probe.even++; }
        void Make() { cmd.Spawn(Thing); }
        void Grow(ref Age a) { a.steps++; }

        void Frame() { Turn(); Show(); Sum(); }
        void Turn() { Probe.things = 0u; Probe.age = 0u; Probe.blend = GameClock.blend; Probe.lost = GameClock.lost; }
        void Show(Tick t) { Probe.inFrame++; Probe.sum += t.step; if (t.step != ++Game.shown) Probe.wrong++; }
        void Sum(in Age a) { Probe.things++; Probe.age += a.steps; }
        """;

    private static IEnumerable<TestCaseData> Frames()
    {
        yield return new TestCaseData(WorldRuns.Even(240, 0.25)).SetArgDisplayNames("240 fps");
        yield return new TestCaseData(WorldRuns.Even(480, 0.25)).SetArgDisplayNames("480 fps");
        yield return new TestCaseData(WorldRuns.Even(60, 0.25)).SetArgDisplayNames("60 fps");
        yield return new TestCaseData(WorldRuns.Even(28, 0.25)).SetArgDisplayNames("28 fps");
        yield return new TestCaseData(WorldRuns.Uneven(3, 0.25)).SetArgDisplayNames("uneven");
    }

    [TestCaseSource(nameof(Frames))]
    public void EveryFrameTimeTakesTheSameSteps(double[] ends)
    {
        uint[] probe = Run(Counts, ends);
        // The first step stands for the moment the world began, and one more for each 1/240 s since.
        uint steps = 1u + (uint)Math.Floor(ends[^1] * 240 + 1e-3);
        Assert.Multiple(() =>
        {
            Assert.That(probe[0], Is.EqualTo(steps), "steps");
            Assert.That(probe[1], Is.EqualTo(steps), "each step reads its own event");
            Assert.That(probe[2], Is.Zero, "and none of another step's, in order in the frame too");
            Assert.That(probe[3], Is.EqualTo(steps), "the frame reads every step's");
            Assert.That(probe[4], Is.EqualTo(steps * (steps + 1) / 2));
            Assert.That((probe[5], probe[12]), Is.EqualTo((7u, 0u)), "the first step reads what Start sent, once");
            Assert.That(probe[6], Is.EqualTo(steps / 2), "a branch is worked out again each step");
            Assert.That(probe[7], Is.EqualTo(steps), "what a step spawned");
            Assert.That(probe[8], Is.EqualTo(steps * (steps + 1) / 2), "is there from that step on");
            Assert.That(Float(probe[9]), Is.EqualTo(steps / 240f).Within(1e-5f), "the time of a step is the game's");
            Assert.That(Float(probe[10]), Is.EqualTo(1f / 240f).Within(1e-7f));
            Assert.That(probe[13], Is.Zero, "no step was let go");
        });
    }

    [Test]
    public void ALongFrameIsCaughtUpWithAndAVeryLongOneLetGo()
    {
        uint[] caught = Run(Counts, [1 / 240.0, 0.4, .. Enumerable.Range(1, 60).Select(f => 0.4 + f / 240.0)]);
        Assert.That((caught[0], caught[13]), Is.EqualTo((1u + 156u, 0u)), "16 steps a frame until none are owed");
        uint[] dropped = Run(Counts, [1 / 240.0, 5, .. Enumerable.Range(1, 60).Select(f => 5 + f / 240.0)]);
        Assert.That(dropped[13], Is.EqualTo(5u * 240u - 240u).Within(2u), "steps past a second behind");
        Assert.That(dropped[0] + dropped[13], Is.EqualTo(1u + 5u * 240u + 60u));
    }

    [Test]
    public void TheClockStandsStillAndSlowsDown()
    {
        const string source = """
            singleton Probe { uint steps; uint frames; uint atPause; float time; }
            void FixedStep() { Count(); }
            void Count()
            {
                Probe.steps++;
                Probe.time = time;
                if (Probe.steps == 40u) GameClock.speed = 0.5;
                if (Probe.steps == 60u) GameClock.paused = true;
            }
            void Frame() { Turn(); }
            void Turn() { Probe.frames++; if (Probe.frames == 200u) { Probe.atPause = Probe.steps; GameClock.paused = false; } }
            """;
        uint[] probe = Run(source, WorldRuns.Even(240, 1));
        Assert.That(probe[2], Is.EqualTo(60u), "40 steps in 40 frames, 20 more in 40, then none");
        Assert.That(probe[0], Is.EqualTo(60u + 20u).Within(1u), "half speed again once it goes on");
        Assert.That(Float(probe[3]), Is.EqualTo(probe[0] / 240f).Within(1e-5f), "time only passes in steps");
    }

    [Test]
    public void AStepRateCanBeAskedFor()
    {
        const string source = """
            singleton Probe { uint steps; float dt; }
            [Rate(50)] void FixedStep() { Count(); }
            void Count() { Probe.steps++; Probe.dt = dt; }
            void Frame() { }
            """;
        uint[] probe = Run(source, WorldRuns.Even(240, 1));
        Assert.That((probe[0], Float(probe[1])), Is.EqualTo((51u, 1f / 50f)));
    }

    [Test]
    public void AWorldThatGrowsInAStepFinishesItAndTheRest()
    {
        // 20,000 spawns a step from a world that begins with room for few: playbacks are held and gone on with.
        const string source = """
            component Big { float4 a; float4 b; float4 c; float4 d; }
            component Age { uint steps; }
            prefab Thing { Big; Age; }
            singleton Probe { uint steps; uint things; uint age; }
            void FixedStep() { Make(); Grow(); Count(); }
            [Threads(20000)] void Make(uint i) { cmd.Spawn(Thing); }
            void Grow(ref Age a) { a.steps++; }
            void Count() { Probe.steps++; }
            void Frame() { Turn(); Sum(); }
            void Turn() { Probe.things = 0u; Probe.age = 0u; }
            void Sum(in Age a) { Probe.things++; Probe.age += a.steps; }
            """;
        uint[] probe = Run(source, [.. WorldRuns.Even(60, 0.1), .. Enumerable.Range(1, 12).Select(f => 0.1 + f * 1e-5)]);
        Assert.That(probe[0], Is.EqualTo(25u));
        Assert.That(probe[1], Is.EqualTo(25u * 20000u));
        Assert.That(probe[2], Is.EqualTo(20000u * 25u * 26u / 2u), "every step ran whole, in order");
    }

    [Test]
    public void AStepCannotReadWhatTheFrameSends()
    {
        const string source = """
            event Tick { uint n; }
            singleton Probe { uint n; }
            void FixedStep() { Listen(); }
            void Listen(Tick t) { Probe.n++; }
            void Frame() { Send(); }
            void Send() { cmd.Emit(Tick(1u)); }
            """;
        XsError error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("step.xs", source)]))!;
        Assert.That(error.Problem, Does.Contain("sends it in the frame, after every step"));
    }
}
