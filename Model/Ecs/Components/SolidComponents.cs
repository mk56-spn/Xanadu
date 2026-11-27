using Friflo.Engine.ECS;

namespace Xanadu.Model.Ecs.Components;

/// <summary>
/// A block: one grid cell of solid. The body stops against it as it does the
/// field's walls, a dash ends on it, and the ranger's far bolt can't pass it
/// (<see cref="Playfields.Blocks"/>).
/// </summary>
public struct Block(Vector2 position, Vector2 size) : IComponent
{
    /// <summary>The cell's top-left corner, playfield units: a grid crossing.</summary>
    public Vector2 Position = position;

    /// <summary>The cell's size, playfield units: the grid's cell where it was placed.</summary>
    public Vector2 Size = size;
}

/// <summary>
/// A spike: a triangle filling one grid cell, its bottom corners on the cell's
/// bottom corners and its point at the middle of the cell's top. Touching it
/// kills the body (<see cref="Playfields.Spikes"/>).
/// </summary>
public struct Spike(Vector2 position, Vector2 size) : IComponent
{
    /// <summary>The cell's top-left corner, playfield units: a grid crossing.</summary>
    public Vector2 Position = position;

    /// <summary>The cell's size, playfield units.</summary>
    public Vector2 Size = size;
}
