using System;
using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// FIND, BREAK WHEN and HISTORY on a running world (Docs/xslang/spine.md §12.5). A search runs the kept frames again from the
/// frame ring's snapshots (or from RESET) with the value watched after every step on the GPU (<see cref="SpineWatch"/>), a
/// stretch at a time: forwards for FIND's next, backwards for its last and for HISTORY, newest first. Then the world is put
/// at what was found, cut after the step that did it, and that rerun is checked to have done it again; or it goes back to
/// where it was. BREAK WHEN watches the live frames, and pauses and goes there the same way.
/// </summary>
/// <remarks>It starts and reads runs in <see cref="Tick"/>, once a host frame, so the IDE goes on meanwhile.</remarks>
internal sealed class WatchSearch(WorldRun run, IRunStage stage)
{
    private enum Doing { Nothing, Settling, Forwards, Backwards, Going, Returning }

    /// <summary>Frames a forward search runs before it looks at what was found.</summary>
    private const int Stretch = 480;

    /// <summary>More steps than any plan has: a moment after a whole frame.</summary>
    private const int Whole = 1 << 20;

    private static readonly InboxId<uint> Inbox = new(SpineWatch.Inbox);
    private static readonly OutboxId<uint> Outbox = new(SpineWatch.Outbox);

    private readonly WorldRewind _rewind = new(run, stage);
    private SpinePlan? _plan;
    private uint[] _streams = [];
    private uint _number;

    private Doing _doing;
    /// <summary>What a frame is sent now, the first tape frame it is for (those before ran already) and the last run it went with.</summary>
    private SpineWatchRequest? _request;
    private int _next;
    private long _sentRun;

    /// <summary>The search: its condition or its history's list, which way, where it began, and how far it goes.</summary>
    private WatchCondition? _condition;
    private WatchHistory? _listing;
    private bool _back;
    private (int Frame, int? Cut) _origin;
    private SpineMoment _limit;
    private int _start, _end, _tapeCount;
    private bool _retried;

    /// <summary>Where the world is being put, and what must happen there again.</summary>
    private SpineWatchRow? _goal;
    private string _goalName = "";

    private readonly WatchLive _live = new(run);

    /// <summary>BREAK WHEN's condition; null while none is waited for.</summary>
    public WatchCondition? Armed => _live.Condition;
    public WatchHistory? History { get; private set; }
    public bool Busy => _doing != Doing.Nothing;

    /// <summary>What the last ask came to, or what is wrong with it.</summary>
    public (string Text, bool Good) Message { get; private set; } = ("", true);

    /// <summary>What a search is at, for the panel; null while none runs.</summary>
    public string? Progress => _doing switch
    {
        Doing.Nothing => null,
        Doing.Settling => "starting",
        Doing.Forwards => $"searching frame {Shown(run.Tape.Position - 1)} of {Shown(_tapeCount - 1)}",
        Doing.Backwards => $"searching back, frame {Shown(run.Tape.Position - 1)} in {Shown(_start)} to {Shown(_end - 1)}",
        Doing.Going => $"going to frame {Shown(_goal!.At.Frame)}, now at {Shown(run.Tape.Position - 1)}",
        _ => $"going back to frame {Shown(_origin.Frame)}",
    };

    /// <summary>A tape frame's number as the game's bar counts them: the frames run once it has.</summary>
    public long Shown(int frame) => frame + 1L + stage.Frame - run.Tape.Position;

    public float Seconds(int frame) => run.Tape.TimeAt(frame);

    /// <summary>Another plan runs: what was found and asked named the old one's steps. A condition armed is asked again.</summary>
    public void Forget()
    {
        Stop();
        (History, _plan) = (null, null);
        _live.Condition = null;
    }

    /// <summary>Goes to where <paramref name="condition"/> became true, last before the frame shown or (<paramref name="back"/> false) next after it.</summary>
    public void Find(WatchCondition condition, bool back) => Begin(condition, null, back);

    /// <summary>Lists <paramref name="value"/>'s changes up to the frame shown.</summary>
    public void ListChanges(WatchedValue value) => Begin(null, History = new WatchHistory(value), back: true);

