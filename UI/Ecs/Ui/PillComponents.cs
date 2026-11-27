using Friflo.Engine.ECS;
using Xanadu.Core.Tweens;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>The child of a choice strip that is chosen (<see cref="UiNode.Pick"/>): one per strip.</summary>
public struct Picked : ITag;

/// <summary>A layout-ignored child that takes the place and size of its <see cref="Picked"/> sibling, gliding there (<see cref="Glide"/>).</summary>
public struct FollowsPicked : ITag;

/// <summary>
/// A node easing from one box to another over <see cref="Clip"/>: centres in its parent's space, as
/// <c>Position</c> holds them, and sizes. <see cref="Placed"/> is false until it has had a box, so the first one is
/// taken at once rather than glided to from nothing.
/// </summary>
public struct Glide : IComponent
{
    public Vector2 FromAt, FromSize, ToAt, ToSize;
    public Clip Clip;
    public bool Placed;
}
