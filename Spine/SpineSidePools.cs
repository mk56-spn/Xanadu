using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// The pools a plan keeps beside its archetype storage, each only as big as the plan asks: event streams (spine.md
/// §9.4d, §9.4g), relation rows (§9.4f) and component indexes (§9.4h). An index-free plan makes no index pools.
/// </summary>
internal sealed class SpineSidePools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads, SpineRetire retire) : IDisposable
{
    public SpineEventPools Events { get; } = new(device, plan, uploads, retire);
    public SpineRelationPools Relations { get; } = new(device, plan, uploads, retire);
    private readonly SpineIndexPools? _indexes = plan.Indexes.Count > 0 ? new SpineIndexPools(device, plan, uploads, retire) : null;

    /// <summary>Takes in what a finished frame reported nearly or past full. A frame from before the pool last grew has nothing new to say.</summary>
    public void Reported(ReadOnlySpan<uint> errors, long run)
    {
        if (errors[(int)SpineWorldCap.Events] is > 0u and var events && run >= Events.GrownAtRun)
            Events.Schedule(events);
        if (errors[(int)SpineWorldCap.Index] is > 0u and var index && _indexes is not null && run >= _indexes.GrownAtRun)
            _indexes.Schedule(index);
    }

    /// <summary>Makes what was reported bigger for the frame about to run, and clears its word (<see cref="SpinePools.Grow"/>).</summary>
    /// <returns>The indexes that start empty in their new buffers.</returns>
    public IReadOnlyList<string> Grow(CommandBuffer cmd, SpineBuffers buffers, SpineWorldMeta meta, int ids, long run)
    {
        Relations.Grow(cmd, buffers);
        if (Events.Grow(cmd, uploads, buffers, run))
            meta.ClearError(SpineWorldCap.Events);
        IReadOnlyList<string> emptied = _indexes?.Grow(run, ids) ?? [];
        if (emptied.Count > 0)
            meta.ClearError(SpineWorldCap.Index);
        return emptied;
    }

    /// <summary>Hands each pool's buffers to the BDA table, by slot.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        Events.Addresses(set);
        Relations.Addresses(set);
        _indexes?.Addresses(set);
    }

    public void Dispose()
    {
        Events.Dispose();
        Relations.Dispose();
        _indexes?.Dispose();
    }
}