    /// <summary>Lists the changes before those listed.</summary>
    public void ListOlder()
    {
        if (!Busy && History is { More: true, Reach: { } reach } history)
            Begin(null, History = new WatchHistory(history.Value) { Until = history.Rows is [.., var oldest] && oldest.At.Frame == reach ? oldest.At : new SpineMoment(reach, 0) }, back: true);
    }

    public void CloseHistory()
    {
        if (_listing is not null)
            Cancel();
        History = null;
    }

    /// <summary>Goes to change <paramref name="row"/> of the list, cut after the step that made it.</summary>
    public void GoTo(int row)
    {
        if (Busy || History is not { } history || row < 0 || row >= history.Rows.Count || !Ready())
            return;
        (_condition, _listing, _origin) = (null, null, (run.Tape.Position - 1, run.Cut));
        Hold();
        Go(history.Rows[row], history.Value.Target, SpineWatchTest.Changed, 0, history.Value.Name);
    }

    /// <summary>Pauses the run when <paramref name="condition"/> next becomes true; null lets it run on.</summary>
    public void Arm(WatchCondition? condition)
    {
        _live.Condition = run.Tape.Full ? null : condition;
        _live.Passed = new SpineMoment(run.Tape.Position - 1, Whole);
        Message = condition is null ? ("", true)
            : run.Tape.Full ? ("the tape is full, so a frame couldn't be gone back to: RESET first", false)
            : ($"the run pauses when {condition.Text} becomes true", true);
    }

    public void Say(string problem) => Message = (problem, false);

    /// <summary>Gives up the search and puts the world back where it began.</summary>
    public void Cancel()
    {
        if (!Busy || _doing == Doing.Returning)
            return;
        Finish("stopped");
    }

    private bool Ready()
    {
        string? problem = stage.Fault is not null ? "the world stopped: RESET first" : !run.Runs || run.Tape.Position == 0 ? "nothing has run yet"
            : run.Editing ? "the scene is held for editing: PLAY it first" : null;
        if (problem is not null)
            Say(problem);
        return problem is null;
    }

    private void Begin(WatchCondition? condition, WatchHistory? listing, bool back)
    {
        if (Busy || !Ready())
            return;
        (_condition, _listing, _back, _retried) = (condition, listing, back, false);
        Message = ("", true);
        Hold();
        run.Again();
        Watch(new SpineWatchRequest(0, Target, SpineWatchTest.Changed, 0, SpineMoment.Start, SpineMoment.End, false), 0);
        Now(Doing.Settling);
    }

    private SpineWatchTarget Target => _condition?.Value.Target ?? _listing!.Value.Target;

    private void Hold()
    {
        run.Holding = false;
        run.Pause();
    }

    private void Now(Doing doing) => (_doing, run.Searching) = (doing, doing != Doing.Nothing);

    private void Stop()
    {
        _request = null;
        Now(Doing.Nothing);
    }

    private void Watch(SpineWatchRequest request, int from) => (_request, _next, _sentRun) = (request with { Number = NextNumber() }, from, -1);

    private uint NextNumber() => _number = _number == uint.MaxValue ? 1 : _number + 1;

    /// <summary>Before run <paramref name="number"/> of the world: what this frame is to watch.</summary>
    public void Send(IGpuBridge bridge, SpinePlan plan, long number)
    {
        if (!SpineWatch.In(plan) || !Busy && Armed is null)
            return;
        if (_plan != plan)
            (_plan, _streams) = (plan, SpineWatch.StreamsOf(plan));
        // Read before the frame that answers, so it copies it out.
        bridge.ReadOutbox(Outbox);
        int frame = run.Tape.Position - 1;
        if (Busy)
        {
            // A held frame run again (something else in the IDE asked) was watched the first time.
            if (_request is not { } request || _doing != Doing.Settling && frame < _next)
                return;
            Write(bridge, request, frame);
            (_next, _sentRun) = (frame + 1, number);
            return;
        }
        Write(bridge, _live.Before(frame, NextNumber), frame);
    }

    private void Write(IGpuBridge bridge, SpineWatchRequest request, int frame) =>
        SpineWatch.Words(request, frame, _streams, bridge.WriteInbox(Inbox, SpineWatch.WordCount(_streams)));

