using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// Where the pointer is over a node now, for code that follows it rather than presses (a hover box over text, a
/// preview the pointer steers): its place as a fraction of the node's laid box ((0, 0) top left, (1, 1) bottom
/// right), whether it is over the node and shows there, and whether the button is down. Kept each frame by the UI
/// from the node's <see cref="PointerIn"/> and the live pointer, so it needs no pointer of its own.
/// </summary>
public struct PointerAt : IComponent
{
    public Vector2 Fraction;
    public bool Over;
    public bool Held;

    /// <summary>The pointer in <paramref name="box"/>'s space (the node's laid box).</summary>
    public readonly Vector2 In(Rect2 box) => box.Position + Fraction * box.Size;
}
