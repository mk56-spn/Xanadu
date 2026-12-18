using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MoonWorks.Graphics;
using Xanadu.Core;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Run control for a GPU world (<see cref="SpineStage"/>): which of its frames run. Paused, no frame runs, so the world
/// stands still and its last picture shows. The world as it was before the held frame is kept (a snapshot in device
/// memory), so whatever changes while it is held, an edit to an entity, a tuned value, new code, a bigger square, a stop
/// after another step, puts that world back and runs the same frame again: the picture follows, and time doesn't pass.
/// <para>
/// Every frame goes onto the <see cref="Tape"/> with the edits and tuned values made on it, with a snapshot now and then (<see cref="FrameRing"/>), so a way back is
/// the nearest snapshot before it and the frames between run again as fast as the GPU goes. Stepping on from there runs
/// what was kept; playing on starts a new run from there. The world is hushed whenever it is off the clock
/// (<see cref="SpineSounds.Hush"/>).
/// </para>
/// </summary>
/// <param name="sending">Called before each frame, for what else it is to be sent.</param>
internal sealed class WorldRun(SpineStage stage, Action sending) : IPreviewRun
{
    /// <summary>SNAP's slot; the ring's follow it (<see cref="FrameRing"/>), and the held frame's is past them.</summary>
    private const int SnapSlot = 0, HoldSlot = FrameRing.LastSlot + 1;

    private readonly FrameRing _ring = new();
    private readonly List<SpineEdit> _edits = [];

    /// <summary>The tuned values as the panel last asked, as the world runs on them, and those moved since the last frame ran.</summary>
    private readonly Dictionary<string, Vector4> _asked = new(StringComparer.Ordinal), _set = new(StringComparer.Ordinal), _tunes = new(StringComparer.Ordinal);

    /// <summary>The last frame run, and whether the world before it is in <see cref="HoldSlot"/>.</summary>
    private SpineFrame? _last;
    private bool _holds;

    /// <summary>Paused frames still to run one a host frame, the held frame to run again, and whether the next draw runs one at all.</summary>
    private int _left;
    private bool _again, _due;

    /// <summary>Host frames until a paused square that moved or grew runs its frame again there.</summary>
    private int _settling;
    private float _delta;

    /// <summary>Whether the tape starts where the world does: false once a snapshot was put back.</summary>
    private bool _fromStart = true;
    private (MaterialClock Clock, uint Frame, SpineMusicRow Music)? _snap;

    /// <summary>Every frame since RESET.</summary>
    public InputTape Tape { get; } = new();

    public bool Paused { get; private set; }
    public int? Cut { get; private set; }
    public int Fast { get; private set; }
    public bool Busy => _left + Fast > 0 || _again;
    public long Ran => stage.Frame;
    public MaterialClock Clock { get; private set; }

    private bool Runs => stage.Active && stage.Fault is null;

    /// <summary>Once a frame, after this frame's asks and before it draws: whether a frame of the world is due.</summary>
    public void Tick(float delta)
    {
        if (_settling > 0 && --_settling == 0)
            Again();
        _delta = Math.Clamp(delta, 0, PreviewRun.LongestStep);
        _due = !Paused || _again || _left + Fast > 0;
    }

    public bool Burst()
    {
        if (!Runs || !Paused || Fast == 0)
            return false;
        _due = true;
        return true;
    }

    /// <summary>Runs the frame due, if one is.</summary>
    public void Render(CommandBuffer commands)
    {
        if (!_due || !Runs || stage.World is not { } world)
            return;
        _due = false;
        if (_again && _holds)
            RunAgain(commands, world);
        else
            RunNext(commands, world);
        _again = false;
    }

    /// <summary>The held frame once more, from the world before it, with the edits made since.</summary>
    private void RunAgain(CommandBuffer commands, ISpineWorld world)
    {
        if (_last is not { } held || !world.Restore(HoldSlot))
            return;
        if (WithAsks(held) is { } asked)
        {
            held = _last = asked;
            _ring.DropFrom(Tape.Position - 1);
        }
        stage.Frame--;
        Send(commands, held);
    }

