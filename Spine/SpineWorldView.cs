using System.Collections.Generic;
using Xanadu.GpuBridge;

namespace Xanadu.Spine;

/// <summary>
/// What a reader on the GPU needs to walk a Spine world's archetype table without any of it coming back to the CPU:
/// device addresses and the plan's layout. Never the world's contents.
/// </summary>
/// <param name="Meta">The world meta block (<c>SpineWorldMeta</c>: error words, then the counters).</param>
/// <param name="Archetypes">The archetype records, <paramref name="ArchWords"/> words each.</param>
/// <param name="Pool">The heap pool; an archetype's block starts with its entity ids.</param>
/// <param name="ArchWords">Words one archetype record takes.</param>
/// <param name="KeyWords">Words of an archetype's key: a bit a kind, then the number of the prefab its entities were made from.</param>
/// <param name="Entities">Ids the world holds.</param>
/// <param name="Components">Kinds below this are components; from it on, tags.</param>
/// <param name="Kinds">Kind names by kind number.</param>
/// <param name="CpuEnd">Ids below this are mirrored from the CPU this frame.</param>
public sealed record SpineWorldView(
    ulong Meta,
    ulong Archetypes,
    ulong Pool,
    int ArchWords,
    int KeyWords,
    int Entities,
    int Components,
    IReadOnlyList<string> Kinds,
    uint CpuEnd)
{
    /// <summary>Hands this view to a reader plan (<c>ui.world_view</c>'s scalars), so it walks this world.</summary>
    public void Send(IGpuBridge bridge)
    {
        bridge.SetScalar("viewMeta", Meta);
        bridge.SetScalar("viewArchs", Archetypes);
        bridge.SetScalar("viewPool", Pool);
        bridge.SetScalar("viewArchWords", (uint)ArchWords);
        bridge.SetScalar("viewKeyWords", (uint)KeyWords);
        bridge.SetScalar("viewEntities", (uint)Entities);
        bridge.SetScalar("viewComponents", (uint)Components);
        bridge.SetScalar("viewKinds", (uint)Kinds.Count);
        bridge.SetScalar("viewCpuEnd", CpuEnd);
    }
}
