namespace Xanadu.Model.Playfields;

/// <summary>
/// Which character the body plays as: what its three action keys do. The play
/// entity carries it as a tag (<see cref="Ecs.Components.Ranger"/>, none for the
/// lancer); a replay keeps it as this value, by song time.
/// </summary>
public enum Fighter : byte
{
    /// <summary>The spear: the action keys poke it three ways, ↖ ↑ ↗, all at <see cref="PlayRules.SpearReach"/>.</summary>
    Lancer,

    /// <summary>The range picker: the action keys strike near, mid and far, any way round the body (<see cref="PlayRules.RangeReach"/>).</summary>
    Ranger,
}
