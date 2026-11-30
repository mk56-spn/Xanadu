using System.Collections.Generic;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// GPU-rendered PERF lanes (<c>Assets/Shaders/Editor/perf_lanes</c>): uploads up to 8 passes'
/// 600-frame (10 s) GPU timing histories to the lanes stack and draws them inside the PERF footer dock.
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
    private readonly float[] _peaks = new float[MaxLanes];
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
            float peak = 0.01f;
            for (int k = 0; k < PerfTracker.HistoryLength; k++)
                if (pass.History[k] > peak)
                    peak = pass.History[k];
            _peaks[i] = peak * 1.15f;
            Color c = ColourOf(i);
            _colours[i] = new Vector4(c.R, c.G, c.B, 1f);
        }

        _material!.Lists.Set<float>("history", _history.AsSpan());
        _material.Lists.Set<Vector4>("colours", _colours.AsSpan());
        _material.Lists.Set<float>("peaks", _peaks.AsSpan());
        _material.Set("laneCount", count);
        _material.Set("head", head);
        _material.Set("selected", selectedIndex);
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
