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

/// <summary>
/// Run control for a GPU world (<see cref="SpineStage"/>): which of its frames run, a held frame's snapshot that edits
/// and new code run again from, pause/step/seek/back, the tape and the RAM ring (<see cref="FrameRing"/>),
/// EDIT/PLAY/STOP's snapshot of a scene (<see cref="SceneRun"/>) and SAVE/LOAD WORLD's (<see cref="WorldArchive"/>).
/// </summary>
/// <param name="sending">Called before each frame, for what else it is to be sent.</param>
internal sealed class WorldRun(IRunStage stage, Action<SpineFrame> sending) : IPreviewRun
{
    /// <summary>The ring's slots are positive; the hold and world-file slots are negative (<see cref="FrameRing"/>, <see cref="WorldArchive"/>).</summary>
    private const int HoldSlot = -1;
    private SceneRun? _scene;
    private SceneRun Scene => _scene ??= new SceneRun(this);
    private WorldRewind? _rewind;
    private WorldRewind Rewind => _rewind ??= new WorldRewind(this, stage);
    private readonly FrameRing _ring = new();
    private readonly WorldRequests _requests = new();
    private readonly WorldMarks _marks = new();
    private WorldArchive? _archive;
    private WorldArchive Archive => _archive ??= new WorldArchive(this, stage);
    private IWorldMirror? _mirror;

    /// <summary>The last frame run, and whether the world before it is in <see cref="HoldSlot"/>.</summary>
    private SpineFrame? _last;
    private bool _holds;
    /// <summary>Paused frames still to run one a host frame, the held frame to run again, and whether the next draw runs one at all.</summary>
    private int _left;
    private bool _again, _due, _waited;
    /// <summary>Host frames until a paused square that moved or grew runs its frame again there.</summary>
    private int _settling;
    private float _delta;
    /// <summary>Whether the tape starts where the world does: false once a snapshot was put back.</summary>
    private bool _fromStart = true;
    /// <summary>A loaded world's tape starts at RESET: a rewind before the ring can restart and replay it.</summary>
    private bool _resetReplay;

    /// <summary>Every frame since RESET.</summary>
    public InputTape Tape { get; } = new();
    public PreviewPace Pace { get; } = new();
    public bool Paused { get; private set; }
    public int? Cut { get; private set; }
    public int Fast { get; internal set; }
    public bool Busy => Pending || Searching;
    internal bool Pending => _left + Fast > 0 || _again;
    internal bool Searching { get; set; }
    public long Ran => stage.Frame;
    public MaterialClock Clock { get; internal set; }
    /// <summary>A tool recovered after its plan lost the device again opens holding the world before any frame.</summary>
    public static bool HoldOnLoad { get; set; }

    /// <summary>Holding before any frame ran (a recovered plan that lost the device again): layout and edits don't run one.</summary>
    internal bool Holding { get; set; }
    internal int Left { get => _left; set => _left = value; }
    internal FrameRing Ring => _ring;
    internal WorldRequests Requests => _requests;
    internal bool FromStart => _fromStart;
    internal bool ResetReplay => _resetReplay;
    internal IWorldMirror? Mirror { get => _mirror; set => _mirror = value; }

    public void Hold()
    {
        (Paused, _left, _again, _settling, Fast, Holding) = (true, 0, false, 0, 0, true);
        stage.Sounds.Hush();
    }
    internal bool Runs => stage.Active && stage.Fault is null;
    internal IRunStage Stage => stage;

    /// <summary>EDIT: stop running frames and hold the world for edits.</summary>
    internal void HoldForEdit() { Holding = false; if (!Paused) Pause(); }

    /// <summary>PLAY from an edited scene: run from here, live.</summary>
    internal void StartPlayFromScene()
    {
        Holding = _again = false;
        if (Paused) Play(); else stage.Sounds.Unhush();
    }

    /// <summary>STOP: put the scene snapshot back and hold its frame paused in edit mode.</summary>
    internal void HoldRestoredScene(MaterialClock clock, uint frame)
    {
        Holding = _again = false;
        Tape.Clear();
        Begin();
        (Paused, _left, Clock, stage.Frame) = (true, 1, clock, frame);
        stage.Sounds.Hush();
    }

    /// <summary>Once a frame, after this frame's asks and before it draws: whether a frame of the world is due.</summary>
    public void Tick(float delta)
    {
        if (_settling > 0 && --_settling == 0) Again();
        _delta = Math.Clamp((_waited ? _delta : 0) + delta, 0, PreviewRun.LongestStep);
        if (stage.World is { } world)
            _ring.Poll(world, _mirror);
        _archive?.Tick();
        bool wanted = !Paused || _again || _left + Fast > 0;
        _due = Pace.May(delta, hurried: Paused) && wanted;
        _waited = wanted && !_due;
    }

    public bool Burst() => Runs && Paused && Fast != 0 && Pace.Bursts && (_due = true);

    /// <summary>Whether <see cref="Render"/> has a frame to run: none while paused with nothing asked.</summary>
    public bool Due => _due && Runs && stage.World is not null;