    /// <summary>Once a host frame: takes in what the GPU found and starts what comes next.</summary>
    public void Tick(IGpuBridge bridge, SpinePlan plan)
    {
        if (!SpineWatch.In(plan))
            return;
        if (!Busy)
            WatchLive(bridge);
        else if (stage.Fault is not null || !run.Paused || _doing != Doing.Settling && run.Tape.Count != _tapeCount)
        {
            Say(stage.Fault is null ? "stopped: the run went another way" : "stopped: the world is full");
            Stop();
        }
        else if (_doing == Doing.Returning && !run.Pending)
        {
            _live.Passed = new SpineMoment(_origin.Frame, Whole);
            Stop();
        }
        else if (!run.Pending)
            Hear(bridge, plan);
    }

    /// <summary>The frames asked for have run: once the GPU's answer to the last is back, goes on from it.</summary>
    private void Hear(IGpuBridge bridge, SpinePlan plan)
    {
        if (_sentRun < 0 || bridge.OutboxFrame < _sentRun || _request is not { } request)
            return;
        if (SpineWatch.Read(bridge.ReadOutbox(Outbox), request.Number) is not { } report)
        {
            Finish("the world gave no answer", good: false);
            return;
        }
        if (_doing == Doing.Settling)
            Settled(report);
        else if (_doing == Doing.Forwards)
            LookForwards(report);
        else if (_doing == Doing.Backwards)
            LookBack(report);
        else
            Arrived(plan, report);
    }

    private void WatchLive(IGpuBridge bridge)
    {
        if (Armed is not { } armed)
            return;
        if (run.Tape.Full)
            Arm(armed);
        else if (_live.Hit(bridge.ReadOutbox(Outbox)) is { } hit)
            PauseAt(armed, hit);
    }

    private void PauseAt(WatchCondition armed, SpineWatchRow hit)
    {
        (_condition, _listing, _origin) = (armed, null, (run.Tape.Position - 1, run.Cut));
        Hold();
        Go(hit, armed.Value.Target, armed.Test, armed.Literal, armed.Text);
    }

    /// <summary>The world holds where the search began, and the value there is known.</summary>
    private void Settled(SpineWatchReport report)
    {
        (_origin, _tapeCount) = ((run.Tape.Position - 1, run.Cut), run.Tape.Count);
        if (_listing is not null)
            _listing.Follows = (report.State, report.Value);
        SpineMoment here = new(_origin.Frame, _origin.Cut + 1 ?? Whole);
        if (!_back)
        {
            if (_origin.Cut is null && run.Tape.Position >= _tapeCount)
                Finish("this is the tape's end: search back, or let BREAK WHEN wait for it", good: false);
            else if (_origin.Cut is not null && !_rewind.PutBack(_origin.Frame) && !_rewind.PutAtStart())
                Finish("nothing kept reaches this frame", good: false);
            else
            {
                _start = _origin.Frame;
                Watch(new SpineWatchRequest(0, Target, _condition!.Test, _condition.Literal, here, SpineMoment.End, true), run.Tape.Position);
                Now(Doing.Forwards);
                RunOn();
            }
            return;
        }
        // HISTORY counts the change that made the value shown; FIND's last is before where it stands.
        _limit = _listing is null ? here : _listing.Until ?? here with { Steps = here.Steps + 1 };
        _end = _limit.Frame + 1;
        if (!StretchBack(first: true))
            Finish("nothing kept reaches back from this frame", good: false);
    }

    /// <summary>The next frames of a forward search; all at once in a world too big to hold a copy of each time.</summary>
    private void RunOn() => run.Arm(run.Ring.TooBig ? _tapeCount - run.Tape.Position : Math.Min(Stretch, _tapeCount - run.Tape.Position));

    private void LookForwards(SpineWatchReport report)
    {
        string text = _condition!.Text;
        if (report.Rows is [var hit, ..])
            Go(hit, Target, _condition.Test, _condition.Literal, text);
        else if (run.Tape.Position < _tapeCount)
            RunOn();
        else
            Finish($"{text} doesn't become true {(report.TrueAtStart ? "again " : "")}after this, up to the tape's end at frame {Shown(_tapeCount - 1)}"
                + (report.TrueAtStart ? ": it is true here already, and has to go false first" : ""), good: false);
    }

