using System;
using Xanadu.Slang.Spine;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// A Spine world ran out of entity ids. Ids <c>[0, CpuEntities)</c> mirror the CPU's entities, the GPU spawns from
/// <c>CpuEntities</c> up, and the last id is a void that a spawn past the cap lands on (so the GPU never writes out of
/// bounds), which nothing iterates, draws or queries. Spawned ids are not reused yet, so every spawn counts.
/// </summary>
public sealed class SpineWorldFullException(string message) : InvalidOperationException(message)
{
    /// <summary>The GPU's spawn cursor (read back a few frames late) went past the last usable id.</summary>
    internal static SpineWorldFullException Gpu(SpinePlan plan, uint cursor)
    {
        long usable = plan.WorldEntities - 1L - plan.CpuEntities;
        long lost = cursor - (plan.WorldEntities - 1L);
        return new(
            $"SPINE WORLD FULL: GPU spawns reached {cursor - plan.CpuEntities} of the {usable} the world holds "
            + $"(ids {plan.CpuEntities}..{plan.WorldEntities - 2}; cap {plan.WorldEntities}, ids are never reused). "
            + $"{lost} spawn(s) went to the void id and their entities are lost.");
    }

    /// <summary>The CPU mirrors more entities than the plan sets aside for it.</summary>
    internal static SpineWorldFullException Cpu(SpinePlan plan, int mirrored) =>
        new($"SPINE WORLD FULL: the CPU mirrors {mirrored} entities, but the world sets aside {plan.CpuEntities} "
            + $"(ids 0..{plan.CpuEntities - 1}; cap {plan.WorldEntities}).");
}
