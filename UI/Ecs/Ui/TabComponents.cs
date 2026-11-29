using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A strip of tab buttons and the bodies they switch between; only the
/// selected body is shown, its button picked (the theme's chosen tone). A floating body is centred on
/// <see cref="BodyCenter"/>; one in a container's stack is placed by the stack.
/// </summary>
public struct UiTabs(Entity[] buttons, Entity[] bodies, Vector2 bodyCenter, int selected = 0) : IComponent
{
    public Entity[] Buttons = buttons;
    public Entity[] Bodies = bodies;
    public Vector2 BodyCenter = bodyCenter;
    public int Selected = selected;
    public bool[] Held = new bool[buttons.Length];

    /// <summary>Puts the strip on <paramref name="strip"/>, its bodies coming in as bodies do (<see cref="UiDefaultMotions.Body"/>).</summary>
    public static void Attach(Entity strip, UiTabs tabs)
    {
        strip.AddComponent(tabs);
        foreach (Entity body in tabs.Bodies)
            UiMotions.Default(body, UiDefaultMotions.Body);
    }
}
