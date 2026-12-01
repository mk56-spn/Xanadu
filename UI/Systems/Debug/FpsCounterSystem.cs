using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Input;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>F1 frame rate readout in the top right, coloured by how close it is to the target.</summary>
public sealed class FpsCounterSystem(
    IOverlayToggleSource toggle,
    EntityStore store,
    IFpsSource fps,
    IVisualItemFactory? visuals = null) : QuerySystem<Rectangle, Position>
{
    /// <summary>Over the other debug panels, so it stays readable with them open.</summary>
    private const int FontSize = UiType.Section;
    private const float GlowRadius = 6f;
    private const float GlowIntensity = 0.8f;

    /// <summary>Sized for the widest reading, so the box does not change as the number does.</summary>
    private static readonly Vector2 BoxSize =
        UiNode.Measure("9999 FPS", FontSize) + new Vector2(UiMetrics.Space.Md, UiMetrics.Space.Xs) * 2;

    private readonly OverlayLatch _latch = new(toggle);
    private Entity _layer;
    private Entity _label;

    protected override void OnUpdate()
    {
        _latch.Update();
        if (!_latch.Visible)
        {
            Close();
            return;
        }

        if (_layer.IsNull)
            Open();

        double current = fps.GetFps();
        Color color = DebugPalette.Fps(current);
        UiText.Set(_label, $"{current:0} FPS");

        ref TextStyle style = ref _label.GetComponent<TextStyle>();
        ref Glow glow = ref _label.GetComponent<Glow>();
        if (style.Color == color)
            return;

        style.Color = color;
        glow.Color = DebugPalette.Glow(color);
        _label.AddTag<Dirty>();
    }

    private void Open()
    {
        UiNode layer = UiNode.Layer(store, default, UiLayers.FpsCounter, visuals, UiStage.Full)
            .Tag<DebugUi>()
            .Theme(UiThemes.Debug);
        _layer = layer.Entity;

        Vector2 stage = UiStage.Full.Size;
        float margin = UiMetrics.Space.Lg;
        var label = new Label("", FontSize, align: TextAlign.Center, width: BoxSize.X, height: BoxSize.Y)
        {
            Style = n => n.Glow(DebugPalette.Glow(UiRole.Text), GlowRadius, GlowIntensity),
        };
        layer.Add(new Column(
            size: BoxSize,
            main: StackMainAlignment.Center,
            cross: StackCrossAlignment.Center,
            tone: Tone.Solid,
            style: n => n.Border(UiRole.Edge).At(new Vector2(stage.X - margin - BoxSize.X / 2, margin + BoxSize.Y / 2)))
        {
            label,
        });
        _label = label.Node.Entity;
    }

    private void Close()
    {
        if (_layer.IsNull)
            return;

        UiLayout.DeleteSubtree(_layer);
        _layer = default;
    }
}
