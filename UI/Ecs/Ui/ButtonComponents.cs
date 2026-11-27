using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A hoverable, clickable button: its fill is drawn lit (<see cref="UiPaint.Lit"/>), so the canvas stack fades in the
/// hover, flashes the press and greys it out under <see cref="UiDisabled"/> on the GPU, from its
/// <see cref="Hovered"/>, <see cref="Pressed"/> and <see cref="UiDisabled"/> tags. Its colour is its
/// <see cref="FillColor"/>, a plain colour or a theme role.
/// </summary>
public struct ButtonVisual : ITag;
