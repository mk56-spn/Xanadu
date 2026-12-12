using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Spine;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Live offscreen Spine preview for the Shader IDE:
/// compiles Spine <c>.xs</c> modules through <see cref="SpineModules"/>, runs them via an isolated
/// <see cref="ISpineWorld"/> onto an offscreen target the size of the preview's area in frame pixels, supports <see cref="DebugStepCut"/> stepping,
/// feeds <see cref="EditorTuning"/> scalars through <see cref="IGpuBridge"/>, and reads back
/// <see cref="FrameRanges.List"/> for VALUE/COST pixel maps.
/// </summary>
internal sealed class SpinePreview(CanvasRenderer renderer, Handle backdrop) : IDisposable
{
    private static readonly OutboxId<uint> RangesOutbox = new(FrameRanges.List);
    private static readonly OutboxId<uint> LoopHitsOutbox = new(SpineLoopHits.Outbox);
    private readonly SpineInspection _inspection = new();

    private readonly CanvasRenderer _renderer = renderer;
    private readonly Handle _backdrop = backdrop;
    private ISpineWorld? _host;
    private Texture? _target;
    private uint _width;
    private uint _height;
    private Handle _shown;
    private Handle _display;
    private SpinePlan? _plan;
    private Rect2 _area;
    private Vector2 _pointer;
    private readonly SpineSounds _sounds = new();
    private long _frameIndex;
    private float _time;
    private float _dt;
    private bool _clocked;

    /// <summary>The most one frame's step moves a world: a hitch longer than this plays slower, not in one jump.</summary>
    private const float LongestStep = 0.1f;
    private int? _stepCut;

    public bool Active => _plan is not null;

    /// <summary>
    /// Why the world stopped: it ran past a cap or aimed at a dead entity (<see cref="SpineWorldFullException"/>). The
    /// preview stops running it, keeping its last frame, until the next compile or RESET; null while it runs.
    /// </summary>
    public string? Fault { get; private set; }

    public SpinePlan? Plan => _plan;

    public IGpuBridge? Bridge => _host?.Bridge;

    /// <summary>How full the world's caps are (<see cref="WorldGauges"/>); null before any came back.</summary>
    public SpineWorldGauges? Gauges => _host?.Gauges;

    public int? StepCut { get => _stepCut; set => _stepCut = value; }

