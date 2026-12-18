using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MoonWorks.Graphics;
using Xanadu.Core;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Run control for a GPU world (<see cref="SpineStage"/>): which frames run, pause/step/seek/back, the tape and the RAM ring (<see cref="FrameRing"/>).</summary>
internal sealed class WorldRun(SpineStage stage, Action sending) : IPreviewRun
{
    /// <summary>The ring's slots are positive; the hold and world-file slots are negative (<see cref="FrameRing"/>, <see cref="WorldArchive"/>).</summary>
    private const int HoldSlot = -1;
    private readonly FrameRing _ring = new();
    private readonly WorldAsks _asks = new();
    private readonly WorldMarks _marks = new();
    private WorldArchive? _archive;
    private WorldArchive Archive => _archive ??= new WorldArchive(this, stage);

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

    /// <summary>Every frame since RESET.</summary>
    public InputTape Tape { get; } = new();
    public bool Paused { get; private set; }
    public int? Cut { get; private set; }
    public int Fast { get; private set; }
    public bool Busy => _left + Fast > 0 || _again;
    public long Ran => stage.Frame;
    public MaterialClock Clock { get; private set; }
    /// <summary>A tool recovered after its plan lost the device again opens holding the world before any frame.</summary>
    public static bool HoldOnLoad { get; set; }

    /// <summary>Holding before any frame ran (a recovered plan that lost the device again): layout and edits don't run one.</summary>
    private bool _holding;

    public void Hold()
    {
        (Paused, _left, _again, _settling, Fast, _holding) = (true, 0, false, 0, 0, true);
        stage.Sounds.Hush();
    }
    private bool Runs => stage.Active && stage.Fault is null;
    /// <summary>Once a frame, after this frame's asks and before it draws: whether a frame of the world is due.</summary>
    public void Tick(float delta)
    {
        if (_settling > 0 && --_settling == 0)
            Again();
        _delta = Math.Clamp(delta, 0, PreviewRun.LongestStep);
        if (stage.World is { } world)
            _ring.Poll(world);
        _archive?.Tick();
        _due = !Paused || _again || _left + Fast > 0;
    }

    public bool Burst()
    {
        if (!Runs || !Paused || Fast == 0)
            return false;
        _due = true;
        return true;
    }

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

