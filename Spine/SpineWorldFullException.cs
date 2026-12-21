using System;
using System.Linq;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// A Spine world ran past one of its caps (Docs/xslang/spine.md §10.6), or played back a command aimed at an entity
/// not alive in the playback (Friflo throws "entity not found" there). The GPU raises the cap's error word to what
/// it asked for and drops the work; the runner reads the words back a few frames late and throws this, naming the cap.
/// </summary>
public sealed class SpineWorldFullException(string message) : InvalidOperationException(message)
{
    /// <summary>
    /// The first raised error word in <paramref name="errors"/> as an exception; null when none is raised (or only the
    /// pool word is, with <paramref name="skipPool"/>: the runner grows the world for it). <paramref name="poolCap"/> is
    /// the pool's current capacity when it grew past the plan's declaration, 0 for the plan's.
    /// </summary>
    internal static SpineWorldFullException? From(SpinePlan plan, ReadOnlySpan<uint> errors, long poolCap = 0,
        bool skipPool = false, bool skipEvents = false, bool skipBuffers = false)
    {
        foreach (SpineWorldCap cap in Enum.GetValues<SpineWorldCap>())
            if ((int)cap < errors.Length && errors[(int)cap] != 0
                && !(skipPool && cap == SpineWorldCap.Pool)
                && !(skipEvents && cap == SpineWorldCap.Events)
                && !(skipBuffers && cap == SpineWorldCap.Buffers))
                return new(cap switch
                {
                    SpineWorldCap.DeadTarget => Dead(plan, errors[(int)cap]),
                    SpineWorldCap.Events => Event(plan, errors[(int)cap]),
                    SpineWorldCap.Buffers => Buffer(plan, errors[(int)cap]),
                    SpineWorldCap.Relations => Relation(plan, errors[(int)cap]),
                    SpineWorldCap.Index => Index(plan, errors[(int)cap]),
                    SpineWorldCap.Tree => Tree(errors[(int)cap]),
                    _ => Describe(plan.World, cap, errors[(int)cap], poolCap),
                });
        return null;
    }

    /// <summary>The buffers word: the pool Buffer's ordinal (high 16 bits) and rows requested (low 16 bits).</summary>
    private static string Buffer(SpinePlan plan, uint word)
    {
        uint ordinal = word >> 16, requested = word & 0xFFFFu;
        SpineBufferSlot? slot = ordinal < plan.Buffers.Count ? plan.Buffers[(int)ordinal] : null;
        string name = slot?.Name ?? $"#{ordinal}";
        return $"SPINE WORLD FULL: pool Buffer {name} was asked for {requested}{(requested == 0xFFFFu ? "+" : "")} rows, "
            + $"the buffer holds {slot?.Rows ?? 0}; the work past it was dropped.";
    }

    /// <summary>The index word: the index's declaration (in its high 16 bits) and the entries asked for (low 16 bits).</summary>
    private static string Index(SpinePlan plan, uint word)
    {
        uint ordinal = word >> 16, requested = word & 0xFFFFu;
        SpineIndexSlot? slot = ordinal < plan.Indexes.Count ? plan.Indexes[(int)ordinal] : null;
        string name = slot?.Name ?? $"#{ordinal}";
        return $"SPINE WORLD FULL: index {name} was asked for {requested}{(requested == 0xFFFFu ? "+" : "")} entries, "
            + $"the index holds {slot?.Capacity ?? 0}; the work past it was dropped.";
    }

    /// <summary>The events word: the event's declaration (in its high 16 bits) and the rows that frame (low 16 bits).</summary>
    private static string Event(SpinePlan plan, uint word)
    {
        uint ordinal = word >> 16, requested = word & 0xFFFFu;
        SpineEventSlot? slot = ordinal < plan.Events.Count ? plan.Events[(int)ordinal] : null;
        string name = slot?.Name ?? $"#{ordinal}";
        return $"SPINE WORLD FULL: event {name} was emitted {requested}{(requested == 0xFFFFu ? "+" : "")} times in one frame, "
            + $"the stream holds {slot?.Capacity ?? 0}; the work past it was dropped.";
    }

