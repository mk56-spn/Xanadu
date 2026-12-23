using System;
using System.Collections.Generic;

namespace Xanadu.Spine.Device;

/// <summary>
/// Joins a frame's timed groups again when it was recorded in several command buffers (<see cref="GpuTimes.Part"/>): a
/// part starts with the groups that were open around it, marked <see cref="Mark"/>, and their time and what is inside goes
/// to those same groups of the frame's own buffer. Buffers are read back in any order, so a frame is whole once a later
/// one's own buffer has come.
/// </summary>
public sealed class GpuFrameParts
{
    /// <summary>In front of a group's name in a part: the group is one opened in another command buffer.</summary>
    public const char Mark = '~';

    private sealed class Frame
    {
        public List<GpuTimes.GpuRangeSample>? Own;
        public readonly List<List<GpuTimes.GpuRangeSample>> Parts = [];
    }

    private readonly SortedList<long, Frame> _frames = [];
    private long _taken = -1;

    /// <summary>Takes in one command buffer's groups, in the order they were recorded, the outermost first.</summary>
    public void Add(long number, List<GpuTimes.GpuRangeSample> ranges)
    {
        // Read back after its frame was taken: too late to count.
        if (ranges.Count == 0 || number <= _taken)
            return;
        if (!_frames.TryGetValue(number, out Frame? frame))
            _frames.Add(number, frame = new Frame());
        if (ranges[0].Name[0] == Mark)
            frame.Parts.Add(ranges);
        else
            frame.Own = ranges;
    }

    /// <summary>The oldest frame that is whole, its parts joined in; false when there is none.</summary>
    public bool TryTake(out long number, out List<GpuTimes.GpuRangeSample> ranges)
    {
        (number, ranges) = (-1, []);
        while (_frames.Count > 1 && LaterCame())
        {
            Frame frame = _frames.Values[0];
            _taken = number = _frames.Keys[0];
            _frames.RemoveAt(0);
            if (frame.Own is not { } own)
                continue;
            foreach (List<GpuTimes.GpuRangeSample> part in frame.Parts)
                Join(own, part);
            ranges = own;
            return true;
        }
        return false;
    }

    private bool LaterCame()
    {
        for (int i = 1; i < _frames.Count; i++)
            if (_frames.Values[i].Own is not null)
                return true;
        return false;
    }

    private static void Join(List<GpuTimes.GpuRangeSample> own, List<GpuTimes.GpuRangeSample> part)
    {
        int within = -1, end = own.Count, taken = 0;
        for (; taken < part.Count && part[taken].Name[0] == Mark; taken++)
        {
            GpuTimes.GpuRangeSample more = part[taken];
            int at = Find(own, within + 1, end, more.Depth, more.Name.AsSpan(1));
            if (at < 0)
                break;
            GpuTimes.GpuRangeSample was = own[at];
            own[at] = was with
            {
                Ms = was.Ms + more.Ms, Fragments = was.Fragments + more.Fragments, Threads = was.Threads + more.Threads,
                Counted = was.Counted || more.Counted,
            };
            (within, end) = (at, EndOf(own, at));
        }
        own.InsertRange(end, part.GetRange(taken, part.Count - taken));
    }

    /// <summary>The group of this name in own[from..to]; the layer cuts a long name short, a marked one sooner.</summary>
    private static int Find(List<GpuTimes.GpuRangeSample> own, int from, int to, int depth, ReadOnlySpan<char> name)
    {
        for (int i = from; i < to; i++)
            if (own[i].Depth == depth && own[i].Name.AsSpan().StartsWith(name, StringComparison.Ordinal))
                return i;
        return -1;
    }

    private static int EndOf(List<GpuTimes.GpuRangeSample> own, int at)
    {
        int end = at + 1;
        while (end < own.Count && own[end].Depth > own[at].Depth)
            end++;
        return end;
    }
}
