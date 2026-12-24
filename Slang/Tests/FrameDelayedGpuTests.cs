using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Delayed events on the GPU (Docs/xslang/frame-lists.md §5.5): <c>cmd.EmitAfter</c> sends once, when the clock passes.</summary>
[TestFixture]
public sealed class FrameDelayedGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // The probe's clock is 1/240 s a frame. Receive sends its next one itself: a reader may delay what it reads.
    private const string Source = """
        event Due { uint step; uint value; }
        singleton Probe { uint steps; uint values; uint late; }

        void Start() { Send(); }
        void Send() { cmd.EmitAfter(20.0 / 240, Due(1, 7)); cmd.EmitAfter(60.0 / 240, Due(100, 0)); }
        void Frame() { Receive(); }
        void Receive(Due due)
        {
            Probe.steps += due.step;
            Probe.values += due.value;
            if (due.step == 1) cmd.EmitAfter(20.0 / 240, Due(10, due.value + 1));
        }
        """;

    [TestCase(10, 0u, 0u)]
    [TestCase(30, 1u, 7u)]
    [TestCase(50, 11u, 15u)]
    [TestCase(120, 111u, 15u)]
    public void AnEventArrivesOnceWhenItsTimeHasPassed(int frames, uint steps, uint values) =>
        FrameProbe.Play(SpineBackend.CompileFrames([("delayed.xs", Source)]), world =>
        {
            uint[] probe = world.Run(frames);
            Assert.That((probe[0], probe[1]), Is.EqualTo((steps, values)));
        });

    // Sent in a step, an event waits in the game's time and comes in a step: the same one at any frame rate.
    private const string Stepped = """
        event Due { uint value; }
        singleton Probe { uint sent; uint at; uint values; uint frames; }
        void FixedStep() { Send(); Receive(); }
        void Send() { if (GameClock.step % 12 == 5) { Probe.sent++; cmd.EmitAfter(7.5 / 240, Due(GameClock.step)); } }
        void Receive(Due due) { Probe.at += GameClock.step * GameClock.step; Probe.values += GameClock.step - due.value; }
        void Frame() { See(); }
        void See(Due due) { Probe.frames++; }
        """;

    [Test]
    public void OneSentInAStepComesInTheSameStepAtAnyFrameRate()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("stepped.xs", Stepped)]);
        uint[] Play(double[] ends)
        {
            uint[] seen = [];
            FrameProbe.Play(plan, world => seen = world.Run(ends));
            return seen;
        }
        uint[] fine = Play(WorldRuns.Even(240, 0.5));
        Assert.That((fine[0], fine[2], fine[3]), Is.EqualTo((10u, 80u, 10u)), "sent, 8 steps on each, and seen once by the frame");
        Assert.That(Play(WorldRuns.Even(30, 0.5)), Is.EqualTo(fine), "30 frames a second");
        Assert.That(Play(WorldRuns.Uneven(4, 0.5, 0.2)), Is.EqualTo(fine), "a stall");
    }
}
