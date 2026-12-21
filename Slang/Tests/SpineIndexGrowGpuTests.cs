using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>An index of more entities than a new world's has room for: it is built again in bigger buffers, and lookups find them all.</summary>
[TestFixture, NonParallelizable]
public sealed class SpineIndexGrowGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string World = """
        indexed component Team { uint team; }
        singleton Probe { uint evens; uint odds; uint teams; uint last; }

        [Threads(40000)] void SpawnOne(uint i) { cmd.Spawn(Team(i % 2)); }
        void Start() { SpawnOne(); }
        void Frame() { Count(); }
        void Count()
        {
            Probe.evens = indexCount<Team>(0);
            Probe.odds = indexCount<Team>(1);
            Probe.teams = indexValueCount<Team>();
            Probe.last = indexEntity<Team>(1, 19999).id;
        }
        """;

    [Test]
    public void AnIndexPastItsRoomIsBuiltAgainBigger() => FrameProbe.Play(SpineBackend.CompileFrames([("index.xs", World)]), world =>
    {
        uint[] probe = world.Run(6);
        Assert.That(probe[..3], Is.EqualTo(new[] { 20000u, 20000u, 2u }));
        Assert.That(probe[3], Is.Not.EqualTo(uint.MaxValue), "the last entity of team 1");
    });
}
