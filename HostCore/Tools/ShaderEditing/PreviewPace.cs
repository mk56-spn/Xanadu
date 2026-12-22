using System;
using System.Collections.Generic;
using Xanadu.Core;
using Xanadu.Rendering;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// How often a preview may run a frame, so none, however heavy, takes the editor down with it. The editor and the preview
/// share one GPU queue, so an editor frame that also runs the preview takes as long as the preview does. While the
/// preview's own GPU time (<see cref="GpuTimes"/>, the scope of its stack) stays within the frame's budget
/// (<see cref="FrameTarget"/>) it runs in every editor frame. Past it, it is <see cref="Held"/> back: the editor draws
/// frames without it in between, more of them the longer one of its frames takes, and while the editor is typed into or
/// scrolled (<see cref="Yield"/>) it waits. A preview's clock covers the time it was held back, so it keeps its speed.
/// </summary>
internal sealed class PreviewPace : IDisposable
{
    /// <summary>Past the budget by this much a preview is held back; back under the budget it is let go.</summary>
    private const double Slack = 1.2;

    /// <summary>Editor time given back for each ms a preview's frame is over the budget, and how many ms add as much again.</summary>
    private const double Rest = 3, RestGrowsMs = 40;

    /// <summary>How long after a key or the wheel the editor keeps the GPU to itself, for a preview whose frames are long enough to be felt.</summary>
    private const double YieldSeconds = 0.25, FeltMs = 1000.0 / 120;

    /// <summary>The frames whose median is the cost: one slow frame (another program on the GPU) holds nothing back.</summary>
    private const int Window = 5, Enough = 3;

    /// <summary>A timing that never came back is given up on after this long.</summary>
    private const double LostSeconds = 1;

    private readonly List<double> _costs = [];
    private string _stack = "", _effect = "";
    private double _since, _yields;

    /// <summary>A frame ran whose timing hasn't come back.</summary>
    private bool _unmeasured;

    public PreviewPace() => GpuTimes.FrameSampled += Sampled;

    /// <summary>What a frame of the preview takes on the GPU, in ms.</summary>
    public double CostMs { get; private set; }

    /// <summary>Whether the preview is too heavy to run in every editor frame.</summary>
    public bool Held { get; private set; }

    /// <summary>Whether frames may run back to back within one editor frame (<see cref="HostBurst"/>): known to be light.</summary>
    public bool Bursts => !GpuTimes.Enabled || (!Held && _costs.Count >= Enough);

    /// <summary>The time from one frame's start to the next's, in ms, while <see cref="Held"/>.</summary>
    public double PeriodMs => CostMs + (CostMs - FrameTarget.BudgetMs) * (Rest + CostMs / RestGrowsMs);

    /// <summary>The stack whose GPU scopes are the preview's.</summary>
    public void Follow(string stack)
    {
        string scope = GpuTimes.StackScope(stack);
        if (scope != _stack)
            (_stack, _effect) = (scope, "effect " + GpuTimes.ShortPath(stack));
    }

    /// <summary>New code: what it costs is measured afresh, one frame at a time at first. Until then the last cost stands.</summary>
    public void Restart()
    {
        _costs.Clear();
        _unmeasured = false;
    }

    /// <summary>The editor is being typed into or scrolled.</summary>
    public void Yield() => _yields = YieldSeconds;

    /// <summary>
    /// Once an editor frame: whether the preview may run one in it. <paramref name="hurried"/> frames (a step, a seek, RUN)
    /// are asked for as fast as they go, so they give the editor only as long as they take.
    /// </summary>
    public bool May(float delta, bool hurried = false)
    {
        _since += delta;
        _yields -= delta;
        bool waits = _costs.Count < Enough && _unmeasured && GpuTimes.Enabled && _since < LostSeconds;
        if (Held)
            waits |= _since * 1000 < (hurried ? CostMs * 2 : PeriodMs) || (_yields > 0 && CostMs > FeltMs);
        return !waits;
    }

    /// <summary>The preview runs a frame in this editor frame.</summary>
    public void Ran() => (_since, _unmeasured) = (0, true);

    private void Sampled(long number, ReadOnlySpan<GpuTimes.GpuRangeSample> ranges)
    {
        double ms = 0;
        int inside = -1;
        foreach (ref readonly GpuTimes.GpuRangeSample range in ranges)
        {
            if (range.Counted)
            {
                _unmeasured = false; // Slowed by counting its threads: the next one says.
                return;
            }
            if (inside >= 0 && range.Depth > inside)
                continue;
            inside = range.Name == _stack || range.Name == _effect ? range.Depth : -1;
            if (inside >= 0)
                ms += range.Ms;
        }
        if (ms > 0)
            Took(ms);
    }

    /// <summary>A frame of the preview took <paramref name="ms"/> on the GPU.</summary>
    internal void Took(double ms)
    {
        _unmeasured = false;
        if (_costs.Count == Window)
            _costs.RemoveAt(0);
        _costs.Add(ms);
        Span<double> sorted = stackalloc double[Window];
        sorted = sorted[.._costs.Count];
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_costs).CopyTo(sorted);
        sorted.Sort();
        CostMs = sorted[sorted.Length / 2];
        Held = CostMs > FrameTarget.BudgetMs * (Held ? 1 : Slack);
    }

    public void Dispose() => GpuTimes.FrameSampled -= Sampled;
}
