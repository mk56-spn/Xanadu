using System;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// Reads the world meta header a finished frame copied back (Docs/xslang/spine.md §10.6): the gauges, any cap's error
/// word (thrown), the pool word (schedules a grow) and a pending playback kept for replay after the grow. A header
/// whose pool capacity isn't the world's is from a frame still in flight across a grow (or carry): it is ignored.
/// </summary>
internal sealed class SpineWorldFeedback(SpinePlan plan, SpinePools pools, SpineDrawStreams draws, SpineWorldGrowth growth)
{
    private int _step = -1, _round;

    public SpineWorldGauges? Gauges { get; private set; }

    /// <summary>A playback is kept in the world's scratch for replay; its recording step and round are known.</summary>
    public bool ReplayPending => _step >= 0;

    public void Read(uint[] header, long drainedRun = long.MaxValue)
    {
        Gauges = SpineWorldGauges.Read(plan, header, draws);
        draws.Took(header[SpineWorldLayout.DrawPeakWord], header[SpineWorldLayout.MeshletPeakWord]);
        ReadOnlySpan<uint> errors = header.AsSpan(0, SpineWorldLayout.ErrorWords);
        if (SpineWorldFullException.From(plan, errors, pools.PoolBytes, skipPool: true, skipEvents: true, skipBuffers: true) is { } full)
            throw full;
        // A frame still in flight when the world buffer was replaced reports the old pool capacity and pending word:
        // only a header for this world's bytes is news.
        if ((ulong)header[SpineWorldLayout.PoolBytesWord] != (ulong)pools.PoolBytes)
            return;
        if (errors[(int)SpineWorldCap.Pool] != 0)
            growth.Schedule(errors[(int)SpineWorldCap.Pool], pools.PoolBytes);
        if (errors[(int)SpineWorldCap.Events] != 0 && drainedRun >= pools.EventsGrownAtRun)
            pools.ScheduleEventGrow(errors[(int)SpineWorldCap.Events]);
        if (errors[(int)SpineWorldCap.Buffers] != 0 && drainedRun >= pools.BuffersGrownAtRun)
            pools.ScheduleBufferGrow(errors[(int)SpineWorldCap.Buffers]);
        if (header[SpineWorldLayout.PlaybackPendingWord] != 0u)
        {
            _step = checked((int)header[SpineWorldLayout.PlaybackStepWord]);
            _round = checked((int)header[SpineWorldLayout.PlaybackRoundWord]);
        }
    }

    public void CancelReplay() => _step = -1;

    /// <summary>Drops a pending playback and clears the GPU's pending marker (a snapshot put back replaces the world).</summary>
    public void DiscardReplay()
    {
        if (!ReplayPending)
            return;
        pools.Meta.ClearPlaybackPending();
        _step = -1;
    }

    /// <summary>The pending playback's step and round; clears the pending state as the replay is now recorded.</summary>
    public (uint Step, uint Round) TakeReplay()
    {
        (uint step, uint round) = ((uint)_step, (uint)_round);
        _step = -1;
        return (step, round);
    }
}
