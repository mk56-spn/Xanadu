using System.Globalization;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Toolbar commands of the DATA image viewer.</summary>
internal enum ImageViewCommand { Rgba, R, G, B, A, FalseColour, AutoRange, ZoomFit, Zoom2x, Zoom4x }

/// <summary>
/// GPU image viewer for a watched <c>Image&lt;T&gt;</c>, rendered by <c>Assets/Shaders/Editor/image_view</c>.
/// Reads the frame's <c>[Shared]</c> watched image straight on the GPU, latches it into a <c>[Kept]</c> image so it
/// holds while paused, and provides channel isolation, auto range remap, false colour, zoom and texel readout.
/// </summary>
internal sealed class DataImageView : IDisposable
{
    private const string Shader = "Assets/Shaders/Editor/image_view";

    private readonly CanvasPipelines _pipelines;
    private readonly Handle _item;
    private readonly UiNode _root, _canvasSlot, _info;
    private readonly UiNode[] _modeButtons = new UiNode[6];
    private readonly UiNode _autoButton, _fitButton, _zoom2Button, _zoom4Button;
    private readonly IDisposable _presses;

    private CanvasMaterial? _material;
    private Rect2 _area;
    private bool _shown;
    private int _mode;
    private bool _autoRange;
    private float _zoom;

    public DataImageView(EntityStore entities, CanvasRenderer renderer, Handle canvasParent, int zIndex, UiNode parent)
    {
        _pipelines = renderer.Pipelines;
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, canvasParent);
        CanvasServer.Current.SetZIndex(_item, zIndex);
        CanvasServer.Current.SetVisible(_item, false);

        _root = parent.Column().Grow().Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch).Hidden();
        UiNode bar = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Stretch();
        _modeButtons[0] = Btn(bar, "RGBA", ImageViewCommand.Rgba, "All channels").Chosen(true);
        _modeButtons[1] = Btn(bar, "R", ImageViewCommand.R, "Red channel");
        _modeButtons[2] = Btn(bar, "G", ImageViewCommand.G, "Green channel");
        _modeButtons[3] = Btn(bar, "B", ImageViewCommand.B, "Blue channel");
        _modeButtons[4] = Btn(bar, "A", ImageViewCommand.A, "Alpha channel");
        _modeButtons[5] = Btn(bar, "FALSE", ImageViewCommand.FalseColour, "False colour ramp / uint IDs");
        _autoButton = Btn(bar, "AUTO", ImageViewCommand.AutoRange, "Auto min/max range remap");
        _fitButton = Btn(bar, "FIT", ImageViewCommand.ZoomFit, "Fit image to panel").Chosen(true);
        _zoom2Button = Btn(bar, "2×", ImageViewCommand.Zoom2x, "2× texel zoom");
        _zoom4Button = Btn(bar, "4×", ImageViewCommand.Zoom4x, "4× texel zoom");
        _info = bar.Text("waiting for GPU…", UiType.Small, align: TextAlign.Right).DimText().Grow();

        _canvasSlot = _root.Column().Grow().With(new PointerAt());
        _presses = UiCommandEvents.OnPressed<ImageViewCommand>(entities, (cmd, _, _) => Handle(cmd));
    }

    public void Show(bool visible)
    {
        _shown = visible;
        _root.Hidden(!visible);
        CanvasServer.Current.SetVisible(_item, visible);
    }

    public void Update(string name)
    {
        if (!_shown)
            return;
        Rect2 box = UiLayout.Box(_canvasSlot.Entity);
        if (box.Size.X < 8 || box.Size.Y < 8)
            return;

        EnsureMaterial();
        Place(box);

        PointerAt at = _canvasSlot.Entity.TryGetComponent(out PointerAt found) ? found : default;
        Vector2 mouse = at.In(box);
        bool inside = box.HasPoint(mouse);
        Vector2 cursor = inside && box.Size.X > 0 && box.Size.Y > 0
            ? new Vector2((mouse.X - box.Position.X) / box.Size.X, (mouse.Y - box.Position.Y) / box.Size.Y)
            : new Vector2(-1, -1);

        _material!.Set("mode", _mode);
        _material.Set("autoRange", _autoRange ? 1f : 0f);
        _material.Set("zoom", _zoom);
        _material.Set("cursor", new Vector4(cursor.X, cursor.Y, 0, 0));

        string sizeWords = "waiting…";
        if (_material.Reports.TryGetValue("stats", out byte[]? sb) && sb.Length >= 16)
        {
            Vector4 stats = MemoryMarshal.Read<Vector4>(sb);
            if (stats.Z > 0 && stats.W > 0)
                sizeWords = $"{(int)stats.Z}×{(int)stats.W}  [{stats.X:0.###}..{stats.Y:0.###}]";
        }
        string probeWords = "";
        if (inside && _material.Reports.TryGetValue("probe", out byte[]? pb) && pb.Length >= 16)
        {
            Vector4 t = MemoryMarshal.Read<Vector4>(pb);
            probeWords = $"   texel ({t.X.ToString("0.###", CultureInfo.InvariantCulture)}, {t.Y.ToString("0.###", CultureInfo.InvariantCulture)}, {t.Z.ToString("0.###", CultureInfo.InvariantCulture)}, {t.W.ToString("0.###", CultureInfo.InvariantCulture)})";
        }
        _info.SetText($"{name}  {sizeWords}{probeWords}");
    }

    private void Handle(ImageViewCommand cmd)
    {
        switch (cmd)
        {
            case ImageViewCommand.Rgba: SetMode(0); break;
            case ImageViewCommand.R: SetMode(1); break;
            case ImageViewCommand.G: SetMode(2); break;
            case ImageViewCommand.B: SetMode(3); break;
            case ImageViewCommand.A: SetMode(4); break;
            case ImageViewCommand.FalseColour: SetMode(5); break;
            case ImageViewCommand.AutoRange: _autoRange = !_autoRange; _autoButton.Chosen(_autoRange); break;
            case ImageViewCommand.ZoomFit: SetZoom(0f); break;
            case ImageViewCommand.Zoom2x: SetZoom(2f); break;
            case ImageViewCommand.Zoom4x: SetZoom(4f); break;
        }
    }

    private void SetMode(int mode)
    {
        _mode = mode;
        for (int k = 0; k < _modeButtons.Length; k++)
            _modeButtons[k].Chosen(k == mode);
    }

    private void SetZoom(float zoom)
    {
        _zoom = zoom;
        _fitButton.Chosen(zoom == 0f);
        _zoom2Button.Chosen(zoom == 2f);
        _zoom4Button.Chosen(zoom == 4f);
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

    private static UiNode Btn(UiNode parent, string label, ImageViewCommand cmd, string tip) =>
        parent.Button(label, UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip(tip).With(UiCommand.Of(cmd));

    public void Dispose()
    {
        _presses.Dispose();
        CanvasServer.Current.Free(_item);
        if (_material is not null)
            _pipelines.Forget(_material);
    }
}
