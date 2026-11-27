using Xanadu.Model.Ecs.Components;

namespace Xanadu.Model.Playfields;

/// <summary>
/// A teleporter's shape: each end is a rift (<see cref="Rifts"/>), and the
/// body is taken when its centre comes into the entry's box from outside it.
/// </summary>
public static class Teleporters
{
    /// <summary>The box round the entry that takes the body, playfield units: the rift's seam and a little either side.</summary>
    public static Vector2 Size => new(Rifts.BodyHalf * 3f, Rifts.HalfHeight * 2f);

    /// <summary>Where a new teleporter's exit goes from its entry, playfield units: straight up.</summary>
    public static readonly Vector2 NewExitOffset = new(0f, -600f);

    /// <summary>Whether <paramref name="body"/> is in the box round <paramref name="centre"/>.</summary>
    public static bool Holds(Vector2 centre, Vector2 body) =>
        MathF.Abs(body.X - centre.X) <= Size.X / 2f && MathF.Abs(body.Y - centre.Y) <= Size.Y / 2f;

    /// <summary>Whether moving from <paramref name="from"/> to <paramref name="to"/> at <paramref name="clock"/> comes into the entry.</summary>
    public static bool Takes(in Teleporter teleporter, Vector2 from, Vector2 to, double clock) =>
        teleporter.LiveAt(clock) && Holds(teleporter.Entry, to) && !Holds(teleporter.Entry, from);
}
