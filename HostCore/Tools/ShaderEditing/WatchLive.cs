using System;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// BREAK WHEN: the condition watched on every frame the run goes on to (<see cref="WatchSearch"/>). A frame that doesn't follow
/// the last one watched (a way back, a frame run again) starts the watch again from the value there.
/// </summary>
internal sealed class WatchLive(WorldRun run)
{
    private WatchCondition? _condition;
    private SpineWatchRequest? _request;
    private int _next;

    public WatchCondition? Condition
    {
        get => _condition;
        set => (_condition, _request) = (value, null);
    }

    /// <summary>The moment the run was last put at: what became true up to it is passed, so PLAY goes on from there.</summary>
    public SpineMoment Passed { get; set; }

    /// <summary>What tape frame <paramref name="frame"/> is to watch.</summary>
    public SpineWatchRequest Before(int frame, Func<uint> number)
    {
        if (_request is null || frame != _next)
        {
            if (frame < Passed.Frame)
                Passed = SpineMoment.Start;
            _request = new SpineWatchRequest(number(), _condition!.Value.Target, _condition.Test, _condition.Literal, Passed, SpineMoment.End, true);
        }
        _next = frame + 1;
        return _request;
    }

    /// <summary>The first time the condition became true, once: null while it hasn't, or for a frame the tape no longer has.</summary>
    public SpineWatchRow? Hit(ReadOnlySpan<uint> outbox)
    {
        if (_request is not { } request || SpineWatch.Read(outbox, request.Number) is not { Rows: [var hit, ..] })
            return null;
        _request = null;
        return hit.At.Frame < run.Tape.Count ? hit : null;
    }
}
