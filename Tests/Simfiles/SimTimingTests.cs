using System.Collections.Generic;
using NUnit.Framework;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Tests.Simfiles;

/// <summary>Timing segments in rows, and the negative tempos and stops of older files as the warps they were.</summary>
[TestFixture]
public sealed class SimTimingTests
{
    private static IReadOnlyList<SimSegment> Segments(string bpms, string stops = "", string delays = "", string warps = "")
    {
        var problems = new List<string>();
        var tags = new Dictionary<string, string> { ["BPMS"] = bpms, ["STOPS"] = stops, ["DELAYS"] = delays, ["WARPS"] = warps };
        SimTiming timing = SimTiming.Read(tags, problems);
        Assert.That(problems, Is.Empty);
        return timing.Segments;
    }

    private static SimSegment Bpm(int row, float value) => new(row, SimSegmentKind.Bpm, value);

    private static SimSegment Stop(int row, float seconds) => new(row, SimSegmentKind.Stop, seconds);

    private static SimSegment Warp(int row, float rows) => new(row, SimSegmentKind.Warp, rows);

    [Test]
    public void SegmentsAreOrderedByRowThenByWhatAppliesFirst() =>
        Assert.That(
            Segments(bpms: "8=90,0=120", stops: "8=0.5,0.333=1", delays: "8=0.25", warps: "8=2"),
            Is.EqualTo(new[]
            {
                Bpm(0, 120), Stop(16, 1),
                Bpm(384, 90), new SimSegment(384, SimSegmentKind.Delay, 0.25f), Stop(384, 0.5f), Warp(384, 96),
            }));

    // 60 a minute to beat 4, 120 after; a second's stop on beat 6; a warp from beat 8 to 10. The music starts on beat 1.
    [TestCase(0f, 1f)]
    [TestCase(3f, 4f)]
    [TestCase(4f, 6f)]
    [TestCase(4.5f, 6f)]
    [TestCase(5.5f, 7f)]
    [TestCase(6.5f, 11f)]
    public void ABeatIsFoundFromTheMusicsSeconds(float seconds, float beat) =>
        Assert.That(new SimTiming(1, Segments("0=60,4=120", stops: "6=1", warps: "8=2")).BeatAt(seconds), Is.EqualTo(beat).Within(1e-4f));

    [Test]
    public void TheFirstTempoHoldsFromTheStart() =>
        Assert.That(Segments("2=150,4=100"), Is.EqualTo(new[] { Bpm(0, 150), Bpm(192, 100) }));

    // 120 BPM makes up half a second in one beat.
    [Test]
    public void AStopBelowZeroWarpsUntilTimeCatchesUp() =>
        Assert.That(Segments("0=120", "4=-0.5"), Is.EqualTo(new[] { Bpm(0, 120), Warp(192, 48) }));

    // Four beats back, and four more at the same speed to get where it was.
    [Test]
    public void ATempoBelowZeroWarpsUntilTimeCatchesUp() =>
        Assert.That(Segments("0=120,4=-120,8=120"), Is.EqualTo(new[] { Bpm(0, 120), Warp(192, 384) }));

    [Test]
    public void ATempoTooFastToTakeTimeWarpsToTheNextOne() =>
        Assert.That(Segments("0=120,4=99999999,8=60,12=90"), Is.EqualTo(new[]
        {
            Bpm(0, 120), Bpm(192, 60), Warp(192, 192), Bpm(576, 90),
        }));

    // A quarter second is still owed at beat 4.5; the stop pays it and holds for the rest.
    [Test]
    public void AStopThatOvershootsAWarpEndsItAndHoldsForTheRest()
    {
        var segments = Segments("0=120", "4=-0.5,4.5=0.75");
        Assert.That(segments, Is.EqualTo(new[] { Bpm(0, 120), Warp(192, 24), Stop(216, 0.5f) }));
    }

    [Test]
    public void AFileThatOpensRunningBackStillHasATempoAtItsFirstRow() =>
        Assert.That(Segments("0=-120,4=120"), Is.EqualTo(new[] { Bpm(0, 120), Warp(0, 384) }));

    [Test]
    public void AWarpNothingEndsGoesToTheLastRow() =>
        Assert.That(Segments("0=120,4=-60"), Is.EqualTo(new[] { Bpm(0, 120), Bpm(192, 60), Warp(192, 1 << 30) }));

    [Test]
    public void AFileWithNoTempoIsSaidAndPlaysAt60()
    {
        var problems = new List<string>();
        Assert.That(SimTiming.Read(new Dictionary<string, string>(), problems).Segments, Is.EqualTo(new[] { Bpm(0, 60) }));
        Assert.That(problems, Has.Count.EqualTo(1));
    }
}
