using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Debug;
using Range = Xanadu.Spine.Device.GpuTimes.GpuRangeSample;

namespace Xanadu.Tests.Spine;

/// <summary>F3's GPU pass times: per frame, in the order the passes are recorded, under the right group.</summary>
public sealed class SpineTimingsTests
{
    private readonly SpineTimings _timings = new();

    private static Range At(int depth, string name, double ms = 1) => new(depth, name, ms, 0, 0, Counted: false);

    private IEnumerable<string> Rows(params Range[][] frames)
    {
        _timings.Clear();
        foreach (Range[] frame in frames)
            _timings.Add(frame, "stack a");
        _timings.Roll(1f);
        return _timings.Rows.Select(row => $"{row.Depth} {row.Name}");
    }

    [Test]
    public void APassThatRunsAgainInAFrameAddsUp()
    {
        Range[] frame = [At(2, "stack a", 6), At(3, "playback", 1), At(3, "step", 2), At(3, "playback", 3)];
        Rows(frame, frame);

        GpuTimingRow playback = _timings.Rows.Single(row => row.Name == "playback");
        Assert.That((playback.LiveMs, playback.AvgMs), Is.EqualTo((4f, 4f)));
        Assert.That(playback.Heavy, Is.True);
    }

    [Test]
    public void APassInHalfTheFramesCostsHalfAsMuchPerFrame()
    {
        Rows([At(2, "stack a"), At(3, "sometimes", 2)], [At(2, "stack a")]);

        Assert.That(_timings.Rows[1].AvgMs, Is.EqualTo(1f));
    }

    [Test]
    public void PassesKeepTheOrderTheyRunInHoweverLateTheyFirstRun() => Assert.That(
        Rows(
            [At(2, "stack a"), At(3, "start"), At(4, "upload"), At(3, "playback"), At(3, "one"), At(3, "playback"), At(3, "end")],
            [At(2, "stack a"), At(3, "start"), At(4, "carry"), At(4, "upload"), At(3, "playback"), At(3, "one"), At(3, "playback"), At(3, "two"), At(3, "end")]),
        Is.EqualTo(new[] { "0 stack a", "1 start", "2 carry", "2 upload", "1 playback", "1 one", "1 two", "1 end" }));

    [Test]
    public void OnlyTheFollowedWorldsPassesCount() => Assert.That(
        Rows([At(2, "stack b"), At(3, "other"), At(2, "stack a"), At(3, "mine"), At(2, "canvas"), At(3, "late")]),
        Is.EqualTo(new[] { "0 stack a", "1 mine" }));
}
