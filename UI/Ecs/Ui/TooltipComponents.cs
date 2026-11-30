using Friflo.Engine.ECS;
using Xanadu.Core;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// Hover text for a button. The animator's tooltip system shows it while the
/// entity carries <see cref="Hovered"/>, which the input system adds to the
/// topmost hoverable button.
/// </summary>
public struct UiTooltip(string text) : IComponent
{
    public string Text = text;
}

/// <summary>
/// A picture over the tooltip's text: what <see cref="Look"/> shows, its texture (<see cref="UiImage"/>) or the material
/// it draws (<see cref="UiMaterial"/>), at its own proportions. Nothing is shown for a look that has neither.
/// </summary>
public struct UiTooltipPicture(Entity look) : ILinkComponent
{
    public Entity Look = look;

    public readonly Entity GetIndexedValue() => Look;
}
