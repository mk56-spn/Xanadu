using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Spine.Device;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>
/// A Spine stack running: its world, the target it draws into, shown in a canvas item over an area, its clock, the
/// player's input and its sounds. The one way a Spine game runs (Docs/xslang/spine.md §12.8): the Shader IDE's preview
/// wraps one with its tools, the game exe's <c>--stack</c> shows one over the whole frame, so "it works in the IDE"
/// means it works in the game.
/// </summary>
internal sealed class SpineStage(CanvasRenderer renderer, Handle parent, string name) : IDisposable, IRunStage
{
    /// <summary>The most one frame's step moves a world: a hitch longer than this plays slower, not in one jump.</summary>
    private const float LongestStep = 0.1f;

    private readonly SpineSounds _sounds = new();
    /// <summary>The song files the world asked for.</summary>
    public SpineSongs Songs { get; } = new();
    private readonly SpineTyping _typing = new();
    private ISpineWorld? _world;
    private Texture? _target;
    private uint _width, _height;
    private Handle _shown, _display;
    private Rect2 _area;
    private (uint Width, uint Height)? _fixed;
    private bool _clocked;
    private string? _sceneLoad;
    private readonly SceneHostSession _scene = new();
    private readonly SceneNotices _sceneNotices = new();

    /// <summary>The frames recorded since the stage was made, never going back: what readbacks are numbered by.</summary>
    private long _run;

    /// <summary>Each frame recorded and not yet known finished, with the renderer's frame it was submitted in.</summary>
    private readonly Queue<(long Run, long In)> _unfinished = new();
    private long _finished = -1;

    public SpinePlan? Plan { get; private set; }

    /// <summary>The stage is a silent follower (COMPARE's saved world): it loads no sounds and plays none.</summary>
    public bool Muted { get; set; }

    /// <summary>The world is drawn over other pictures (the IDE's own panels): its frame starts see-through, not black.</summary>
    public bool SeeThrough { get; set; }

    /// <summary>F3's GPU tab follows this stage's world while it shows a plan.</summary>
    public bool Watched { get; init; }

    /// <summary>Its frames run in a GPU scope of its name, so they are timed; off where the caller opens one of its own (the IDE).</summary>
    public bool Timed { get; init; }

    /// <summary>The scene the loaded scene file belongs to, which SAVE SCENE writes back.</summary>
    public uint SceneId { get; private set; } = 1u;

    /// <summary>A scene load or save (host or gameplay asked) still has work: a paused world must run frames for it.</summary>
    public bool SceneBusy => _scene.Busy || _sceneLoad is not null;

    /// <summary>The active scene load or instance is applying its entities: a held world commits these frames so they stay.</summary>
    public bool SceneApplying => _scene.Applying;

    /// <summary>The world was put back from a snapshot: cancel any scene operation in flight and clear the GPU's scene state.</summary>
    public void SceneRestored() => _scene.Restored();

    /// <summary>The world, made at the first <see cref="Show"/>.</summary>
    public ISpineWorld? World => _world;

    public bool Active => Plan is not null;

    /// <summary>Why the world stopped (<see cref="SpineWorldFullException"/>). Its last frame stays until <see cref="Show"/> or <see cref="Restart"/>.</summary>
    public string? Fault { get; private set; }

    /// <summary>The frames the world has run since it started (its <c>frameIndex</c>); set when an earlier state is put back.</summary>
    public uint Frame { get; set; }

    public SpineSounds Sounds => _sounds;

    /// <summary>The clock this frame (<see cref="UseClock"/>).</summary>
    public float Time { get; private set; }

    public float Dt { get; private set; }

    /// <summary>This frame's input, as <see cref="Play"/> read it.</summary>
    public SpineInputFrame Live { get; private set; } = new(new uint[8], default, [], [], default, []);

    /// <summary>The frames run since the stage was made, never going back (<see cref="Xanadu.GpuBridge.IGpuBridge.OutboxFrame"/>).</summary>
    public long Runs => _run;

    /// <summary>What a live frame is given: this frame's input and clock, and where the music is. Presses and typed text go to one frame only.</summary>
    public SpineFrame LiveFrame() => LiveFrame(Time, Dt);

    public SpineFrame LiveFrame(float time, float dt)
    {
        (SpineInputFrame input, Live) = (Live, Live with { Presses = [], Text = [] });
        return new SpineFrame(input with { Music = _sounds.Now(dt) }, time, dt, Xanadu.Core.Rendering.ShaderClock.Beat, [], []);
    }

    /// <summary>An earlier world was put back: its music goes on from <paramref name="music"/>, whatever frames after it asked for.</summary>
    public void PutMusic(SpineMusicRow music) => _sounds.Put(music, _run);

