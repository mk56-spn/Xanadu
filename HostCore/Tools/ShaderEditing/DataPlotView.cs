using System.Globalization;
using System.Runtime.InteropServices;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// GPU numeric plot for a watched buffer column, rendered by <c>Assets/Shaders/Editor/data_plot</c>.
/// Extracts up to 64 scalar samples from the reported window bytes, uploads them to the plot stack's
/// <c>[Host] List&lt;float4&gt; samples</c>, and draws a line chart into the DATA dock's canvas slot.
/// </summary>
internal sealed class DataPlotView : IDisposable
{
    private const string Shader = "Assets/Shaders/Editor/data_plot";

    private readonly CanvasPipelines _pipelines;
    private readonly Handle _item;
    private CanvasMaterial? _material;
    private readonly Vector4[] _samples = new Vector4[WatchNodes.WindowRows];
    private Rect2 _area;
    private bool _shown;

    public DataPlotView(CanvasRenderer renderer, Handle parent, int zIndex)
    {
        _pipelines = renderer.Pipelines;
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, parent);
        CanvasServer.Current.SetZIndex(_item, zIndex);
        CanvasServer.Current.SetVisible(_item, false);
    }

    public void Show(bool visible)
    {
        if (_shown == visible)
            return;
        _shown = visible;
        CanvasServer.Current.SetVisible(_item, visible);
    }

    public void Update(byte[] bytes, int rows, BufferLayout layout, int fieldIndex, Rect2 area)
    {
        if (!_shown || area.Size.X < 8 || area.Size.Y < 8 || layout.Fields.Length == 0)
            return;
        EnsureMaterial();
        Place(area);

        BufferField field = layout.Fields[fieldIndex % layout.Fields.Length];
        int count = Math.Min(rows, _samples.Length);
        float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
        for (int r = 0; r < count; r++)
        {
            int at = r * layout.Stride + field.Offset;
            float v = at + 4 <= bytes.Length ? ReadFloat(bytes.AsSpan(at, 4), field.Kind) : 0f;
            if (!float.IsFinite(v)) v = 0f;
            _samples[r] = new Vector4(v, r, 0, 0);
            if (v < lo) lo = v;
            if (v > hi) hi = v;
        }
        if (!float.IsFinite(lo) || !float.IsFinite(hi))
            (lo, hi) = (0f, 1f);
        else if (MathF.Abs(hi - lo) < 1e-5f)
            (lo, hi) = (lo - 1f, hi + 1f);

        _material!.Lists.Set<Vector4>("samples", _samples.AsSpan(0, _samples.Length));
        _material.Set("count", count);
        _material.Set("lo", lo);
        _material.Set("hi", hi);
        _material.Set("kind", count <= 16 ? 1f : 0f);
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

    private static float ReadFloat(ReadOnlySpan<byte> bytes, ScalarKind kind) => kind switch
    {
        ScalarKind.Uint => MemoryMarshal.Read<uint>(bytes),
        ScalarKind.Int => MemoryMarshal.Read<int>(bytes),
        ScalarKind.Bool => MemoryMarshal.Read<uint>(bytes) != 0 ? 1f : 0f,
        _ => MemoryMarshal.Read<float>(bytes),
    };

    public void Dispose()
    {
        CanvasServer.Current.Free(_item);
        if (_material is not null)
            _pipelines.Forget(_material);
    }
}
