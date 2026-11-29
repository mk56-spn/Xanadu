using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>The child of a choice strip that is chosen (<see cref="UiNode.Pick"/>): one per strip.</summary>
public struct Picked : ITag;

/// <summary>A layout-ignored child that takes the place and size of its <see cref="Picked"/> sibling, gliding there (<see cref="UiAnimate"/>).</summary>
public struct FollowsPicked : ITag;
