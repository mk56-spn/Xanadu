using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Delayed events on the GPU (Docs/xslang/frame-lists.md §5.5): <c>cmd.EmitAfter</c> sends once, when the clock passes.</summary>
[TestFixture, NonParallelizable]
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
}
