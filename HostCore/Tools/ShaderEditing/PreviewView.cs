using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The preview's pan and zoom: a frame over the square, wherever it is shown (its slot, or the whole stage expanded),
/// carrying a <see cref="PanZoom"/> the UI keeps (the wheel zooms about the pointer, a middle or right drag pans). Its
/// <see cref="Camera"/> is what the stack is drawn through (<c>Slang.PreviewCamera</c>), the shape handles too. Moved,
/// a 1:1 button in the square's bottom-left corner puts the view back.
/// </summary>
internal sealed class PreviewView
{
    private readonly UiNode _layer, _frame, _reset;
    private Rect2 _framed;
    private bool _held;
    private bool? _hidden;

    /// <summary>The view a preview starts with (the shader tool's <c>--zoom</c>, for a shot); null at rest.</summary>
    public static PanZoom? Start { get; set; }

    public PreviewView(EntityStore entities)
    {
        _layer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewControls, null, UiStage.Full).Theme(UiThemes.Tools);
        _frame = _layer.Column().IgnoreLayout().With(Start ?? new PanZoom());
        _reset = _frame.Button("1:1", UiType.Label).Secondary().Anchor(UiEdge.BottomLeft, UiMetrics.Space.Sm)
            .Tooltip("Back to the view at rest. The wheel zooms the preview, a middle or right drag pans it")
            .Hidden(true);
    }

    /// <summary>The view as the UI left it this frame.</summary>
    public PanZoom View => _frame.Entity.GetComponent<PanZoom>();

    /// <summary>
    /// Each frame: follows the square to <paramref name="shown"/>, and puts the view back when 1:1 was pressed.
    /// </summary>
    public void Follow(Rect2 shown)
    {
        if (shown != _framed && shown.Size.X > 0)
        {
            _framed = shown;
            _frame.Box(shown);
        }

        bool pressed = _reset.Entity.Tags.Has<Pressed>();
        if (pressed && !_held)
            _frame.Entity.GetComponent<PanZoom>().Reset();
        _held = pressed;
        _reset.Hidden(!View.Moved);
    }

    /// <summary>
    /// The camera for a square at <paramref name="shown"/>, in target pixels (the frame is the stage, 1920 × 1080):
    /// a point drawn at p shows at p * zoom + offset, as (offset x, offset y, zoom, 0).
    /// </summary>
    public Vector4 Camera(Rect2 shown)
    {
        PanZoom view = View;
        Vector2 offset = shown.GetCenter() * (1 - view.Zoom) + view.Pan;
        return new Vector4(offset.X, offset.Y, view.Zoom, 0);
    }

    /// <param name="game">Whether a Spine game is shown, which this camera doesn't move and whose wheel is its own: the view goes back to rest, out of its way.</param>
    public void Hide(bool hidden, bool game)
    {
        if (game && View.Moved)
            _frame.Entity.GetComponent<PanZoom>().Reset();
        hidden |= game;
        if (_hidden == hidden)
            return;
        _hidden = hidden;
        _layer.Hidden(hidden);
    }

    public void Delete() => UiLayout.DeleteSubtree(_layer.Entity);
}