    public void Render(CommandBuffer commands)
    {
        if (!Due || stage.World is not { } world)
            return;
        _due = false;
        Pace.Ran();
        if (_again && _holds)
            RunAgain(commands, world);
        else
            RunNext(commands, world);
        if (_holds && stage.SceneApplying)
            CommitHeld();
        _again = false;
    }

    /// <summary>A held frame that applied a scene load's batch is permanent: the next held frame runs on top of it.</summary>
    private void CommitHeld()
    {
        _holds = false;
        stage.World?.Forget(HoldSlot);
        _mirror?.Forget(HoldSlot);
    }

    private void RunAgain(CommandBuffer commands, ISpineWorld world)
    {
        if (_last is not { } held || !world.Restore(HoldSlot))
            return;
        _mirror?.Restore(HoldSlot);
        NoteRestore(world);
        if (_requests.Onto(held, Tape) is { } requested)
        {
            held = _last = requested;
            _ring.DropFrom(world, _mirror, Tape.Position - 1);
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
        bool holds = Paused && _left + Fast == 0 && !stage.SceneApplying;
        if (holds && !world.Settled)
        {
            // Nothing to snapshot before a world's first frame, or the first after one was put back: it holds on the next.
            _left++;
            holds = false;
        }
        if (holds) { world.Snapshot(HoldSlot); _mirror?.Snapshot(HoldSlot); }
        else if (_holds) { world.Forget(HoldSlot); _mirror?.Forget(HoldSlot); }
        _holds = holds;
        _ring.Before(world, _mirror, Tape.Position, stage.Frame);

        float dt = Paused ? PreviewRun.FixedStep : _delta;
        // A new frame runs on the values the panel asks: every one on a run's first, those a replay left otherwise.
        if (Tape.Position == Tape.Count)
            _requests.Live();
        SpineFrame frame = Tape.Next(stage.LiveFrame(Clock.Time + dt, dt));
        frame = _requests.Onto(frame, Tape) ?? frame;
        _last = frame;
        Clock = new MaterialClock(frame.Time, frame.Dt);
        Send(commands, frame);
    }

    private void Send(CommandBuffer commands, SpineFrame frame)
    {
        _requests.Sent(frame);
        sending(frame);
        DebugStepCut? cut = _holds && Cut is { } step ? new DebugStepCut(step) : null;
        uint index = stage.Frame;
        stage.Run(commands, frame, cut);
        if (stage.Frame > index)
            _mirror?.Sync(commands, index, Tape.FrameAt, frame, cut);
    }

    public void Again()
    {
        if (Paused && !Holding)
            (_again, _due) = (true, true);
    }

    /// <summary>A tuned value as the panel has it: a moved one goes on the next or held frame and on the tape (<see cref="SpineTune"/>).</summary>
    public void Tune(string scalar, Vector4 value)
    {
        if (_requests.Tune(scalar, value, Runs))
            Again();
    }

    /// <summary>Whether EDIT holds the world still for editing (PLAY leaves it; STOP returns it).</summary>
    public bool Editing => Scene.Editing;
    public bool ScenePlays => Scene.Plays;

    /// <summary>EDIT, PLAY and STOP (Docs/engine.md step 5): <see cref="SceneRun"/>.</summary>
    public void EditMode() => Scene.Edit();
    public void PlayMode() => Scene.Play();
    public bool StopMode() => Scene.Stop();

    /// <summary>Puts a value on an entity by hand, on the next frame, or on the held one.</summary>
    public void Edit(SpineEdit edit)
    {
        if (!Runs) return;
        _requests.Edit(edit);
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
        Holding = false;
        EndCut(); // A frame stopped half way runs whole before the next.
        if (!Tape.Replaying)
        {
            _ring.DropFrom(stage.World, _mirror, Tape.Position);
            Tape.Branch();
        }
        (Paused, _left, Fast) = (false, 0, 0);
        stage.Sounds.Unhush();
    }
    public void Step(int frames = 1)
    {
        Holding = false;
        if (!Paused)
            Pause();
        else if (!EndCut())
            _left += frames;
    }
    internal bool EndCut()
    {
        if (Cut is null)
            return false;
        Cut = null;
        Again();
        return true;
    }
    public void RunFast(int frames) { Holding = false; Pause(); EndCut(); Fast += frames; }
    /// <summary>Puts the clock at <paramref name="seconds"/> (see <see cref="WorldRewind"/>).</summary>
    public void Seek(double seconds) => Rewind.Seek(seconds);
    /// <summary>Runs <paramref name="frames"/> kept frames as fast as the GPU goes, then holds, the last cut after node <paramref name="cut"/> if given.</summary>
    internal void Arm(int frames, int? cut = null) => (_left, Fast, _again, _holds, Cut) = (0, frames, false, false, cut);
    public void RunTo(int node)
    {
        Holding = false;
        Pause();
        Cut = Math.Max(0, node);
        Again();
    }

    /// <summary>Goes <paramref name="seconds"/> back and holds there. False when nothing kept reaches that far.</summary>
    public bool Back(float seconds) => Rewind.Back(seconds);
    /// <summary>Goes back one frame from the held one, from the nearest snapshot and its tape, and holds there.</summary>
    public bool BackFrame() => Rewind.BackFrame();
    public float ReachStart => Rewind.ReachStart;
    /// <summary>Saves the world as it stands to <paramref name="path"/>; the bar hears how it went through <see cref="TakeWorldNotice"/>.</summary>
    public void SaveWorld(string path) => Archive.Save(path);
    /// <summary>Reads the world saved at <paramref name="path"/> and puts it back, paused, tape and all.</summary>
    public void LoadWorld(string path) => Archive.Load(path);
    public (string Text, bool Good)? TakeWorldNotice() => _archive?.TakeNotice();
    /// <summary>Puts a restore's note on the bar: kept surfaces whose name, format, declaration or size changed start clear.</summary>
    internal void NoteRestore(ISpineWorld world) => Archive.NoteRestore(world);

    /// <summary>Puts a loaded world back: a new run from its clock and frame, the tape and ring starting there.</summary>
    internal bool RestoreWorld(SpineBackup backup, ISpineWorld world)
    {
        Holding = false;
        Pause();
        EndCut();
        _archive?.Cancel();
        world.Forget(WorldArchive.LoadSlot);
        world.ImportSnapshot(WorldArchive.LoadSlot, backup);
        if (!world.Restore(WorldArchive.LoadSlot))
            return false;
        stage.SceneRestored();
        world.Forget(WorldArchive.LoadSlot);
        Tape.FromBackup(backup.Tape);
        _ring.Clear(world, _mirror);
        _mirror?.Reset();
        _requests.Clear();
        Clock = new MaterialClock(backup.Clock.Time, backup.Clock.Dt);
        stage.Frame = backup.Clock.Frame + 1u;
        (Cut, Fast, _left, _again, _holds, _fromStart) = (null, 0, Paused ? 1 : 0, false, false, backup.Tape.FromStart);
        _resetReplay = backup.Tape.FromStart;
        return true;
    }

    /// <summary>A plan was put in: a world it kept goes on, the held frame run again on the new code; else it starts over.</summary>
    public string? Show(SpinePlan plan, bool keep = true)
    {
        string? kept = stage.Show(plan, keep);
        Pace.Restart();
        stage.Tune(_requests.Set);
        Cut = null;
        if (kept is null)
            Over();
        Again();
        // A tape asked for at start (--tape=name) runs the first stack shown from RESET on it.
        if (InputTape.StartRequested is not { } name)
            return kept;
        InputTape.StartRequested = null;
        if (Tape.Load(name))
            Replay();
        else
            Console.Error.WriteLine($"no tape {InputTape.PathOf(name)}");
        return kept;
    }

    public void Reset()
    {
        Holding = false;
        stage.Restart();
        Over();
    }

    private void Over()
    {
        Scene.Reset();
        _mirror?.Reset();
        Tape.Clear();
        Begin();
        _left = Paused ? 1 : 0;
    }

    /// <summary>Starts the world again and plays the tape to its end, then goes on live.</summary>
    public void Replay()
    {
        Holding = false;
        stage.Restart();
        _mirror?.Reset();
        Tape.Replay();
        Begin();
        Paused = false;
        stage.Sounds.Unhush();
    }

    /// <summary>A new run: what it runs on goes on its first frame again.</summary>
    private void Begin()
    {
        _archive?.Cancel();
        _ring.Clear(stage.World, _mirror);
        _requests.Clear();
        (Clock, Cut, Fast, _left, _again, _holds, _fromStart, _resetReplay) = (default, null, 0, 0, false, false, true, false);
    }

    /// <summary>Whether SNAP has kept a world that BACK puts back.</summary>
    public bool Snapped => _marks.Snapped;

    /// <summary>Keeps the world, its clock and its music's place, in the one slot SNAP has.</summary>
    public bool KeepState()
    {
        if (!Runs || stage.World is not { } world || !_marks.Keep(world, _mirror, Clock, stage.Frame, _last?.Input.Music ?? default))
            return false;
        Again();
        return true;
    }

    /// <summary>Puts the kept world back. The tape no longer leads from RESET to where the world is, so it starts again here.</summary>
    public bool RestoreState()
    {
        if (!Runs || stage.World is not { } world || _marks.Take(world, _mirror) is not var (clock, frame, music))
            return false;
        stage.SceneRestored();
        NoteRestore(world);
        Holding = false;
        Tape.Clear();
        Begin();
        (Clock, _fromStart, _left) = (new MaterialClock(clock.Time, clock.Dt), false, Paused ? 1 : 0);
        stage.Frame = frame;
        stage.PutMusic(music);
        return true;
    }

    /// <summary>The square moved or grew: paused, its frame runs again once it stops.</summary>
    public void Moved() { if (Paused && !Holding) _settling = 2; }
}
