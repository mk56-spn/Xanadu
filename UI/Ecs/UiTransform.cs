using Friflo.Engine.ECS;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Ecs;

/// <summary>
/// Where UI entities are. Two answers: <b>laid out</b> (<see cref="WorldPosition(Entity)"/>),
/// where layout put them (<see cref="Laid"/>, the GPU's, read back); and <b>shown</b>
/// (<see cref="ShownPosition"/>, <see cref="Local"/>), with every tween on the way down
/// applied. Tweens never leak into layout, so a moving thing never pushes its container around.
/// </summary>
public static class UiTransform
{
    /// <summary>Its laid-out origin in its layer's space, tweens left out.</summary>
    public static Vector2 WorldPosition(Entity entity) => WorldPosition(entity, entity.GetComponent<Laid>().Position);

    /// <summary>
    /// <paramref name="localPosition"/>, a place in the entity's parent, in its layer's space: every ancestor's laid-out
    /// place added on. Also what turns a place in the layer back into a <see cref="Position"/> to ask for.
    /// </summary>
    public static Vector2 WorldPosition(Entity entity, Vector2 localPosition)
    {
        Vector2 world = localPosition;
        for (Entity parent = entity.Parent; !parent.IsNull; parent = parent.Parent)
        {
            if (parent.TryGetComponent(out Laid laid))
                world += laid.Position;
        }

        return world;
    }

    /// <summary>
    /// Where the entity's origin shows: its laid-out place plus the tween offsets of it and every
    /// parent. Turns and scales are left out, as rotation always was for hit tests.
    /// </summary>
    public static Vector2 ShownPosition(Entity entity)
    {
        Vector2 world = entity.GetComponent<Laid>().Position + UiTween.Pose(entity).Offset;
        for (Entity parent = entity.Parent; !parent.IsNull; parent = parent.Parent)
        {
            if (parent.TryGetComponent(out Laid laid))
                world += laid.Position + UiTween.Pose(parent).Offset;
        }

        return world;
    }

    /// <summary>
    /// Canvas transform for an entity's local position and rotation, with its
    /// tweens applied on top: turned and scaled about its box's centre, then slid.
    /// </summary>
    public static Transform2D Local(Entity entity, Vector2 position)
    {
        var placed = new Transform2D(entity.TryGetComponent(out UiRotation rotation) ? rotation.Radians : 0, position);
        // A group pose (UiPose) goes between the slide and the entity's own turn.
        if (entity.TryGetComponent(out UiPose group))
            placed = new Transform2D(0, position) * group.Around() * new Transform2D(rotation.Radians, Vector2.Zero);
        TweenPose pose = UiTween.Pose(entity);
        if (!pose.Moves)
            return placed;

        Vector2 pivot = entity.TryGetComponent(out Laid laid) ? laid.Box.GetCenter() : Vector2.Zero;
        return placed * pose.Around(pivot);
    }
}
