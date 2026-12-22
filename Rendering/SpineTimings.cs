using System;
using System.Collections.Generic;
using Xanadu.Spine.Device;
using Xanadu.Ui.Systems.Debug;

namespace Xanadu.Rendering;

/// <summary>
/// The GPU passes of one world's frames, as a tree in the order they are recorded: each pass's ms per frame, all its
/// runs in a frame added up, over a short live window and a longer average one. A pass that ran in none of a window's
/// frames has no time (NaN).
/// </summary>
internal sealed class SpineTimings
{
    private const float LiveWindow = 0.1f;
    private const float AverageWindow = 1.0f;
    private const float HeavyShare = 0.25f;

    private struct Window
    {
        public double Ms;
        public bool Ran;

        public float Close(int frames)
        {
            float mean = Ran ? (float)(Ms / frames) : float.NaN;
            this = default;
            return mean;
        }
    }

    private sealed class Pass(string name, int depth)
    {
        public readonly string Name = name;
        public readonly int Depth = depth;
        public readonly List<Pass> Inner = [];
        public Window Live, Average;
        public float ShownLive = float.NaN, ShownAverage = float.NaN;

        /// <summary>The furthest inner pass this frame has reached in <see cref="Inner"/>: a new one goes in after it.</summary>
        public int At;
    }

    private readonly List<GpuTimingRow> _rows = [];
    private readonly List<Pass> _open = [];
    private Pass? _root;
    private int _liveFrames, _averageFrames;
    private float _liveClock, _averageClock;

    public IReadOnlyList<GpuTimingRow> Rows => _rows;

    /// <summary>
    /// Adds one frame's passes, those inside the group named <paramref name="root"/>, or with none, inside the first
    /// stack's group. A frame without the group (the world is paused) isn't counted.
    /// </summary>
    public void Add(ReadOnlySpan<GpuTimes.GpuRangeSample> ranges, string? root)
    {
        int start = 0;
        while (start < ranges.Length && !IsRoot(ranges[start].Name, root))
            start++;
        // A frame that counted invocations ran slower for it, so its times aren't what a frame costs.
        if (start == ranges.Length || ranges[start].Counted)
            return;

        int depth = ranges[start].Depth;
        if (_root?.Name != ranges[start].Name)
        {
            Clear();
            _root = new Pass(ranges[start].Name, 0);
        }
        _open.Clear();
        Open(_root, ranges[start].Ms);
        for (int i = start + 1; i < ranges.Length && ranges[i].Depth > depth; i++)
        {
            int inner = Math.Min(ranges[i].Depth - depth, _open.Count);
            _open.RemoveRange(inner, _open.Count - inner);
            Open(Inside(_open[^1], ranges[i].Name), ranges[i].Ms);
        }
        _liveFrames++;
        _averageFrames++;
    }

    /// <summary>Closes the windows that have run their time and writes the rows again.</summary>
    public void Roll(float delta)
    {
        _liveClock += delta;
        _averageClock += delta;
        bool live = _liveClock >= LiveWindow && _liveFrames > 0;
        bool average = _averageClock >= AverageWindow && _averageFrames > 0;
        if (_root is null || !live && !average)
            return;

        _rows.Clear();
        Close(_root, live, average);
        if (live)
            (_liveClock, _liveFrames) = (0f, 0);
        if (average)
            (_averageClock, _averageFrames) = (0f, 0);
    }

    public void Clear()
    {
        _rows.Clear();
        _open.Clear();
        _root = null;
        (_liveFrames, _averageFrames) = (0, 0);
        (_liveClock, _averageClock) = (0f, 0f);
    }

    private static bool IsRoot(string name, string? root) =>
        root is null ? name.StartsWith("stack ", StringComparison.Ordinal) : name == root;

    private void Open(Pass pass, double ms)
    {
        pass.At = -1;
        pass.Live.Ms += ms;
        pass.Average.Ms += ms;
        pass.Live.Ran = pass.Average.Ran = true;
        _open.Add(pass);
    }

    private static Pass Inside(Pass outer, string name)
    {
        int at = outer.Inner.FindIndex(pass => pass.Name == name);
        if (at < 0)
        {
            at = outer.At + 1;
            outer.Inner.Insert(at, new Pass(name, outer.Depth + 1));
        }
        // A pass that runs again (playback) doesn't take the place back to where it first ran.
        outer.At = Math.Max(outer.At, at);
        return outer.Inner[at];
    }

    private void Close(Pass pass, bool live, bool average)
    {
        if (live)
            pass.ShownLive = pass.Live.Close(_liveFrames);
        if (average)
            pass.ShownAverage = pass.Average.Close(_averageFrames);
        bool heavy = pass.Depth > 0 && pass.ShownAverage >= _root!.ShownAverage * HeavyShare;
        _rows.Add(new GpuTimingRow(pass.Depth, pass.Name, pass.ShownLive, pass.ShownAverage, heavy));
        foreach (Pass inner in pass.Inner)
            Close(inner, live, average);
    }
}