    private void RunNext(CommandBuffer commands, ISpineWorld world)
    {
        if (_left > 0)
            _left--;
        else if (Fast > 0)
            Fast--;
        bool holds = Paused && _left + Fast == 0;
        if (holds && !world.Settled)
        {
            // Nothing to snapshot before a world's first frame, or the first after one was put back: it holds on the next.
            _left++;
            holds = false;
        }
        if (holds)
            world.Snapshot(HoldSlot);
        else if (_holds)
            world.Forget(HoldSlot);
        _holds = holds;
        _ring.Before(world, Tape.Position, stage.Frame);

        float dt = Paused ? PreviewRun.FixedStep : _delta;
        // A new frame runs on the values the panel asks: every one on a run's first, those a replay left otherwise.
        if (Tape.Position == Tape.Count)
            foreach ((string scalar, Vector4 value) in _asked)
                if (!_set.TryGetValue(scalar, out Vector4 has) || has != value)
                    _tunes.TryAdd(scalar, value);
        SpineFrame frame = Tape.Next(stage.LiveFrame(Clock.Time + dt, dt));
        frame = WithAsks(frame) ?? frame;
        _last = frame;
        Clock = new MaterialClock(frame.Time, frame.Dt);
        Send(commands, frame);
    }

    /// <summary>The frame with the edits and tunes made since the last one ran, put on the tape in its place; null with none.</summary>
    private SpineFrame? WithAsks(SpineFrame frame)
    {
        if (_edits.Count == 0 && _tunes.Count == 0)
            return null;
        frame = frame with
        {
            Edits = [.. frame.Edits, .. _edits],
            Tunes = [.. frame.Tunes.Where(t => !_tunes.ContainsKey(t.Scalar)), .. _tunes.Select(t => new SpineTune(t.Key, t.Value))],
        };
        _edits.Clear();
        _tunes.Clear();
        Tape.Amend(frame);
        return frame;
    }

    private void Send(CommandBuffer commands, SpineFrame frame)
    {
        foreach ((string scalar, Vector4 value) in frame.Tunes)
            _set[scalar] = value;
        sending();
        stage.Run(commands, frame, _holds && Cut is { } step ? new DebugStepCut(step) : null);
    }

    /// <summary>Something the held frame shows changed: it runs again. Nothing to do while the world plays.</summary>
    public void Again() => _again |= Paused;

    /// <summary>
    /// A tuned value as the panel has it, each frame: one that moved goes on the next frame, or the held one, and on the
    /// tape with it (<see cref="SpineTune"/>), so a replay runs on what the run had.
    /// </summary>
    public void Tune(string scalar, Vector4 value)
    {
        if (_asked.TryGetValue(scalar, out Vector4 was) && was == value)
            return;
        _asked[scalar] = value;
        if (!Runs)
            return;
        _tunes[scalar] = value;
        Again();
    }

    /// <summary>Puts a value on an entity by hand, on the next frame, or on the held one.</summary>
    public void Edit(SpineEdit edit)
    {
        if (!Runs)
            return;
        _edits.Add(edit);
        Again();
    }

    public void Pause()
    {
        if (Paused)
            return;
        Paused = true;
        _left = 1;
        stage.Sounds.Hush();
    }

    public void Play()
    {
        if (!Paused)
            return;
        // A frame stopped half way runs whole before the next.
        EndCut();
        if (!Tape.Replaying)
        {
            _ring.DropFrom(Tape.Position);
            Tape.Branch();
        }
        (Paused, _left, Fast) = (false, 0, 0);
        stage.Sounds.Unhush();
    }

    public void Step(int frames = 1)
    {
        if (!Paused)
            Pause();
        else if (!EndCut())
            _left += frames;
    }

    private bool EndCut()
    {
        if (Cut is null)
            return false;
        Cut = null;
        Again();
        return true;
    }

    public void RunFast(int frames)
    {
        Pause();
        EndCut();
        Fast += frames;
    }

    /// <summary>
    /// Puts the clock at <paramref name="seconds"/>, paused: back to the kept frame that ran then, or on through the kept
    /// frames and then new ones of the fixed step, a minute of them at most.
    /// </summary>
    public void Seek(double seconds)
    {
        Pause();
        EndCut();
        double due = Clock.Time + (_left + Fast) * (double)PreviewRun.FixedStep;
        if (seconds < due - PreviewRun.FixedStep / 2 || Tape.Position < Tape.Count)
        {
            Go(Tape.At(seconds));
            due = Math.Max(due, Tape.End);
        }
        Fast += (int)Math.Clamp(Math.Round((seconds - due) / PreviewRun.FixedStep), 0, PreviewRun.MostSeekFrames);
    }

