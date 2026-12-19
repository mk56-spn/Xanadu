using System.Globalization;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// GPU image viewer for a watched <c>Image&lt;T&gt;</c>, rendered by <c>Assets/Shaders/Editor/image_view</c>.
/// Reads the frame's <c>[Shared]</c> watched image straight on the GPU, latches it into a <c>[Kept]</c> image so it
/// holds while paused; an image of a Spine world's <c>pool Surface</c> comes from its readback instead
/// (<see cref="SpineDataRead"/>) as the viewer's <c>spineTexels</c>. Its channel, range and zoom are chosen in the DATA panel
/// (<see cref="IdeDataQuery"/>), whose line says the image's size, range and the texel under the pointer.
/// </summary>
internal sealed class DataImageView : IDisposable
{
    private const string Shader = "Assets/Shaders/Editor/image_view";

    private readonly CanvasPipelines _pipelines;
    private readonly Handle _item;
    private readonly UiNode _slot;

    private CanvasMaterial? _material;
    private Rect2 _area;
    private bool _shown;

    /// <param name="slot">The panel's slot for the image (<c>IdeSlotData</c>): the image is drawn over it, and it says where the pointer is.</param>
    public DataImageView(CanvasRenderer renderer, Handle canvasParent, int zIndex, UiNode slot)
    {
        _pipelines = renderer.Pipelines;
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, canvasParent);
        CanvasServer.Current.SetZIndex(_item, zIndex);
        CanvasServer.Current.SetVisible(_item, false);
        _slot = slot.With(new PointerAt()).Input();
    }

    public void Show(bool visible)
    {
        if (_shown == visible)
            return;
        _shown = visible;
        CanvasServer.Current.SetVisible(_item, visible);
    }

    /// <summary>Shows the canvas stack's watched image <paramref name="name"/>; returns the line saying what it is.</summary>
    public string Update(string name, IdeDataQuery query) => Draw(name, null, default, query);

    /// <summary>Shows the running Spine world's Surface pool <paramref name="name"/>: the image <paramref name="data"/> read back; returns the line saying what it is.</summary>
    public string UpdateSpine(string name, SpineDataRead data, IdeDataQuery query)
    {
        int count = data.Pool?.Count ?? 1;
        string called = count > 1 ? $"{data.Index + 1}/{count}  " : ""; // The tab says the pool's name.
        if (data.Name != name || data.Image is not { } image)
            return Draw(called, "waiting for the world…", new Vector4(0, 0, 1, 0), query);
        string read = image.Width == image.FullWidth ? "" : $" at {image.Width}×{image.Height}";
        string when = data.Frame is { } frame ? $"frame {frame:N0} (held)" : "live";
        if (!ReferenceEquals(image, _image))
        {
            _image = image;
            _serial = _serial % (1 << 23) + 1;
            EnsureMaterial();
            _material!.Lists.Size("spineTexels", image.Texels.Length / 4);
            _material.Lists.Set<byte>("spineTexels", image.Texels);
        }
        return Draw(called, $"{data.Pool?.Format} · {image.FullWidth}×{image.FullHeight}{read} · {when}",
            new Vector4(image.Width, image.Height, 1 + (int)image.Format, _serial), query);
    }

    private SurfaceImage? _image;
    private int _serial;

    /// <param name="spine">What the info says of an image read back from a Spine world; null for a canvas stack's, whose size the viewer reports.</param>
    /// <param name="from">The read back image's size, its format + 1 and its number; zero for a canvas stack's.</param>
    private string Draw(string name, string? spine, Vector4 from, IdeDataQuery query)
    {
        Rect2 box = UiLayout.Box(_slot.Entity);
        if (!_shown || box.Size.X < 8 || box.Size.Y < 8)
            return $"{name}{spine}";

        EnsureMaterial();
        Place(box);

        PointerAt at = _slot.Entity.TryGetComponent(out PointerAt found) ? found : default;
        Vector2 mouse = at.In(box);
        bool inside = box.HasPoint(mouse);
        Vector2 cursor = inside && box.Size.X > 0 && box.Size.Y > 0
            ? new Vector2((mouse.X - box.Position.X) / box.Size.X, (mouse.Y - box.Position.Y) / box.Size.Y)
            : new Vector2(-1, -1);

        _material!.Set("spineImage", from);
        _material.Set("mode", query.Channel);
        _material.Set("autoRange", query.AutoRange ? 1f : 0f);
        _material.Set("zoom", query.Zoom);
        _material.Set("cursor", new Vector4(cursor.X, cursor.Y, 0, 0));

        string sizeWords = spine ?? "waiting…";
        if (spine is not null && from.X > 0 && _material.Reports.TryRead("stats", out Vector4 range))
            sizeWords += $"  [{range.X:0.###}..{range.Y:0.###}]";
        else if (spine is null && _material.Reports.TryRead("stats", out Vector4 stats) && stats.Z > 0 && stats.W > 0)
            sizeWords = $"{(int)stats.Z}×{(int)stats.W}  [{stats.X:0.###}..{stats.Y:0.###}]";
        string probeWords = "";
        if (inside && _material.Reports.TryRead("probe", out Vector4 t))
            probeWords = $"   texel ({t.X.ToString("0.###", CultureInfo.InvariantCulture)}, {t.Y.ToString("0.###", CultureInfo.InvariantCulture)}, {t.Z.ToString("0.###", CultureInfo.InvariantCulture)}, {t.W.ToString("0.###", CultureInfo.InvariantCulture)})";
        return $"{name}{sizeWords}{probeWords}";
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
