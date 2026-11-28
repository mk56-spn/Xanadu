using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// Where the pointer is in a node's laid-out box, as the GPU worked it out (Assets/Shaders/Engine/canvas/hits.slang,
/// <c>pointAt</c>), with every turn, scale, tween and clipping ancestor on the way down. Read back with the node's
/// <see cref="Laid"/>, about the pointer at <see cref="Tested"/>; the place it gives is a straight line in the pointer,
/// so <see cref="At(Vector2)"/> carries it to where the pointer is now, without waiting for the GPU.
/// </summary>
public struct PointerIn : IComponent
{
    /// <summary>The tested pointer as a fraction of the box: (0, 0) its top left, (1, 1) its bottom right.</summary>
    public Vector2 Fraction;

    /// <summary>How <see cref="Fraction"/> moves for each unit the pointer moves along x, and along y.</summary>
    public Vector2 PerX, PerY;

    /// <summary>The pointer the GPU tested, in the UI's space.</summary>
    public Vector2 Tested;

    /// <summary>
    /// Whether it shows at all: drawn and not cut away above it (false too until the GPU first answers). What its clipping
    /// ancestors leave of the UI's space is <see cref="Left"/>, when <see cref="Cut"/>.
    /// </summary>
    public bool Shows, Cut;
    public Rect2 Left;

    /// <summary>Whether <paramref name="pointer"/> is over <paramref name="entity"/>'s box, as the GPU sees it; false for one never drawn.</summary>
    public static bool IsOver(Entity entity, Vector2 pointer) =>
        !entity.IsNull && entity.TryGetComponent(out PointerIn pointing) && pointing.Over(pointer);

    /// <summary><paramref name="pointer"/>, in the UI's space, as a fraction of the box.</summary>
    public readonly Vector2 At(Vector2 pointer) =>
        Fraction + PerX * (pointer.X - Tested.X) + PerY * (pointer.Y - Tested.Y);

    /// <summary>Whether <paramref name="pointer"/> is inside the box and shows there: drawn, and not cut away above it.</summary>
    public readonly bool Over(Vector2 pointer)
    {
        if (!Shows || (Cut && !Left.HasPoint(pointer)))
            return false;
        Vector2 at = At(pointer);
        return at.X >= 0 && at.Y >= 0 && at.X < 1 && at.Y < 1;
    }
}
