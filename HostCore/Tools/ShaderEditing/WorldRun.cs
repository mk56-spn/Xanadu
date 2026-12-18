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
/// Run control for a GPU world (<see cref="SpineStage"/>): which of its frames run, a held frame's snapshot that edits
/// and new code run again from, the frame ring and <see cref="Tape"/>, and EDIT/PLAY/STOP's snapshot of a scene.
/// </summary>
/// <param name="sending">Called before each frame, for what else it is to be sent.</param>
internal sealed class WorldRun(SpineStage stage, Action sending) : IPreviewRun
{
    /// <summary>SNAP's slot; the ring's follow it (<see cref="FrameRing"/>), and the held frame's is past them.</summary>
    private const int SnapSlot = 0, HoldSlot = FrameRing.LastSlot + 1;

    private SceneRun? _scene;
    private SceneRun Scene => _scene ??= new SceneRun(this);
    private readonly FrameRing _ring = new();
    private readonly WorldAsks _asks = new();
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

    /// <summary>A tool recovered after its plan lost the device again opens holding the world before any frame.</summary>
    public static bool HoldOnLoad { get; set; }

    /// <summary>Holding before any frame ran (a recovered plan that lost the device again): layout and edits don't run one.</summary>
    private bool _holding;

    /// <summary>Holds the world where it is, with no frame queued (not even the one <see cref="Pause"/> runs).</summary>
    public void Hold()
    {
        (Paused, _left, _again, _settling, Fast, _holding) = (true, 0, false, 0, 0, true);
        stage.Sounds.Hush();
    }

    internal bool Runs => stage.Active && stage.Fault is null;
    internal SpineStage Stage => stage;

    /// <summary>EDIT: stop running frames and hold the world for edits.</summary>
    internal void HoldForEdit() { _holding = false; if (!Paused) Pause(); }

    /// <summary>PLAY from an edited scene: run from here, live.</summary>
    internal void StartPlayFromScene()
    {
        _holding = _again = false;
        if (Paused) Play(); else stage.Sounds.Unhush();
    }

    /// <summary>STOP: put the scene snapshot back and hold its frame paused in edit mode.</summary>
    internal void HoldRestoredScene(MaterialClock clock, uint frame)
    {
        _holding = _again = false;
        Tape.Clear();
        Begin();
        (Paused, _left, Clock, stage.Frame) = (true, 1, clock, frame);
        stage.Sounds.Hush();
    }

    /// <summary>Once a frame, after this frame's asks and before it draws: whether a frame of the world is due.</summary>
    public void Tick(float delta)
    {
        if (_settling > 0 && --_settling == 0) Again();
        _delta = Math.Clamp(delta, 0, PreviewRun.LongestStep);
        _due = !Paused || _again || _left + Fast > 0;
    }

    public bool Burst() => Runs && Paused && Fast != 0 && (_due = true);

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
            _asks.Live();
        SpineFrame frame = Tape.Next(stage.LiveFrame(Clock.Time + dt, dt));
        frame = WithAsks(frame) ?? frame;
        _last = frame;
        Clock = new MaterialClock(frame.Time, frame.Dt);
        Send(commands, frame);
    }

    /// <summary>The frame with the edits and tunes made since the last one ran, put on the tape in its place; null with none.</summary>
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

    /// <summary>Something the held frame shows changed: it runs again. Nothing to do while the world plays.</summary>
    public void Again() => _again |= Paused && !_holding;

    /// <summary>
    /// A tuned value as the panel has it, each frame: one that moved goes on the next frame, or the held one, and on the
    /// tape with it (<see cref="SpineTune"/>), so a replay runs on what the run had.
    /// </summary>
    public void Tune(string scalar, Vector4 value)
    {
        if (_asks.Tune(scalar, value, Runs))
            Again();
    }

    /// <summary>Whether EDIT holds the world still for editing (PLAY leaves it; STOP returns it).</summary>
    public bool Editing => Scene.Editing;

    /// <summary>EDIT, PLAY and STOP (Docs/engine.md step 5): <see cref="SceneRun"/>.</summary>
    public void EditMode() => Scene.Edit();
    public void PlayMode() => Scene.Play();
    public bool StopMode() => Scene.Stop();

    /// <summary>Puts a value on an entity by hand, on the next frame, or on the held one.</summary>
    public void Edit(SpineEdit edit)
    {
        if (!Runs)
            return;
        _asks.Edit(edit);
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
        _holding = false;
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

    /// <summary>
    /// Puts the clock at <paramref name="seconds"/>, paused: back to the kept frame that ran then, or on through the kept
    /// frames and then new ones of the fixed step, a minute of them at most.
    /// </summary>
    public void Seek(double seconds)
    {
        _holding = false;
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
        _holding = false;
        Pause();
        Cut = Math.Max(0, node);
        Again();
    }

    /// <summary>Goes <paramref name="seconds"/> back and holds there. False when nothing kept reaches that far.</summary>
    public bool Back(float seconds)
    {
        _holding = false;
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
                _asks.Put(Tape.TunedAt(at));
                stage.Tune(_asks.Set);
            }
            else if (_fromStart)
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

    /// <summary>A plan was put in: a world it kept goes on, the held frame run again on the new code; else it starts over.</summary>
    public string? Show(SpinePlan plan, bool keep = true)
    {
        string? kept = stage.Show(plan, keep);
        stage.Tune(_asks.Set);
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
        _holding = false;
        stage.Restart();
        Over();
    }

    private void Over()
    {
        Scene.Reset();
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
        _ring.Clear();
        _asks.Clear();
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
        _holding = false;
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
        if (Paused && !_holding)
            _settling = 2;
    }
}