    /// <summary>
    /// Runs <paramref name="plan"/>: a new plan for a world already running keeps what it can of it
    /// (<see cref="ISpineWorld.Load"/>), unless it was stopped full or <paramref name="keep"/> is false (another game);
    /// returns what it kept, or null.
    /// </summary>
    public string? Show(SpinePlan plan, bool keep = true)
    {
        keep = keep && _world is { Active: true } && Fault is null;
        Plan = plan;
        if (!Muted)
            _sounds.Use(plan.Sounds);
        _world ??= renderer.CreateSpineWorld();
        _world.SeeThrough = SeeThrough;
        if (Watched)
            renderer.Viewer.Follow(_world, name, Timed ? name : null);
        if (!keep)
            Frame = 0;
        Fault = null;
        try
        {
            _world.Load(plan, keep);
        }
        catch (SpineWorldFullException full)
        {
            // The world couldn't be made on this device (out of VRAM): the tool stays up and says why.
            Fault = full.Message;
        }
        _scene.Use(plan);
        _sceneNotices.Clear();
        _sceneLoad = null;
        if (!_display.IsValid)
        {
            _display = CanvasServer.Current.CreateItem();
            CanvasServer.Current.SetParent(_display, parent);
        }
        CanvasServer.Current.SetVisible(_display, true);
        if (!keep && Fault is null)
            QueueSceneLoad(plan);
        PlaceDisplay();
        return _world.Kept;
    }

    /// <summary>Queues the stack's scene file to be read and sent to its world on its next frame.</summary>
    private void QueueSceneLoad(SpinePlan plan)
    {
        SceneId = 1u;
        _sceneLoad = SceneStackFiles.NameOf(plan, existingOnly: true);
    }

    /// <summary>
    /// Once a host frame, before its world frame runs: drains what finished, carries out scene asks and service chunks
    /// (Storage reads and writes, inbox staging) and keeps the notices for the IDE's bar. A paused world is told to run
    /// a frame while <see cref="SceneBusy"/>.
    /// </summary>
    public void UpdateHost()
    {
        if (_world is null || Plan is not { } plan)
            return;
        Listen();
        if (Fault is not null)
            return;
        if (_sceneLoad is { } name)
        {
            _sceneLoad = null;
            _scene.LoadMainScene(plan, name);
        }
        _scene.Frame(plan, _world);
        _sceneNotices.Add(_scene.TakeNotices());
        if (_scene.LoadedSceneId is { } id)
            SceneId = id;
    }

    /// <summary>The scene notices (files loaded or saved, skipped unknown kinds, errors) since the last call.</summary>
    public List<SceneNotice> TakeSceneNotices() => _sceneNotices.Take();

    /// <summary>Asks the host session to write <paramref name="sceneId"/> to scene file <paramref name="file"/>; false without a scene.</summary>
    public bool SaveScene(uint sceneId, string file) =>
        _world is not null && Plan?.Saved.SceneId is not null && Scenes.Store is not null && _scene.Save(sceneId, file);

    /// <summary>Puts the tuned values in force at a frame put back (<see cref="InputTape.TunedAt"/>) on the world's scalars.</summary>
    public void Tune(IEnumerable<SpineTune> tunes)
    {
        if (Plan is { } plan && _world is not null)
            SpineTunes.Set(_world.Bridge, plan, tunes);
    }

    /// <summary>Hangs the picture under <paramref name="item"/>: the world outlives what showed it first.</summary>
    public void Hang(Handle item)
    {
        parent = item;
        if (_display.IsValid)
            CanvasServer.Current.SetParent(_display, item);
    }

    /// <summary>Shows or hides the picture without letting go of the plan: a world held while something else is shown.</summary>
    public void Shown(bool shown)
    {
        if (_display.IsValid)
            CanvasServer.Current.SetVisible(_display, shown && Plan is not null);
    }

    public void Hide()
    {
        renderer.Viewer.Leave(_world);
        Plan = null;
        _sceneLoad = null;
        _typing.Stop();
        _sounds.StopMusic();
        if (_display.IsValid)
            CanvasServer.Current.SetVisible(_display, false);
    }

    /// <summary>Starts the world again from nothing on the same plan.</summary>
    public void Restart()
    {
        if (Plan is not { } plan || _world is null)
            return;
        _sounds.StopMusic();
        (Frame, Fault, _clocked) = (0, null, false);
        try
        {
            _world.Load(plan);
            _scene.Use(plan);
            QueueSceneLoad(plan);
        }
        catch (SpineWorldFullException full)
        {
            Fault = full.Message;
        }
    }

    /// <summary>
    /// The size the world renders at, shown scaled into the area: one of the sizes the game runs at. Null matches the
    /// area pixel for pixel.
    /// </summary>
    public (uint Width, uint Height)? Fixed
    {
        get => _fixed;
        set
        {
            if (_fixed == value)
                return;
            _fixed = value;
            PlaceDisplay();
        }
    }

    /// <summary>Where on the frame the world is shown.</summary>
    public void Place(Rect2 area)
    {
        _area = area;
        PlaceDisplay();
    }

    /// <summary>
    /// The clock this frame: its step is how far it moved since the last, never a fixed rate, so a world runs at the
    /// same speed whatever the frame rate, stands still while paused, and a hitch or a scrub back moves it no more than
    /// <see cref="LongestStep"/> (or not at all).
    /// </summary>
    public void UseClock(float seconds)
    {
        Dt = _clocked ? Math.Clamp(seconds - Time, 0f, LongestStep) : 0f;
        Time = seconds;
        _clocked = true;
    }

