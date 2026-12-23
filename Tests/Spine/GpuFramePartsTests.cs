using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Spine.Device;
using Range = Xanadu.Spine.Device.GpuTimes.GpuRangeSample;

namespace Xanadu.Tests.Spine;

/// <summary>A frame timed over several command buffers reads as one: a part's time is in the groups it was recorded inside.</summary>
public sealed class GpuFramePartsTests
{
    private static Range At(int depth, string name, double ms) => new(depth, name, ms, 0, 0, Counted: false);

    private static List<Range> Host(int frame) => [At(1, $"frame {frame}", 2), At(2, "offscreen", 0), At(3, "stack a", 0), At(3, "stack b", 0), At(2, "canvas", 2)];

    private static List<Range> Part(int frame, string stack, double ms) =>
        [At(1, $"~frame {frame}", ms), At(2, "~offscreen", ms), At(3, $"~{stack}", ms), At(4, "steps", ms)];

    private static IEnumerable<string> Rows(IEnumerable<Range> ranges) => ranges.Select(range => $"{range.Depth} {range.Name} {range.Ms}");

    [Test]
    public void PartsGoIntoTheirGroupsInWhateverOrderTheyAreReadBack()
    {
        var parts = new GpuFrameParts();
        parts.Add(7, Part(7, "stack b", 4));
        parts.Add(7, Host(7));
        parts.Add(7, Part(7, "stack a", 1));
        Assert.That(parts.TryTake(out _, out _), Is.False, "a part may still come");

        parts.Add(8, Host(8));
        Assert.That(parts.TryTake(out long number, out List<Range> frame), Is.True);
        Assert.That(number, Is.EqualTo(7));
        Assert.That(Rows(frame), Is.EqualTo(new[]
        {
            "1 frame 7 7", "2 offscreen 5", "3 stack a 1", "4 steps 1", "3 stack b 4", "4 steps 4", "2 canvas 2",
        }));
        Assert.That(parts.TryTake(out _, out _), Is.False);
    }
}