    /// <summary>True when <paramref name="label"/> or <paramref name="source"/> is a 3-Doll Spine module.</summary>
    public static bool IsSpine(string label, string source)
    {
        if (label.Contains("Spine/", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Spine\\", StringComparison.OrdinalIgnoreCase))
            return true;

        if (source.Contains("import xanadu;", StringComparison.Ordinal))
            return false;

        foreach (string line in source.Split('\n'))
        {
            string t = line.TrimStart();
            if (t.StartsWith("component ", StringComparison.Ordinal)
                || t.StartsWith("public component ", StringComparison.Ordinal)
                || t.StartsWith("tag ", StringComparison.Ordinal)
                || t.StartsWith("public tag ", StringComparison.Ordinal)
                || t.StartsWith("pool ", StringComparison.Ordinal)
                || t.StartsWith("module ", StringComparison.Ordinal)
                || t.StartsWith("use ", StringComparison.Ordinal)
                || t.Contains("each entity ", StringComparison.Ordinal)
                || t.Contains("each corner ", StringComparison.Ordinal)
                || (t.Contains("each fragment ", StringComparison.Ordinal) && t.Contains(" of entity ", StringComparison.Ordinal)))
                return true;
        }
        return false;
    }

    public static PreviewBuild Compile(string label, string source, SpineInstrumentation? instrumentation = null)
    {
        SpineBackend.LibraryPath ??= GamePaths.Full("Assets/Shaders/Library");
        string spineRoot = GamePaths.Full("Assets/Shaders/Spine");
        // The IDE's builds guard their loops: one that never ends is a problem on its line, not a lost device.
        SpinePlan plan = SpineModules.CompileWithImports(Files(label, source), [spineRoot], instrumentation, guardLoops: true);
        ShaderParam[] parms =
        [
            .. plan.Scalars.Where(s => !SpinePick.Owns(s.Name)).Select(s => new ShaderParam(
                s.Name, s.Offset, s.Size,
                IsInt: s.Type.StartsWith("uint", StringComparison.Ordinal) || s.Type.StartsWith("int", StringComparison.Ordinal),
                Default: s.Default,
                IsUnsigned: s.Type.StartsWith("uint", StringComparison.Ordinal))
            {
                Options = s.Options,
            })
        ];
        return new PreviewBuild(plan, parms);
    }

    /// <summary>
    /// The stack's files as the joined source carries them (<see cref="ShaderStack.Join"/> marks each with
    /// <c>#line 1 "label"</c>), its stand-in shade left out: each compiles as its own module, so an open file stands in
    /// for the copy on disk that another one uses.
    /// </summary>
    private static List<(string Label, string Text)> Files(string label, string source)
    {
        List<(string Label, int Line)> marks = SlangShaders.LineMarks(source);
        if (marks.Count == 0)
            return [(label, source)];
        string[] lines = source.ReplaceLineEndings("\n").Split('\n');
        var files = new List<(string Label, string Text)>();
        for (int m = 0; m < marks.Count; m++)
        {
            int from = marks[m].Line - 1, to = m + 1 < marks.Count ? marks[m + 1].Line - 2 : lines.Length;
            if (!marks[m].Label.EndsWith("(no shade)", StringComparison.Ordinal))
                files.Add((marks[m].Label, string.Join('\n', lines[from..to])));
        }

        return files;
    }

    /// <summary>
    /// Runs <paramref name="plan"/>: a recompile of the stack already running keeps what it can of its world
    /// (<see cref="ISpineWorld.Load"/>), unless that world was stopped full; returns what it kept, or null.
    /// </summary>
    public string? Show(SpinePlan plan)
    {
        bool keep = _host is { Active: true } && Fault is null;
        _plan = plan;
        _frameIndex = 0;
        _clocked = false;
        Fault = null;
        _host ??= _renderer.CreateSpineWorld();
        _host.Load(plan, keep);

        FitTarget();
        if (!_display.IsValid)
        {
            _display = CanvasServer.Current.CreateItem();
            CanvasServer.Current.SetParent(_display, _backdrop);
        }
        CanvasServer.Current.SetVisible(_display, true);
        PlaceDisplay();
        return _host.Kept;
    }

    public void Hide()
    {
        _plan = null;
        if (_display.IsValid)
            CanvasServer.Current.SetVisible(_display, false);
    }

    /// <summary>The entity INSPECT picked and what it holds (<see cref="SpineInspection"/>).</summary>
    public SpineInspection Inspection => _inspection;

    /// <summary>The pixel inspector's pixel (<see cref="PixelInspect.Uniform"/>) picks what the world draws there.</summary>
    public void UseProbe(string uniform, Vector4 value)
    {
        if (uniform == PixelInspect.Uniform)
            _inspection.Aim(value.Z > 0 ? new Vector2(value.X, value.Y) : null);
    }

    /// <summary>Snapshots the running world into the one slot the IDE keeps (taken at the next frame).</summary>
    public bool KeepState()
    {
        if (_host is not { Active: true } || Fault is not null)
            return false;
        _host.Snapshot(0);
        return true;
    }

    /// <summary>Puts the kept world back at the next frame; not into a world stopped full (RESET that first).</summary>
    public bool RestoreState() => _host is { Active: true } && Fault is null && _host.Restore(0);

    public void Reset()
    {
        if (_plan is { } plan && _host is not null)
        {
            _frameIndex = 0;
            _clocked = false;
            Fault = null;
            _host.Load(plan);
        }
    }

    /// <summary>
    /// The size the world renders at, shown scaled into the preview's area: one of the sizes the game runs at, to see
    /// it as it will be there. Null matches the area pixel for pixel.
    /// </summary>
    public (uint Width, uint Height)? Fixed
    {
        get => _fixed;
        set
        {
            if (_fixed == value)
                return;
            _fixed = value;
            if (_plan is null)
                return;
            FitTarget();
            PlaceDisplay();
        }
    }

    private (uint Width, uint Height)? _fixed;

    public void Place(Rect2 area)
    {
        _area = area;
        if (_plan is null)
            return;
        FitTarget();
        PlaceDisplay();
    }

    /// <summary>
    /// The preview's clock this frame: its step is how far the clock moved since the last, never a fixed rate, so a
    /// world runs at the same speed whatever the frame rate, stands still while paused, and a hitch or a scrub back
    /// moves it no more than <see cref="LongestStep"/> (or not at all).
    /// </summary>
    public void UseClock(float seconds)
    {
        _dt = _clocked ? Math.Clamp(seconds - _time, 0f, LongestStep) : 0f;
        _time = seconds;
        _clocked = true;
    }

    public void Update(Vector2 pointer, EditorTuning tuning)
    {
        if (_plan is null || _host is null)
            return;

        _pointer = pointer;
        IGpuBridge bridge = _host.Bridge;
        _sounds.Hear(bridge, _frameIndex);
        foreach (SpineScalarSlot s in _plan.Scalars)
        {
            if (tuning.Value(s.Name) is not { } v)
                continue;
            switch (s.Size)
            {
                case 4 when s.Type.StartsWith("uint", StringComparison.Ordinal):
                    uint whole = (uint)Math.Max(0f, MathF.Round(v.X));
                    bridge.SetScalar(s.Name, in whole);
                    break;
                case 4 when s.Type.StartsWith("int", StringComparison.Ordinal):
                    int signed = (int)MathF.Round(v.X);
                    bridge.SetScalar(s.Name, in signed);
                    break;
                case 4:
                    float f = v.X;
                    bridge.SetScalar(s.Name, in f);
                    break;
                case 8:
                    var v2 = new Vector2(v.X, v.Y);
                    bridge.SetScalar(s.Name, in v2);
                    break;
                case 12:
                    var v3 = new Vector3(v.X, v.Y, v.Z);
                    bridge.SetScalar(s.Name, in v3);
                    break;
                default:
                    bridge.SetScalar(s.Name, in v);
                    break;
            }
        }
    }

    /// <summary>The player's input for the world: the pointer from the preview's area onto its target's pixels.</summary>
    public void Play(MoonWorks.Input.Inputs inputs, bool keys, bool buttons)
    {
        if (_plan is null || _host is null || _area.Size.X <= 0f || _area.Size.Y <= 0f)
            return;
        Vector2 onTarget = (_pointer - _area.Position) / _area.Size * new Vector2(_width, _height);
        SpineInput.Send(_host.Bridge, inputs, onTarget, keys, buttons);
    }

    /// <summary>Saves the world's file-backed <c>pool Buffer</c>s (<see cref="ISpineWorld.SaveBuffers"/>): how many will be.</summary>
    public int SaveBuffers() => _host?.SaveBuffers() ?? 0;

    /// <summary>The buffer saves that finished since the last call.</summary>
    public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => _host?.TakeBufferSaves() ?? [];

    public void Render(CommandBuffer commands)
    {
        if (_plan is null || _host is null || _target is null || Fault is not null)
            return;
        DebugStepCut? cut = _stepCut is { } s ? new DebugStepCut(s) : null;
        _sounds.Recording(_frameIndex);
        _inspection.Run(_host.Bridge, _plan);
        try
        {
            _host.RunFrame(commands, _target, _frameIndex, Math.Max(0, _frameIndex - 1), _time, _dt, Xanadu.Core.Rendering.ShaderClock.Beat, cut);
        }
        catch (SpineWorldFullException full)
        {
            // The author's world, not the tool, ran out: it stops here and says why.
            Fault = full.Message;
            return;
        }
        _frameIndex++;
    }

    /// <summary>The guarded loops threads ran out of spins in since the plan loaded, and how many threads (<see cref="SpineLoopHits"/>).</summary>
    public List<(XSlang.Compiler.SpineLoopSite Site, uint Threads)> LoopHits() =>
        _host is null || _plan is not { LoopSites.Count: > 0 } plan ? [] : SpineLoopHits.Read(plan.LoopSites, _host.Bridge.ReadOutbox(LoopHitsOutbox));

    public (float Low, float High)? ReadRange(int slot)
    {
        if (_host is null)
            return null;
        ReadOnlySpan<uint> words = _host.Bridge.ReadOutbox(RangesOutbox);
        if (words.IsEmpty)
            return null;
        return FrameRanges.Read(MemoryMarshal.AsBytes(words), slot);
    }

    /// <summary>
    /// The target matches the area it is shown in, pixel for pixel (the host's frame is the 1920x1080 design space),
    /// so a bigger preview renders more pixels, never the same ones stretched; or it is the <see cref="Fixed"/> size.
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
        _target = _renderer.CreateTarget("spine ide preview", width, height);
        (_width, _height) = (width, height);
        if (_shown.IsValid)
            _renderer.Textures[_shown.Id] = _target;
        else
            _shown = _renderer.Shown(_target);
        old?.Dispose();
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
        _host?.Dispose();
        _host = null;
        if (_display.IsValid)
            CanvasServer.Current.Free(_display);
        if (_shown.IsValid)
            _renderer.Textures.Remove(_shown.Id);
        _target?.Dispose();
        _target = null;
    }
}