    /// <summary>
    /// Reads the player's input for the world: <paramref name="pointer"/> is on the frame, carried onto the target's
    /// pixels; the keys and pads only while <paramref name="keys"/>, the buttons only while <paramref name="buttons"/>.
    /// Also takes in what finished frames sent back, and plays the sounds they asked for, whether or not a frame runs.
    /// </summary>
    public void Play(MoonWorks.Input.Inputs inputs, Vector2 pointer, bool keys, bool buttons)
    {
        if (_world is null || Plan is null)
            return;
        Listen();
        if (_area.Size.X <= 0f || _area.Size.Y <= 0f)
            return;
        Vector2 onTarget = (pointer - _area.Position) / _area.Size * new Vector2(_width, _height);
        Live = SpineInput.Read(inputs, onTarget, keys, buttons) with { Text = _typing.Take(_world.Bridge, keys) };
    }

    /// <summary>Takes in what the frames the GPU has finished sent back.</summary>
    private void Listen()
    {
        if (_world is null || Fault is not null)
            return;
        long done = renderer.NewestFinished();
        while (_unfinished.TryPeek(out (long Run, long In) next) && next.In <= done)
            _finished = _unfinished.Dequeue().Run;
        try
        {
            _world.Listen(_finished);
        }
        catch (SpineWorldFullException full)
        {
            // The author's world, not the tool, ran out: it stops here and says why.
            Fault = full.Message;
        }
        if (!Muted)
            _sounds.Play(_world.Bridge, Frame);
    }

    /// <summary>
    /// Runs one frame on <paramref name="given"/> (<see cref="LiveFrame"/>, or a tape's), cut at a step or not, before
    /// what the frame's own <paramref name="commands"/> hold (<see cref="SentAtOnce"/>).
    /// </summary>
    public void Run(CommandBuffer commands, SpineFrame given, DebugStepCut? cut = null)
    {
        if (Plan is not { } plan || _world is null)
            return;
        Listen();
        if (Fault is not null)
            return;
        FitTarget();
        if (!Muted)
            _sounds.Recording(Frame, given.Input.Music);
        SpineInput.Send(_world.Bridge, given.Input);
        Songs.Update(_world.Bridge, Frame, _run);
        SpineTunes.Set(_world.Bridge, plan, given.Tunes);
        SpineWorldEdits.Send(_world.Bridge, plan, given.Edits);
        using var own = new SentAtOnce(commands.Device);
        using GpuScope scope = Timed ? own.Commands.Scope(name, whole: true) : default;
        try
        {
            _world.RunFrame(own.Commands, _target!, _run, _finished, new SpineClock(Frame, given.Time, given.Dt, given.Beat), cut);
        }
        catch (SpineWorldFullException full)
        {
            Fault = full.Message;
            return;
        }
        _unfinished.Enqueue((_run++, renderer.FrameNumber + 1));
        Frame++;
    }

    /// <summary>The undo journal and the last edit's outcome as the world last reported them (<see cref="SpineWorldEdits"/>).</summary>
    public SpineEdits.Status? Edits => Plan is { } plan && _world is not null ? SpineWorldEdits.Status(_world.Bridge, plan) : null;

    /// <summary>
    /// The target matches the area it is shown in, pixel for pixel (the host's frame is the 1920x1080 design space),
    /// so a bigger area renders more pixels, never the same ones stretched; or it is the <see cref="Fixed"/> size.
    /// Remade only when the size changes, as a frame is about to fill it: until then the last picture shows, stretched.
    /// </summary>
    private void FitTarget()
    {
        uint width = (uint)Math.Max(1f, MathF.Round(_area.Size.X)), height = (uint)Math.Max(1f, MathF.Round(_area.Size.Y));
        if (_area.Size.X <= 0f || _area.Size.Y <= 0f)
            (width, height) = _target is null ? (960u, 540u) : (_width, _height);
        if (_fixed is { } size)
            (width, height) = size;
        if (_target is not null && width == _width && height == _height)
            return;
        Texture? old = _target;
        _target = renderer.CreateTarget(name, width, height);
        (_width, _height) = (width, height);
        if (_shown.IsValid)
            renderer.Textures[_shown.Id] = _target;
        else
            _shown = renderer.Shown(_target);
        renderer.Retire(old);
        PlaceDisplay();
    }

    private void PlaceDisplay()
    {
        if (!_display.IsValid || !_shown.IsValid || _area.Size.X <= 0f || _area.Size.Y <= 0f)
            return;
        CanvasServer.Current.Clear(_display);
        CanvasServer.Current.AddTextureRegion(_display, _area, new Rect2(0f, 0f, 1f, 1f), Colors.White, _shown);
    }

    public void Dispose()
    {
        _typing.Stop();
        _sounds.Dispose();
        renderer.Viewer.Leave(_world);
        _world?.Dispose();
        _world = null;
        if (_display.IsValid)
            CanvasServer.Current.Free(_display);
        if (_shown.IsValid)
            renderer.Textures.Remove(_shown.Id);
        renderer.Retire(_target);
        _target = null;
    }
}
