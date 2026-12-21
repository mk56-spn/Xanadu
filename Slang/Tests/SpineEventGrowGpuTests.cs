using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Event streams grow dynamically when a frame emits past their declared capacity (SpineGrow, SpineEventPools).</summary>
[TestFixture, NonParallelizable]
public sealed class SpineEventGrowGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        event Ping[2] { uint value; }
        singleton Probe { uint sum; uint count; }

        void Frame() { Send(); Read(); }

        [Threads(10)] void Send(uint i)
        {
            cmd.Emit(Ping(i + 1u));
        }

        void Read(Ping p)
        {
            Probe.sum += p.value;
            Probe.count++;
        }
        """;

    [Test]
    public void AnEventStreamGrowsPastItsDeclaredCapacity() => FrameProbe.Play(SpineBackend.CompileFrames([("grow_events.xs", Source)]), world =>
    {
        // Early frames overflow Ping[2] and trigger asynchronous dynamic growth; once grown (capacity >= 16),
        // every subsequent frame delivers all 10 events cleanly without throwing.
        uint[] before = world.Run(10);
        uint[] after = world.Run(1);

        Assert.That(after[1] - before[1], Is.EqualTo(10u), "all 10 events delivered once grown");
        Assert.That(after[0] - before[0], Is.EqualTo(55u), "sum of 1..10");
    });
}