    /// <summary>The relations word: the type's ordinal (top 8 bits), whether a playback's commands overflowed, and how many.</summary>
    private static string Relation(SpinePlan plan, uint word)
    {
        uint ordinal = word >> SpineRelations.ErrorOrdinalShift, requested = word & SpineRelations.ErrorRequestMask;
        SpineRelationSlot? slot = ordinal < plan.Relations.Count ? plan.Relations[(int)ordinal] : null;
        string name = slot?.Name ?? $"#{ordinal}";
        return (word & SpineRelations.ErrorCommands) != 0
            ? $"SPINE WORLD FULL: one step recorded {requested} adds and removes of relation {name}; a playback takes {slot?.Capacity ?? 0}, the rest were dropped."
            : $"SPINE WORLD FULL: relation {name} needed {requested} rows, it holds {slot?.Capacity ?? 0}; the rows past it were dropped.";
    }

    /// <summary>The tree word (<see cref="SpineWorldLayout.TreeTooDeep"/>): the child a playback gave a parent, and why.</summary>
    private static string Tree(uint word)
    {
        uint id = (word & (SpineWorldLayout.DeadDeleted - 1u)) - 1u;
        return (word & SpineWorldLayout.TreeTooDeep) != 0
            ? $"SPINE WORLD FULL: entity tree depth: entity {id} was given a parent {SpineWorldLayout.TreeDepth} or more levels deep, the tree holds {SpineWorldLayout.TreeDepth}."
            : $"SPINE WORLD: entity {id} was made a child of itself or of one of its own descendants (a cycle in the entity tree).";
    }

    /// <summary>The CPU mirrors more entities than the plan sets aside for it.</summary>
    internal static SpineWorldFullException Cpu(SpinePlan plan, int mirrored) =>
        new($"SPINE WORLD FULL: the CPU mirrors {mirrored} entities, but the world sets aside {plan.CpuEntities} "
            + $"(ids 0..{plan.CpuEntities - 1}; cap {plan.WorldEntities}).");

    /// <summary>A device allocation returned null (out of memory): what failed to allocate, and how many bytes it asked for.</summary>
    internal static SpineWorldFullException Allocation(string what, long bytes) =>
        new($"SPINE WORLD FULL: could not allocate {what} ({bytes} bytes): the device is out of memory.");

    /// <summary>A device allocation returned null: what failed to allocate, and its size said as a description (a texture's box).</summary>
    internal static SpineWorldFullException Allocation(string what, string size) =>
        new($"SPINE WORLD FULL: could not allocate {what} ({size}): the device is out of memory.");

    /// <summary>What the world needs is larger than a device buffer can be (MoonWorks sizes are 32-bit).</summary>
    internal static SpineWorldFullException TooLarge(string what, long bytes) =>
        new($"SPINE WORLD FULL: {what} needs {bytes} bytes, more than a device buffer holds ({uint.MaxValue} bytes).");

    /// <summary>A pass drew more than the device draws at once, so what holds it can't grow to fit.</summary>
    internal static SpineWorldFullException TooMany(string what, long asked, long most) =>
        new($"SPINE WORLD FULL: {asked} {what}; the device draws {most} at once.");

    /// <summary>The dead-target word (<see cref="SpineWorldLayout.DeadIdBits"/>): which entity, why, and which system recorded it.</summary>
    private static string Dead(SpinePlan plan, uint word)
    {
        uint id = (word & (SpineWorldLayout.DeadDeleted - 1u)) - 1u;
        int step = (int)(word >> SpineWorldLayout.DeadStepShift) - 1;
        string system = step >= 0 && plan.Doll1Steps.FirstOrDefault(s => s.Index == step) is { } s ? s.Label : $"step {step}";
        string why = (word & SpineWorldLayout.DeadDeleted) != 0
            ? "and the same step deletes that entity"
            : "but no such entity is alive (never spawned, or deleted in an earlier playback)";
        return $"SPINE WORLD: system {system} aimed a command at entity {id}, {why}.";
    }

    private static string Describe(SpineWorldLayout w, SpineWorldCap cap, uint requested, long poolCap) => cap switch
    {
        SpineWorldCap.Threads => $"SPINE WORLD FULL: a recording step ran {requested} threads; commands order up to {1 << 24}.",
        SpineWorldCap.Statements => $"SPINE WORLD FULL: one thread recorded {requested} or more structural commands in a step; a thread orders up to {1 << 19}.",
        _ => $"SPINE WORLD FULL: {Name(cap)} needed {requested}, the world holds {(cap == SpineWorldCap.Pool && poolCap > 0 ? poolCap : Cap(w, cap))}; the work past it was dropped.",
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
        _ => 0,
    };
}
