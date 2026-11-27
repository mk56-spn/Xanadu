using Friflo.Engine.ECS;

namespace Xanadu.Model.Ecs.Components;

/// <summary>
/// A teleporter: two red rifts. The body flying into the entry rift comes out
/// of the exit rift with the same speed and heading; the exit only lets out
/// (<see cref="Playfields.Teleporters"/> has the shape).
/// </summary>
public struct Teleporter(Vector2 entry, Vector2 exit) : IComponent
{
    /// <summary>The entry rift's centre, playfield units.</summary>
    public Vector2 Entry = entry;

    /// <summary>The exit rift's centre, playfield units: where the body comes out.</summary>
    public Vector2 Exit = exit;

    /// <summary>When it comes into the level, ms (<see cref="Playfields.SongSpans"/>); the default is always there.</summary>
    public long FromMs = long.MinValue;

    /// <summary>When it leaves the level, ms.</summary>
    public long ToMs = long.MaxValue;

    /// <summary>Whether it is in the level at song time <paramref name="ms"/>.</summary>
    public readonly bool LiveAt(double ms) => Playfields.SongSpans.Holds(FromMs, ToMs, ms);
}
