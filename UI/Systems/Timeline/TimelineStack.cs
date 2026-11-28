using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Core.Timeline;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Timeline;

/// <summary>A mark as the timeline stack's <c>Mark</c> (Assets/Shaders/Engine/timeline/marks.slang).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct TimelineMark(Vector4 Place, Vector4 Colour, Vector4 Other, uint Kind, uint Curve, uint Flags, float Width)
{
    public const uint Line = 0, Playhead = 1, KeySquare = 2, KeyDiamond = 3, KeyCircle = 4, Band = 5, StepBand = 6, Bar = 7, Hairline = 8;
    public const uint Gradient = 9, Polygon = 10;
    public const uint Clamped = 1, Pixels = 2, Outline = 4, EdgeStart = 8, EdgeEnd = 16;
}

/// <summary>
/// One timeline on the GPU (Assets/Shaders/Engine/timeline): the marks its owner draws this frame
/// (<see cref="TimelinePainter"/>), in time across and pixels down, placed and drawn by the stack over the owner's own
/// drawing (under it: what the owner still draws itself is its text); and what the pointer is on (<see cref="TimelineAnswer"/>), worked out there and read back a few frames late.
/// Kept on the timeline's entity (<see cref="TimelineLayer"/>).
/// </summary>
public sealed class TimelineStack
{
    private const string Shader = "Assets/Shaders/Engine/timeline";

    /// <summary>Samples of a band's curve over its span (the stack's <c>SAMPLES</c>).</summary>
    public const int Samples = 49;

    public readonly CanvasMaterial Material = new(Shader);
    private readonly List<TimelineMark> _marks = [];
    private readonly List<float> _curves = [];
    private readonly List<Vector2> _points = [];
    private readonly Dictionary<EasePreset, int> _presetCurves = [];
    private readonly TimelinePicks _picks = new();
    private Handle _item, _parent;
    private Rect2 _placed;

    /// <summary>The marks' axis this frame.</summary>
    public TimelineAxis Axis { get; private set; }

    /// <summary>
    /// Starts this frame's marks, shown: drawn with <paramref name="parent"/>'s own drawing, across <paramref name="panel"/>
    /// (in <paramref name="parent"/>'s space, where the marks are), with time running as <paramref name="axis"/> says.
    /// </summary>
    public void Begin(Handle parent, Rect2 panel, TimelineAxis axis)
    {
        if (!_item.IsValid)
        {
            _item = CanvasServer.Current.CreateItem();
            CanvasServer.Current.SetMaterial(_item, Material);
            // Under its owner's own drawing, which is its text.
            CanvasServer.Current.SetZIndex(_item, -1);
        }

        if (_parent != parent)
        {
            _parent = parent;
            CanvasServer.Current.SetParent(_item, parent);
        }

        if (panel != _placed)
        {
            _placed = panel;
            CanvasServer.Current.Clear(_item);
            CanvasServer.Current.AddRect(_item, panel, Colors.White);
            Material.Set("origin", panel.Position);
            Material.Set("area", Vector2.Max(panel.Size, Vector2.One));
        }

        CanvasServer.Current.SetVisible(_item, true);
        Axis = axis;
        Material.Set("axis", new Vector4((float)axis.StartMs, (float)axis.EndMs, axis.Left, axis.Right));
        _marks.Clear();
        _curves.RemoveRange(0, _curves.Count);
        _points.Clear();
        _presetCurves.Clear();
    }

    public void Add(in TimelineMark mark) => _marks.Add(mark);

    /// <summary>A polygon's corners, from its anchor, added to this frame's points; where they start.</summary>
    public uint Points(ReadOnlySpan<Vector2> corners)
    {
        int at = _points.Count;
        foreach (Vector2 corner in corners)
            _points.Add(corner);
        return (uint)at;
    }

    /// <summary>Where a preset's curve is in this frame's curves, sampled the first time it is asked for.</summary>
    public uint Curve(EasePreset preset)
    {
        if (!_presetCurves.TryGetValue(preset, out int at))
            _presetCurves[preset] = at = (int)Curve(t => EasePresets.Progress(preset, t));
        return (uint)at;
    }

    /// <summary>A curve's speed over its span, sampled and held to its peak, added to this frame's curves.</summary>
    public uint Curve(Func<float, float> progress)
    {
        int at = _curves.Count;
        float peak = 0f;
        for (int s = 0; s < Samples; s++)
        {
            float speed = TimelineEaseBand.Speed(progress, s / (float)(Samples - 1));
            _curves.Add(speed);
            peak = Math.Max(peak, Math.Abs(speed));
        }

        for (int s = at; s < _curves.Count; s++)
            _curves[s] = peak > 0 ? _curves[s] / peak : 0f;
        return (uint)at;
    }

    /// <summary>Hands this frame's marks to the stack.</summary>
    public void Send()
    {
        Material.Lists.Size("marks", Math.Max(_marks.Count, 1));
        Material.Lists.Set<TimelineMark>("marks", CollectionsMarshal.AsSpan(_marks));
        Material.Lists.Size("curves", Math.Max(_curves.Count, 1));
        Material.Lists.Set<float>("curves", _curves.Count > 0 ? CollectionsMarshal.AsSpan(_curves) : [0f]);
        Material.Lists.Size("points", Math.Max(_points.Count, 1));
        Material.Lists.Set<Vector2>("points", _points.Count > 0 ? CollectionsMarshal.AsSpan(_points) : [Vector2.Zero]);
        Material.Set("markCount", _marks.Count);
    }

    /// <summary>Lets go of its canvas item, when its timeline goes.</summary>
    public void Free()
    {
        if (_item.IsValid)
            CanvasServer.Current.Free(_item);
        _item = default;
    }

    /// <summary>Shows or hides its marks, with the owner's drawing.</summary>
    public void Show(bool shown)
    {
        if (!!_item.IsValid)
            CanvasServer.Current.SetVisible(_item, shown);
    }

    /// <summary>Asks the stack what the pointer at <paramref name="pointer"/> is on in <paramref name="scene"/> (and what <paramref name="box"/> touches).</summary>
    public void Ask(TimelineScene scene, Vector2 pointer, Rect2 box) => _picks.Ask(Material, scene, pointer, box);

    /// <summary>The newest answer the stack has sent back, or null before the first.</summary>
    public TimelineAnswer? Answer => _picks.Read(Material);

    /// <summary>Colour as the stack takes it: a theme role resolved under the tools' theme.</summary>
    public static Vector4 Plain(Color colour)
    {
        Color c = UiPaint.Resolve(colour, UiThemes.Default);
        return new Vector4(c.R, c.G, c.B, c.A);
    }
}

/// <summary>A timeline's <see cref="TimelineStack"/>, on its entity beside its <see cref="TimelineFrame"/>.</summary>
public readonly struct TimelineLayer(TimelineStack stack) : IComponent
{
    public readonly TimelineStack Stack = stack;
}
