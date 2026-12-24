using System;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// Reads the world meta header a finished frame copied back (Docs/xslang/spine.md §10.6): the gauges, any cap's error
/// word nothing answers (thrown), what is nearly full (made bigger for the next frame), and a held playback, with what
/// it asks room for. A header from a frame recorded before the world was last let go says nothing new of a hold.
/// </summary>
internal sealed class SpineWorldFeedback(SpinePlan plan, SpinePools pools, SpineDrawStreams draws, SpineWorldGrowth growth, SpineStepRounds rounds)
{
    private (uint Step, uint Round, uint Phase)? _held;
    private long _releasedAt;

    public SpineWorldGauges? Gauges { get; private set; }

    /// <summary>A playback is held in the world; the step and round it was recorded in are known.</summary>
    public bool ReplayPending => _held is not null;

    public void Read(uint[] header, long drainedRun = long.MaxValue)
    {
        Gauges = SpineWorldGauges.Read(plan, header, draws, pools);
        draws.Took(header[SpineWorldLayout.DrawPeakWord], header[SpineWorldLayout.MeshletPeakWord]);
        ReadOnlySpan<uint> errors = header.AsSpan(0, SpineWorldLayout.ErrorWords);
        if (SpineWorldFullException.From(plan, pools.Tables, errors) is { } full)
            throw full;
        pools.Reported(header, drainedRun);
        rounds.Read(header);
        if (header[SpineWorldLayout.HeldWord] == 0u || drainedRun < _releasedAt)
            return;
        if (errors[(int)SpineWorldCap.Pool] is > 0u and var bytes)
            growth.Schedule(bytes, pools.PoolBytes);
        pools.MakeRoom(errors);
        _held = (header[SpineWorldLayout.PlaybackStepWord], header[SpineWorldLayout.PlaybackRoundWord], header[SpineWorldLayout.PlaybackPhaseWord]);
    }

    /// <summary>The held playback goes on in frame <paramref name="run"/>, which has made the room it asked for.</summary>
    public void Release(long run)
    {
        pools.Meta.Release();
        _releasedAt = run;
    }

    /// <summary>Frame <paramref name="run"/> starts the world over: what the frames before it held is gone.</summary>
    public void Drop(long run) => (_held, _releasedAt) = (null, run);

    /// <summary>The held playback's step, round and phase, now that the frame that goes on with it is recorded.</summary>
    public (uint Step, uint Round, uint Phase) TakeReplay()
    {
        (uint, uint, uint) held = _held!.Value;
        _held = null;
        return held;
    }
}
