using System.Collections.Generic;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// GPU-rendered PERF lanes (<c>Assets/Shaders/Editor/perf_lanes</c>): uploads up to 8 passes'
/// 10 s GPU timing histories (600 slots, a sixtieth of a second each) to the lanes stack and draws them inside the PERF footer dock.
/// </summary>
internal sealed class PerfLanesView : IDisposable
{
    public const int MaxLanes = 8;
    private const string Shader = "Assets/Shaders/Editor/perf_lanes";

    private static readonly Color[] LanePalette =
    [
        Palette.Cyan, Palette.Lime, Palette.Gold, Palette.Pink,
        new("#7ab8ff"), new("#ff9b6a"), new("#c084fc"), new("#5eead4"),
    ];

    private readonly CanvasPipelines _pipelines;
    private readonly Handle _item;
    private CanvasMaterial? _material;
    private readonly float[] _history = new float[MaxLanes * PerfTracker.HistoryLength];
    private readonly Vector4[] _colours = new Vector4[MaxLanes];
    private readonly float[] _marks = new float[MaxLanes];
    private readonly float[] _sorted = new float[PerfTracker.HistoryLength];
    private Rect2 _area;
    private bool _shown;

    public PerfLanesView(CanvasRenderer renderer, Handle parent, int zIndex)
    {
        _pipelines = renderer.Pipelines;
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, parent);
        CanvasServer.Current.SetZIndex(_item, zIndex);
        CanvasServer.Current.SetVisible(_item, false);
    }

    public static Color ColourOf(int index) => LanePalette[index % LanePalette.Length];

    public void Show(bool visible)
    {
        if (_shown == visible)
            return;
        _shown = visible;
        CanvasServer.Current.SetVisible(_item, visible);
    }

    public void Update(IReadOnlyList<PerfTracker.PassPerf> passes, int head, int selectedIndex, Rect2 area)
    {
        if (!_shown || area.Size.X < 8 || area.Size.Y < 8)
            return;
        EnsureMaterial();
        Place(area);

        int count = Math.Min(passes.Count, MaxLanes);
        for (int i = 0; i < count; i++)
        {
            PerfTracker.PassPerf pass = passes[i];
            int offset = i * PerfTracker.HistoryLength;
            Array.Copy(pass.History, 0, _history, offset, PerfTracker.HistoryLength);
            _marks[i] = Mark(pass.History);
            Color c = ColourOf(i);
            _colours[i] = new Vector4(c.R, c.G, c.B, 1f);
        }

        _material!.Lists.Set<float>("history", _history.AsSpan());
        _material.Lists.Set<Vector4>("colours", _colours.AsSpan());
        _material.Lists.Set<float>("marks", _marks.AsSpan());
        _material.Set("laneCount", count);
        _material.Set("head", head);
        _material.Set("selected", selectedIndex);
    }

    /// <summary>
    /// The lane's ms line: a round value (1, 2 or 5 a power of ten) just over what the pass usually takes (the 95th
    /// percentile of the history, so a lone spike doesn't move it), drawn halfway up; the lane's top is twice it, which
    /// leaves headroom above the trace before anything clips.
    /// </summary>
    private float Mark(float[] history)
    {
        Array.Copy(history, _sorted, history.Length);
        Array.Sort(_sorted);
        float usual = MathF.Max(_sorted[(int)(_sorted.Length * 0.95f)] * 1.2f, 0.001f);
        float power = MathF.Pow(10, MathF.Floor(MathF.Log10(usual)));
        foreach (float step in (ReadOnlySpan<float>)[1, 2, 5, 10])
        {
            if (usual <= step * power)
                return step * power;
        }

        return 10 * power;
    }

    private void EnsureMaterial()
    {
        if (_material is not null)
            return;
        _material = new CanvasMaterial(Shader);
        CanvasServer.Current.SetMaterial(_item, _material);
    }

    private void Place(Rect2 area)
    {
        if (area == _area)
            return;
        _area = area;
        CanvasServer.Current.Clear(_item);
        CanvasServer.Current.AddRect(_item, area, Colors.White);
    }

    public void Dispose()
    {
        CanvasServer.Current.Free(_item);
        if (_material is not null)
            _pipelines.Forget(_material);
    }
}