    private void RunAgain(CommandBuffer commands, ISpineWorld world)
    {
        if (_last is not { } held || !world.Restore(HoldSlot))
            return;
        if (WithAsks(held) is { } asked)
        {
            held = _last = asked;
            _ring.DropFrom(world, Tape.Position - 1);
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
            _asks.Live();
        SpineFrame frame = Tape.Next(stage.LiveFrame(Clock.Time + dt, dt));
        frame = WithAsks(frame) ?? frame;
        _last = frame;
        Clock = new MaterialClock(frame.Time, frame.Dt);
        Send(commands, frame);
    }

    private SpineFrame? WithAsks(SpineFrame frame)
    {
        if (_asks.Onto(frame) is not { } asked)
            return null;
        Tape.Amend(asked);
        return asked;
    }

    private void Send(CommandBuffer commands, SpineFrame frame)
    {
        _asks.Sent(frame);
        sending();
        stage.Run(commands, frame, _holds && Cut is { } step ? new DebugStepCut(step) : null);
    }

    public void Again() => _again |= Paused && !_holding;

    /// <summary>A tuned value as the panel has it: a moved one goes on the next or held frame and on the tape (<see cref="SpineTune"/>).</summary>
    public void Tune(string scalar, Vector4 value)
    {
        if (_asks.Tune(scalar, value, Runs))
            Again();
    }

    /// <summary>Puts a value on an entity by hand, on the next frame, or on the held one.</summary>
    public void Edit(SpineEdit edit)
    {
        if (!Runs) return;
        _asks.Edit(edit);
        Again();
    }
    public void Pause()
    {
        if (Paused) return;
        (Paused, _left) = (true, 1);
        stage.Sounds.Hush();
    }
    public void Play()
    {
        if (!Paused)
            return;
        _holding = false;
        // A frame stopped half way runs whole before the next.
        EndCut();
        if (!Tape.Replaying)
        {
            _ring.DropFrom(stage.World, Tape.Position);
            Tape.Branch();
        }
        (Paused, _left, Fast) = (false, 0, 0);
        stage.Sounds.Unhush();
    }
    public void Step(int frames = 1)
    {
        _holding = false;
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
        _holding = false;
        Pause();
        EndCut();
        Fast += frames;
    }

    /// <summary>Puts the clock at <paramref name="seconds"/>, paused: back to the kept frame that ran then, or on through kept or new fixed steps.</summary>
    public void Seek(double seconds)
    {
        _holding = false;
        Pause();
        EndCut();
        double due = Clock.Time + (_left + Fast) * (double)PreviewRun.FixedStep;
        if (seconds < due - PreviewRun.FixedStep / 2 || Tape.Position < Tape.Count)
        {
            if (!Go(Tape.At(seconds)))
            {
                (_left, Fast) = (0, 0);
                return;
            }
            due = Math.Max(due, Tape.End);
        }
        Fast += (int)Math.Clamp(Math.Round((seconds - due) / PreviewRun.FixedStep), 0, PreviewRun.MostSeekFrames);
    }

    public void RunTo(int node)
    {
        _holding = false;
        Pause();
        Cut = Math.Max(0, node);
        Again();
    }

    /// <summary>Goes <paramref name="seconds"/> back and holds there. False when nothing kept reaches that far.</summary>
    public bool Back(float seconds) => HoldBack() && Go(Tape.At(Clock.Time - seconds));

    /// <summary>Goes back one frame from the held one, from the nearest snapshot and its tape, and holds there.</summary>
    public bool BackFrame() => HoldBack() && Tape.Position > 1 && Go(Tape.Position - 2);

    private bool HoldBack()
    {
        _holding = false;
        Pause();
        EndCut();
        return Runs;
    }

    public float ReachStart =>
        _ring.OldestTapeAt is { } oldest ? Tape.TimeAt(oldest) : _fromStart ? 0f : Tape.TimeAt(Tape.Position);

    /// <summary>Runs the kept frames up to and with <paramref name="target"/>, from the world nearest before it, then holds.</summary>
    private bool Go(int target)
    {
        if (target < Tape.Position)
        {
            if (stage.World is { } world && _ring.Restore(world, target) is { } restored)
            {
                Tape.Go(restored.TapeAt);
                stage.Frame = restored.Frame;
                Clock = new MaterialClock(restored.Clock.Time, restored.Clock.Dt);
                // A snapshot keeps the world, not the scalars: the values in force then go back on.
                _asks.Put(Tape.TunedAt(restored.TapeAt));
                stage.Tune(_asks.Set);
            }
            else if (_fromStart && _ring.OldestTapeAt is null or 0)
            {
                stage.Restart();
                Tape.Go(0);
                _asks.Unset();
            }
            else
                return false;
        }
        else
            Tape.Go(Tape.Position);
        (_left, Fast, _again, _holds) = (0, target - Tape.Position + 1, false, false);
        return true;
    }

    /// <summary>Saves the world as it stands to <paramref name="name"/>; the bar hears how it went through <see cref="TakeWorldNotice"/>.</summary>
    public void SaveWorld(string name) => Archive.Save(name);

    /// <summary>Reads the world saved under <paramref name="name"/> and puts it back, paused.</summary>
    public void LoadWorld(string name) => Archive.Load(name);

    public (string Text, bool Good)? TakeWorldNotice() => _archive?.TakeNotice();
    /// <summary>Puts a loaded world back: a new run from its clock and frame, the tape and ring starting there.</summary>
    internal bool RestoreWorld(SpineBackup backup, ISpineWorld world)
    {
        _holding = false;
        Pause();
        EndCut();
        _archive?.Cancel();
        world.Forget(WorldArchive.LoadSlot);
        world.ImportSnapshot(WorldArchive.LoadSlot, backup);
        if (!world.Restore(WorldArchive.LoadSlot))
            return false;
        world.Forget(WorldArchive.LoadSlot);
        Tape.Clear();
        _ring.Clear(world);
        _asks.Clear();
        Clock = new MaterialClock(backup.Clock.Time, backup.Clock.Dt);
        stage.Frame = backup.Clock.Frame + 1u;
        (Cut, Fast, _left, _again, _holds, _fromStart) = (null, 0, Paused ? 1 : 0, false, false, false);
        return true;
    }

    /// <summary>A plan was put in: a world it kept goes on, the held frame run again on the new code; else it starts over.</summary>
    public string? Show(SpinePlan plan, bool keep = true)
    {
        string? kept = stage.Show(plan, keep);
        stage.Tune(_asks.Set);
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

    public void Reset()
    {
        _holding = false;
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
        _holding = false;
        stage.Restart();
        Tape.Replay();
        Begin();
        Paused = false;
        stage.Sounds.Unhush();
    }

    /// <summary>A new run: what it runs on goes on its first frame again.</summary>
    private void Begin()
    {
        _archive?.Cancel();
        _ring.Clear(stage.World);
        _asks.Clear();
        (Clock, Cut, Fast, _left, _again, _holds, _fromStart) = (default, null, 0, 0, false, false, true);
    }

    /// <summary>Whether SNAP has kept a world that BACK puts back.</summary>
    public bool Snapped => _marks.Snapped;

    /// <summary>Keeps the world, its clock and its music's place, in the one slot SNAP has.</summary>
    public bool KeepState()
    {
        if (!Runs || stage.World is not { } world || !_marks.Keep(world, Clock, stage.Frame, _last?.Input.Music ?? default))
            return false;
        Again();
        return true;
    }

    /// <summary>Puts the kept world back. The tape no longer leads from RESET to where the world is, so it starts again here.</summary>
    public bool RestoreState()
    {
        if (!Runs || stage.World is not { } world || _marks.Take(world) is not var (clock, frame, music))
            return false;
        _holding = false;
        Tape.Clear();
        Begin();
        (Clock, _fromStart, _left) = (new MaterialClock(clock.Time, clock.Dt), false, Paused ? 1 : 0);
        stage.Frame = frame;
        stage.PutMusic(music);
        return true;
    }

    /// <summary>The square moved or grew: paused, its frame runs again once it stops.</summary>
    public void Moved()
    {
        if (Paused && !_holding)
            _settling = 2;
    }
}