    public void RunTo(int node)
    {
        Pause();
        Cut = Math.Max(0, node);
        Again();
    }

    /// <summary>Goes <paramref name="seconds"/> back and holds there. False when nothing kept reaches that far.</summary>
    public bool Back(float seconds)
    {
        Pause();
        EndCut();
        return Runs && Go(Tape.At(Clock.Time - seconds));
    }

    /// <summary>Runs the kept frames up to and with <paramref name="target"/>, from the world nearest before it, then holds.</summary>
    private bool Go(int target)
    {
        if (target < Tape.Position)
        {
            if (stage.World is { } world && _ring.Restore(world, target) is var (at, frame))
            {
                Tape.Go(at);
                stage.Frame = frame;
                // A snapshot keeps the world, not the scalars: the values in force then go back on.
                PutTuned(Tape.TunedAt(at));
            }
            else if (_fromStart)
            {
                stage.Restart();
                Tape.Go(0);
                _set.Clear();
            }
            else
                return false;
        }
        else
            Tape.Go(Tape.Position);
        (_left, Fast, _again, _holds) = (0, target - Tape.Position + 1, false, false);
        return true;
    }

    /// <summary>A plan was put in: a world it kept goes on, the held frame run again on the new code; else it starts over.</summary>
    public string? Show(SpinePlan plan, bool keep = true)
    {
        string? kept = stage.Show(plan, keep);
        stage.Tune(_set.Select(t => new SpineTune(t.Key, t.Value)));
        _ring.Use(plan);
        Cut = null;
        if (kept is null)
            Over();
        Again();
        // A tape asked for at start (--tape=name) runs the first stack shown from RESET on it.
        if (InputTape.StartAsked is not { } name)
            return kept;
        InputTape.StartAsked = null;
        if (Tape.Load(name))
            Replay();
        else
            Console.Error.WriteLine($"no tape {InputTape.PathOf(name)}");
        return kept;
    }

    /// <summary>Starts the world again: a new run, shown once if paused.</summary>
    public void Reset()
    {
        stage.Restart();
        Over();
    }

    private void Over()
    {
        Tape.Clear();
        Begin();
        _left = Paused ? 1 : 0;
    }

    /// <summary>Starts the world again and plays the tape to its end, then goes on live.</summary>
    public void Replay()
    {
        stage.Restart();
        Tape.Replay();
        Begin();
        Paused = false;
        stage.Sounds.Unhush();
    }

    private void PutTuned(Dictionary<string, Vector4> tuned)
    {
        stage.Tune(tuned.Select(t => new SpineTune(t.Key, t.Value)));
        _set.Clear();
        foreach ((string scalar, Vector4 value) in tuned)
            _set[scalar] = value;
    }

    /// <summary>A new run: what it runs on goes on its first frame again.</summary>
    private void Begin()
    {
        _ring.Clear();
        _edits.Clear();
        _tunes.Clear();
        _set.Clear();
        (Clock, Cut, Fast, _left, _again, _holds, _fromStart) = (default, null, 0, 0, false, false, true);
    }

    /// <summary>Whether SNAP has kept a world that BACK puts back.</summary>
    public bool Snapped => _snap is not null;

    /// <summary>Keeps the world, its clock and its music's place, in the one slot SNAP has.</summary>
    public bool KeepState()
    {
        if (!Runs || stage.World is not { Settled: true } world)
            return false;
        world.Snapshot(SnapSlot);
        _snap = (Clock, stage.Frame, _last?.Input.Music ?? default);
        Again();
        return true;
    }

    /// <summary>Puts the kept world back. The tape no longer leads from RESET to where the world is, so it starts again here.</summary>
    public bool RestoreState()
    {
        if (!Runs || _snap is not var (clock, frame, music) || !stage.World!.Restore(SnapSlot))
            return false;
        Tape.Clear();
        Begin();
        (Clock, _fromStart, _left) = (clock, false, Paused ? 1 : 0);
        stage.Frame = frame;
        stage.PutMusic(music);
        return true;
    }

    /// <summary>The square moved or grew: paused, its frame runs again once it stops.</summary>
    public void Moved()
    {
        if (Paused)
            _settling = 2;
    }
}
