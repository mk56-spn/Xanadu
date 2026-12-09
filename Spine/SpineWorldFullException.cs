using System;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// A Spine world ran past one of its caps (Docs/xslang/spine.md §10.6), or played back a command aimed at an entity
/// deleted in the same playback (Friflo throws "entity not found" there). The GPU raises the cap's error word to what
/// it asked for and drops the work; the runner reads the words back a few frames late and throws this, naming the cap.
/// </summary>
public sealed class SpineWorldFullException(string message) : InvalidOperationException(message)
{
    /// <summary>The first raised error word in <paramref name="errors"/> as an exception; null when none is raised.</summary>
    internal static SpineWorldFullException? From(SpinePlan plan, ReadOnlySpan<uint> errors)
    {
        foreach (SpineWorldCap cap in Enum.GetValues<SpineWorldCap>())
            if ((int)cap < errors.Length && errors[(int)cap] != 0)
                return new(Describe(plan.World, cap, errors[(int)cap]));
        return null;
    }

    /// <summary>The CPU mirrors more entities than the plan sets aside for it.</summary>
    internal static SpineWorldFullException Cpu(SpinePlan plan, int mirrored) =>
        new($"SPINE WORLD FULL: the CPU mirrors {mirrored} entities, but the world sets aside {plan.CpuEntities} "
            + $"(ids 0..{plan.CpuEntities - 1}; cap {plan.WorldEntities}).");

    private static string Describe(SpineWorldLayout w, SpineWorldCap cap, uint asked) => cap switch
    {
        SpineWorldCap.DeadTarget => $"SPINE WORLD: a command was aimed at entity {asked - 1}, deleted earlier in the same playback.",
        SpineWorldCap.Threads => $"SPINE WORLD FULL: a recording step ran {asked} threads; commands order up to {1 << 24}.",
        SpineWorldCap.Statements => $"SPINE WORLD FULL: one thread recorded {asked} or more structural commands in a step; a thread orders up to {1 << 19}.",
        _ => $"SPINE WORLD FULL: {Name(cap)} needed {asked}, the world holds {Cap(w, cap)}; the work past it was dropped.",
    };

    private static string Name(SpineWorldCap cap) => cap switch
    {
        SpineWorldCap.Ids => "entity ids",
        SpineWorldCap.Archetypes => "archetypes",
        SpineWorldCap.Pool => "heap pool bytes",
        SpineWorldCap.Commands => "structural commands a playback",
        SpineWorldCap.Changes => "changed entities a playback",
        SpineWorldCap.Values => "added-value bytes a playback",
        SpineWorldCap.QueryArchetypes => "archetypes one query matches",
        SpineWorldCap.FreeBlocks => "freed heap blocks a size class",
        SpineWorldCap.Draws => "draws a stream",
        SpineWorldCap.MeshEntities => "entities a mesh shader draws",
        _ => cap.ToString(),
    };

    private static long Cap(SpineWorldLayout w, SpineWorldCap cap) => cap switch
    {
        SpineWorldCap.Ids => w.Ids,
        SpineWorldCap.Archetypes => w.Archetypes,
        SpineWorldCap.Pool => w.PoolBytes,
        SpineWorldCap.Commands => w.Commands,
        SpineWorldCap.Changes => w.Changes,
        SpineWorldCap.Values => w.ValueBytes,
        SpineWorldCap.QueryArchetypes => SpineWorldLayout.QueryArchetypes,
        SpineWorldCap.FreeBlocks => SpineWorldLayout.FreePerClass,
        SpineWorldCap.Draws => SpinePlan.MaxDraws,
        SpineWorldCap.MeshEntities => SpinePlan.MeshEntitiesPerShader,
        _ => 0,
    };
}
