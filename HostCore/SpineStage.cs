using System;
using System.Numerics;
using MoonWorks.Graphics;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>
/// A Spine stack running: its world, the target it draws into, shown in a canvas item over an area, its clock, the
/// player's input and its sounds. The one way a Spine game runs (Docs/xslang/spine.md §12.8): the Shader IDE's preview
/// wraps one with its tools, the game exe's <c>--stack</c> shows one over the whole frame, so "it works in the IDE"
/// means it works in the game.
/// </summary>
internal sealed class SpineStage(CanvasRenderer renderer, Handle parent, string name) : IDisposable
{
    /// <summary>The most one frame's step moves a world: a hitch longer than this plays slower, not in one jump.</summary>
    private const float LongestStep = 0.1f;

    private readonly SpineSounds _sounds = new();
    private ISpineWorld? _world;
    private Texture? _target;
    private uint _width, _height;
    private Handle _shown, _display;
    private Rect2 _area;
    private (uint Width, uint Height)? _fixed;
    private long _frame;
    private bool _clocked;

    public SpinePlan? Plan { get; private set; }

    /// <summary>The world, made at the first <see cref="Show"/>.</summary>
    public ISpineWorld? World => _world;

    public bool Active => Plan is not null;

    /// <summary>
    /// Why the world stopped: it ran past a cap or aimed at a dead entity (<see cref="SpineWorldFullException"/>). The
    /// stage stops running it, keeping its last frame, until the next <see cref="Show"/> or <see cref="Restart"/>.
    /// </summary>
    public string? Fault { get; private set; }

    /// <summary>The frames run since the plan loaded or the world started again.</summary>
    public long Frame => _frame;

    /// <summary>The clock this frame (<see cref="UseClock"/>).</summary>
    public float Time { get; private set; }

    public float Dt { get; private set; }

    /// <summary>This frame's input, as <see cref="Play"/> read it.</summary>
    public SpineInputFrame Live { get; private set; } = new(new uint[8], default, []);

    /// <summary>
    /// Runs <paramref name="plan"/>: a new plan for a world already running keeps what it can of it
    /// (<see cref="ISpineWorld.Load"/>), unless it was stopped full; returns what it kept, or null.
    /// </summary>
    public string? Show(SpinePlan plan)
    {
        bool keep = _world is { Active: true } && Fault is null;
        Plan = plan;
        _sounds.Use(plan.Sounds);
        _world ??= renderer.CreateSpineWorld();
        Begin();
        _world.Load(plan, keep);
        FitTarget();
        if (!_display.IsValid)
        {
            _display = CanvasServer.Current.CreateItem();
            CanvasServer.Current.SetParent(_display, parent);
        }
        CanvasServer.Current.SetVisible(_display, true);
        PlaceDisplay();
        return _world.Kept;
    }

    public void Hide()
    {
        Plan = null;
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
        Begin();
        _world.Load(plan);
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
            Refit();
        }
    }

    /// <summary>Where on the frame the world is shown.</summary>
    public void Place(Rect2 area)
    {
        _area = area;
        Refit();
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
    /// Also plays the sounds the newest frame read back asked for.
    /// </summary>
    public void Play(MoonWorks.Input.Inputs inputs, Vector2 pointer, bool keys, bool buttons)
    {
        if (_world is null || Plan is null)
            return;
        _sounds.Hear(_world.Bridge, _frame);
        if (_area.Size.X <= 0f || _area.Size.Y <= 0f)
            return;
        Vector2 onTarget = (pointer - _area.Position) / _area.Size * new Vector2(_width, _height);
        Live = SpineInput.Read(inputs, onTarget, keys, buttons);
    }

    /// <summary>Runs one frame on this frame's input and clock.</summary>
    public void Render(CommandBuffer commands) => Run(commands, Live, Time, Dt);

    /// <summary>Runs one frame on <paramref name="input"/> and the clock given (a replay's), cut at a step or not.</summary>
    public void Run(CommandBuffer commands, SpineInputFrame input, float time, float dt, DebugStepCut? cut = null)
    {
        if (Plan is null || _world is null || _target is null || Fault is not null)
            return;
        _sounds.Recording(_frame);
        SpineInput.Send(_world.Bridge, input);
        try
        {
            _world.RunFrame(commands, _target, _frame, Math.Max(0, _frame - 1), time, dt, Xanadu.Core.Rendering.ShaderClock.Beat, cut);
        }
        catch (SpineWorldFullException full)
        {
            // The author's world, not the tool, ran out: it stops here and says why.
            Fault = full.Message;
            return;
        }
        _frame++;
    }

    private void Begin()
    {
        _frame = 0;
        _clocked = false;
        Fault = null;
    }

    private void Refit()
    {
        if (Plan is null)
            return;
        FitTarget();
        PlaceDisplay();
    }

    /// <summary>
    /// The target matches the area it is shown in, pixel for pixel (the host's frame is the 1920x1080 design space),
    /// so a bigger area renders more pixels, never the same ones stretched; or it is the <see cref="Fixed"/> size.
    /// Remade only when the size changes.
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
        _sounds.Dispose();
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
