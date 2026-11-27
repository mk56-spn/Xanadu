using Friflo.Engine.ECS;

namespace Xanadu.Model.Ecs.Components;

/// <summary>
/// A saw: a spinning blade that kills the body on touch, to shape where a run
/// can go (<see cref="Playfields.Saws"/> has its size and shape).
/// </summary>
public struct Saw(Vector2 position) : IComponent
{
    /// <summary>The blade's centre, playfield units.</summary>
    public Vector2 Position = position;
}
