using System;
using System.Collections.Generic;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Spine;

/// <summary>One cap of a Spine world: a short name, what it is, how much of it is used, and how much there is.</summary>
public readonly record struct SpineGauge(string Name, string Meaning, long Used, long Cap)
{
    /// <summary>How full, 0 to 1 (more when past it).</summary>
    public float Share => Cap <= 0 ? 0f : (float)Used / Cap;
}

/// <summary>
/// How full a Spine world's caps are, read back a few frames late with its error words (Docs/xslang/spine.md §10.6
/// makes a full cap loud; this shows it coming). Ids and the pool are high-water marks (a freed id or block is
/// reused before the mark moves); commands and added values are the most one playback has taken since the plan loaded,
/// draws and meshlets the most one draw stream and one look's meshlet system took (the draw sort keeps them). Surfaces
/// are the ids the plan's <c>pool Surface</c>s claim, fixed by the plan.
/// </summary>
public sealed record SpineWorldGauges(long Live, IReadOnlyList<SpineGauge> Caps)
{
    // Words of the world meta's header (SpineAbi's SpineWorldMeta), after the error words.
    internal const int SequenceId = SpineWorldLayout.ErrorWords, ArchCount = SequenceId + 2, PoolCursor = SequenceId + 10,
        LiveCount = SequenceId + 12, CommandPeak = SequenceId + 14, ValuePeak = SequenceId + 15;

    internal static SpineWorldGauges Read(SpinePlan plan, ReadOnlySpan<uint> header, SpineDrawStreams draws, SpinePools pools)
    {
        long ids = pools.Tables.Room(SpineWorldCap.Ids), archetypes = pools.Tables.Room(SpineWorldCap.Archetypes);
        return new(header[LiveCount],
        [
            new("ids", "entity ids handed out (a freed one is used again first)", Math.Min(header[SequenceId], ids), ids),
            new("archetypes", "archetypes made", Math.Min(header[ArchCount], archetypes), archetypes),
            new("pool", "heap pool bytes taken (a freed block is used again first)", header[PoolCursor], pools.PoolBytes),
            new("commands", "the most structural commands one playback took", header[CommandPeak], pools.Tables.Room(SpineWorldCap.Commands)),
            new("values", "the most added-value bytes one playback took", header[ValuePeak], pools.Tables.Room(SpineWorldCap.Values)),
            new("draws", "the most draws one stream of a target took (its opaque or its ordered quads)", header[SpineWorldLayout.DrawPeakWord], draws.Draws),
            new("meshlets", "the most meshlets one look drew over one meshlet system", header[SpineWorldLayout.MeshletPeakWord], draws.Meshlets),
            new("surfaces", "surface ids the pool Surfaces claim (id 0 is the final frame)", SurfaceIds(plan), SpinePlan.MaxSurfaces - 1),
        ]);
    }

    /// <summary>The surface ids the plan's surface pools claim, each slot one (a History pool's two halves share it).</summary>
    private static long SurfaceIds(SpinePlan plan)
    {
        long ids = 0;
        foreach (SpineSurfacePool pool in plan.SurfacePools)
            ids += Math.Max(1, pool.Count);
        return ids;
    }
}