    /// <summary>Runs the frames before <see cref="_end"/> again from the nearest snapshot; false when none is kept that far back.</summary>
    private bool StretchBack(bool first = false)
    {
        // The frame run first on a world put back can't be held, and the first stretch ends held at one frame.
        if (run.Ring.KeptBefore(first ? _end - 1 : _end) is { } kept && _rewind.PutBack(kept + 1))
            _start = kept;
        else if (_end > 0 && _rewind.PutAtStart())
            _start = 0;
        else
            return false;
        Watch(new SpineWatchRequest(0, Target, _condition?.Test ?? SpineWatchTest.Changed, _condition?.Literal ?? 0, SpineMoment.Start, _end > _limit.Frame ? _limit : new(_end, 0), false), run.Tape.Position);
        Now(Doing.Backwards);
        run.Arm(_end - run.Tape.Position, _end == _origin.Frame + 1 ? _origin.Cut : null);
        return true;
    }

    private void LookBack(SpineWatchReport report)
    {
        if (report.Last.Frame < _end - 1)
        {
            // A pool that grew cut a frame short: run again, there is room now.
            if (!_retried && (_retried = true) && StretchBack(first: _end == _limit.Frame + 1))
                return;
            Finish("the rerun didn't finish its frames, so this can't be answered", good: false);
            return;
        }
        _retried = false;
        if (_condition is not null)
        {
            if (report.Rows is [.., var hit])
                Go(hit, Target, _condition.Test, _condition.Literal, _condition.Text);
            else if (!Further())
                Finish($"{_condition.Text} {(report.TrueAtStart ? "was true already at" : "never became true before this, back to")} frame {Shown(_start)}, {(_start == 0 ? "the run's start" : "the oldest kept")}", good: false);
            return;
        }
        WatchHistory listing = _listing!;
        // It ends where the search began, unless OLDER asked for it, or where the stretch listed before it starts.
        bool joins = report.Last.Frame == _end - 1 && (_end != _limit.Frame + 1 || _end == _origin.Frame + 1);
        bool full = listing.Add(report, joins ? Shown(_end - 1) : null);
        listing.Reach = full ? listing.Rows[^1].At.Frame : _start;
        listing.More = full || run.Ring.KeptBefore(_start) is not null || run.FromStart && _start > 0;
        if (full || !Further())
            Finish("");
    }

    /// <summary>Goes on with the stretch before the one just run.</summary>
    private bool Further()
    {
        _end = _start;
        return StretchBack();
    }

    /// <summary>Puts the world at <paramref name="row"/>, cut after its step, watching that the same happens.</summary>
    private void Go(SpineWatchRow row, SpineWatchTarget target, SpineWatchTest test, uint literal, string name)
    {
        (_goal, _goalName, _tapeCount) = (row, name, run.Tape.Count);
        if (!_rewind.PutBack(row.At.Frame) && !_rewind.PutAtStart())
        {
            Say($"{name}: frame {Shown(row.At.Frame)} is further back than anything kept");
            Stop();
            return;
        }
        Watch(new SpineWatchRequest(0, target, test, literal, SpineMoment.Start, SpineMoment.End, false), run.Tape.Position);
        Now(Doing.Going);
        // The run's first frame can't be held, nor cut.
        run.Arm(row.At.Frame + 1 - run.Tape.Position, row.At is { Frame: > 0, Steps: > 0 } ? row.At.Steps - 1 : null);
    }

    private void Arrived(SpinePlan plan, SpineWatchReport report)
    {
        Message = WatchWords.Arrival(plan, _goalName, _request!.Target, _goal!, report, Shown(_goal!.At.Frame));
        _live.Passed = _goal.At;
        Stop();
    }

    /// <summary>The search is over with nothing to go to: says so and puts the world back where it began.</summary>
    private void Finish(string message, bool good = true)
    {
        Message = (message, good);
        _request = null;
        if (run.Tape.Position - 1 == _origin.Frame && run.Cut == _origin.Cut && !run.Pending || _doing == Doing.Settling)
        {
            Stop();
            return;
        }
        if (_rewind.PutBack(_origin.Frame) || _rewind.PutAtStart())
        {
            run.Arm(_origin.Frame + 1 - run.Tape.Position, _origin.Cut);
            Now(Doing.Returning);
            return;
        }
        Say($"{message}. Nothing kept reaches back to frame {Shown(_origin.Frame)}, where this began");
        Stop();
    }
}
