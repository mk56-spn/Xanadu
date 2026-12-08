using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Rendering.Spine;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Live offscreen Spine preview for the Shader IDE (Docs/xslang/spine.md §8.5):
/// compiles Spine <c>.xs</c> modules through <see cref="SpineModules"/>, runs them via an isolated
/// <see cref="SpineHost"/> onto an offscreen 16:9 Surface, supports <see cref="DebugStepCut"/> stepping,
/// feeds <see cref="EditorTuning"/> scalars through <see cref="IGpuBridge"/>, and reads back
/// <see cref="FrameRanges.List"/> for VALUE/COST pixel maps.
/// </summary>
internal sealed class SpinePreview(CanvasRenderer renderer, Handle backdrop) : IDisposable
{
    private const uint PreviewWidth = 960;
    private const uint PreviewHeight = 540;
    private static readonly OutboxId<uint> RangesOutbox = new(FrameRanges.List);

    private readonly CanvasRenderer _renderer = renderer;
    private readonly Handle _backdrop = backdrop;
    private SpineHost? _host;
    private Texture? _target;
    private Handle _shown;
    private Handle _display;
    private SpinePlan? _plan;
    private Rect2 _area;
    private long _frameIndex;
    private float _time;
    private float _dt = 1f / 60f;
    private int? _stepCut;

    public bool Active => _plan is not null;

    public SpinePlan? Plan => _plan;

    public IGpuBridge? Bridge => _host?.Bridge;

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
        SpinePlan plan = SpineModules.CompileWithImports([(label, source)], [spineRoot], instrumentation);
        ShaderParam[] parms =
        [
            .. plan.Scalars.Select(s => new ShaderParam(
                s.Name, s.Offset, s.Size,
                IsInt: false,
                Default: Vector4.Zero))
        ];
        return new PreviewBuild(plan, parms);
    }

    public void Show(SpinePlan plan)
    {
        _plan = plan;
        _frameIndex = 0;
        _host ??= _renderer.CreateSpineHost();
        _host.Load(plan);

        if (_target is null)
        {
            _target = _renderer.CreateTarget("spine ide preview", PreviewWidth, PreviewHeight);
            _shown = _renderer.Shown(_target);
        }

        if (!_display.IsValid)
        {
            _display = CanvasServer.Current.CreateItem();
            CanvasServer.Current.SetParent(_display, _backdrop);
        }
        CanvasServer.Current.SetVisible(_display, true);
        PlaceDisplay();
    }

    public void Hide()
    {
        _plan = null;
        if (_display.IsValid)
            CanvasServer.Current.SetVisible(_display, false);
    }

    public void Reset()
    {
        if (_plan is { } plan && _host is not null)
        {
            _frameIndex = 0;
            _host.Load(plan);
        }
    }

    public void Place(Rect2 area)
    {
        _area = area;
        if (_plan is not null)
            PlaceDisplay();
    }

    public void UseClock(float seconds, float dt)
    {
        _time = seconds;
        _dt = dt > 0f ? dt : 1f / 60f;
    }

    public void Update(Vector2 pointer, EditorTuning tuning)
    {
        if (_plan is null || _host is null)
            return;

        IGpuBridge bridge = _host.Bridge;
        foreach (SpineScalarSlot s in _plan.Scalars)
        {
            if (tuning.Value(s.Name) is not { } v)
                continue;
            switch (s.Size)
            {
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

    public void Render(CommandBuffer commands)
    {
        if (_plan is null || _host is null || _target is null)
            return;
        DebugStepCut? cut = _stepCut is { } s ? new DebugStepCut(s) : null;
        _host.RunFrame(commands, _target, _frameIndex, Math.Max(0, _frameIndex - 1), _time, _dt, Xanadu.Core.Rendering.ShaderClock.Beat, cut);
        _frameIndex++;
    }

    public (float Low, float High)? ReadRange(int slot)
    {
        if (_host is null)
            return null;
        ReadOnlySpan<uint> words = _host.Bridge.ReadOutbox(RangesOutbox);
        if (words.IsEmpty)
            return null;
        return FrameRanges.Read(MemoryMarshal.AsBytes(words), slot);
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
