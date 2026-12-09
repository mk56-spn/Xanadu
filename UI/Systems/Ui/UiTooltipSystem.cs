using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Shows the <see cref="UiTooltip"/> of the topmost hovered control after a
/// short delay, with a picture over the text for a <see cref="TooltipPicture"/>. The panel follows the pointer, flips above it near the bottom,
/// and stays inside the screen. Disabled controls never get a hover tag.
/// </summary>
public sealed class UiTooltipSystem : QuerySystem<UiTooltip>
{
    private const float Height = 26f;
    private const float OffsetX = 14f;
    private const float OffsetY = 20f;
    private const float HoverDelay = 0.35f;

    private readonly EntityStore _entities;
    private readonly IPointerInputSource _pointer;
    private readonly Vector2 _screen;
    private readonly Entity _tooltip;

    private int _hoveredId;
    private float _hoverSeconds;

    public UiTooltipSystem(
        EntityStore entities,
        IPointerInputSource pointer,
        IVisualItemFactory visuals,
        Vector2 screen)
    {
        _entities = entities;
        _pointer = pointer;
        _screen = screen;

        _tooltip = UiTooltipPanel.Create(UiBuilder.Begin(entities, visuals).Layer(UiLayers.Tooltip), Height);
    }

    /// <summary>The tooltip panel entity, exposed for tests; its text is on <see cref="UiTooltipPanel.Label"/>.</summary>
    public Entity Tooltip => _tooltip;

    protected override void OnUpdate()
    {
        if (_tooltip.IsNull)
            return;

        PointerInput input = _pointer.Read();
        Entity hovered = UiTooltipPanel.Hovered(_entities);

        if (hovered.IsNull ||
            hovered.Tags.Has<UiDisabled>() ||
            input.Pressed ||
            input.SecondaryPressed ||
            input.Middle ||
            string.IsNullOrEmpty(hovered.GetComponent<UiTooltip>().Text))
        {
            Hide();
            _hoveredId = 0;
            _hoverSeconds = 0f;
            return;
        }

        if (hovered.Id != _hoveredId)
        {
            _hoveredId = hovered.Id;
            _hoverSeconds = 0f;
            Hide();
        }

        _hoverSeconds += Tick.deltaTime;
        if (_hoverSeconds < HoverDelay)
        {
            Hide();
            return;
        }

        Entity look = hovered.Tags.Has<TooltipPicture>() && hovered.TryGetComponent(out Subject subject) ? subject.Target : default;
        Show(hovered.GetComponent<UiTooltip>().Text, look, input.Position);
    }

    private void Show(string text, Entity look, Vector2 pointer)
    {
        Vector2 size = UiTooltipPanel.Size(text, Height, look);
        Vector2 topLeft = pointer + new Vector2(OffsetX, OffsetY);

        if (_screen != Vector2.Zero)
        {
            if (topLeft.X + size.X > _screen.X - 6f)
                topLeft.X = pointer.X - size.X - OffsetX;
            if (topLeft.Y + size.Y > _screen.Y - 6f)
                topLeft.Y = pointer.Y - size.Y - 10f;

            topLeft.X = Math.Clamp(topLeft.X, 6f, Math.Max(6f, _screen.X - size.X - 6f));
            topLeft.Y = Math.Clamp(topLeft.Y, 6f, Math.Max(6f, _screen.Y - size.Y - 6f));
        }

        UiTooltipPanel.SetContent(_tooltip, text, size, look);
        UiLayout.SetHidden(_tooltip, false);
        UiLayout.Move(_tooltip, topLeft + size / 2f);
    }

    private void Hide()
    {
        if (_tooltip.IsNull)
            return;

        UiTooltipPanel.Clear(_tooltip);
        UiLayout.SetHidden(_tooltip, true);
    }
}
