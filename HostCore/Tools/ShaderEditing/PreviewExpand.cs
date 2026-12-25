using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The preview's expand button, media-player style: it sits in the preview's top-right corner and grows the preview
/// over the whole stage, above the editor; pressed again (or Escape), the preview goes back to its slot. F5
/// (<see cref="DebugKeys.Preview"/>) does the same: the game fills the window and has the keys. The button rides on a
/// frame that follows the preview's box, on a layer of its own over the preview; in its slot the frame lights while the
/// keys are the game's rather than the code's.
/// </summary>
internal sealed class PreviewExpand
{
    private const string Icon = "Assets/Icons/fit.svg";

    private readonly EntityStore _entities;
    private readonly UiNode _blockLayer, _catcher, _layer, _frame, _button;
    private readonly Handle _item;
    private Rect2 _framed;
    private bool _held, _escapeHeld, _playHeld;
    private (bool? Game, bool Expanded)? _edged;

    /// <summary>The host frame a preview expands on by itself (the shader tool's <c>--expand[=frame]</c>); null never.</summary>
    public static int? ExpandAt { get; set; }

    private int _frames;

    /// <summary>Whether the preview fills the stage.</summary>
    public bool Expanded { get; private set; }

    /// <summary>Full-stage input catcher active while <see cref="Expanded"/>, carrying live <see cref="PointerAt"/>.</summary>
    public UiNode Catcher => _catcher;

    /// <param name="item">The preview's canvas item: lifted over the editor while expanded.</param>
    public PreviewExpand(EntityStore entities, Handle item)
    {
        _entities = entities;
        _item = item;
        // A full-stage catcher at the expanded preview's layer stops clicks, hovers and scrolls from reaching the editor behind it.
        _blockLayer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewFull, null, UiStage.Full);
        _catcher = _blockLayer.Rect(new Color(0, 0, 0, 0)).Cover().With(new PointerAt()).Input().Hidden();
        _layer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewControls, null, UiStage.Full).Theme(UiThemes.Tools);
        _frame = _layer.Column().IgnoreLayout();
        _button = _frame.IconButton("[ ]", Icon, UiMetrics.Control.Sm).Backing().Border(UiRole.EdgeSubtle, 1)
            .Anchor(UiEdge.TopRight, UiMetrics.Space.Sm)
            .Tooltip("Fill the window with the game, which has the keys (F5); press again, F5 or Escape for the editor");
    }

    /// <summary>
    /// Each frame: a press of the button (or Escape while expanded) flips it, and the button follows the preview to
    /// <paramref name="slot"/> or the whole stage. Returns where the preview draws when expanded, null in its slot.
    /// </summary>
    public Rect2? Follow(Rect2 slot)
    {
        bool pressed = _button.Entity.Tags.Has<Pressed>();
        bool escape = HostPlatform.Keyboard.IsPressed(Key.Escape);
        bool play = HostPlatform.Keyboard.IsPressed(DebugKeys.Preview);
        if (ExpandAt == _frames++)
            Flip();
        if ((pressed && !_held) || (play && !_playHeld) || (escape && !_escapeHeld && Expanded))
            Flip();
        (_held, _escapeHeld, _playHeld) = (pressed, escape, play);

        Rect2 shown = Expanded ? UiStage.Full.Bounds : slot;
        if (shown != _framed && shown.Size.X > 0)
        {
            _framed = shown;
            _frame.Box(shown);
        }

        return Expanded ? UiStage.Full.Bounds : null;
    }

    /// <summary>
    /// Lights the frame round the preview in its slot while <paramref name="game"/> has the keys; a quiet edge while the
    /// code has them; none (null) while the UI section's canvas is over it. Expanded, the keys are always the game's and it has no edge.
    /// </summary>
    public void ShowKeys(bool? game)
    {
        if (_edged == (game, Expanded))
            return;
        _edged = (game, Expanded);
        _frame.Border(UiPaint.Role(game == true ? UiPaint.Slot.Focus : UiPaint.Slot.EdgeSubtle),
            Expanded || game is null ? 0 : game.Value ? UiMetrics.Border.Medium : UiMetrics.Border.Thin);
    }

    /// <summary>Hides the button with the preview (a stack that draws nothing), collapsing it first if it was expanded.</summary>
    public void Hide(bool hidden)
    {
        if (hidden && Expanded)
            Flip();
        _layer.Hidden(hidden);
    }

    public void Delete()
    {
        UiLayout.DeleteSubtree(_blockLayer.Entity);
        UiLayout.DeleteSubtree(_layer.Entity);
    }

    private void Flip()
    {
        Expanded = !Expanded;
        UiLayout.SetHidden(_catcher, !Expanded);
        if (Expanded)
            ReleaseTextFocus();
        // Bright while on, muted at rest.
        if (Expanded)
            _button.Chosen(true);
        else
            _button.Backing().Border(UiRole.EdgeSubtle, 1);
        _button.Entity.AddTag<Dirty>();
        CanvasServer.Current.SetZIndex(_item, Expanded ? UiLayers.ShaderPreviewFull : 0);
    }

    /// <summary>Takes keyboard focus off any code editor or text field behind the expanded shader.</summary>
    private void ReleaseTextFocus()
    {
        foreach (Entity entity in _entities.Query().AnyTags(Tags.Get<TextEditorFocused, TextFieldFocused>()).ToEntityList())
        {
            entity.RemoveTag<TextEditorFocused>();
            entity.RemoveTag<TextFieldFocused>();
        }
    }
}
