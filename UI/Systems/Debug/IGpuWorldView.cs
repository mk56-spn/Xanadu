using System.Collections.Generic;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>One archetype read back from the GPU ECS world.</summary>
public readonly record struct GpuArchetypeInfo(
    int Index,
    int Count,
    int Capacity,
    int RowBytes,
    uint BlockOffset,
    string Components,
    string ComponentsDetailed,
    string Tags);

/// <summary>One Doll 1 compute step of the loaded Spine plan.</summary>
public readonly record struct GpuStepInfo(
    string Name,
    int Index,
    int Rounds,
    bool Records,
    bool Indirect,
    int FusedRun);

/// <summary>One fused run of Doll 1 steps.</summary>
public readonly record struct GpuFusedInfo(int Index, int Start, int Count, string Name);

/// <summary>One timed GPU scope under the Spine frame.</summary>
public readonly record struct GpuTimingRow(int Depth, string Name, float LiveMs, float AvgMs, bool Heavy);

/// <summary>Latest async inspection snapshot of the GPU ECS world F3 follows.</summary>
public sealed record GpuWorldSnapshot(
    uint Live,
    uint CpuEntities,
    uint SequenceId,
    uint FreeIds,
    uint ArchetypeCount,
    uint PoolCursor,
    uint CommandPeak,
    uint ValuePeak,
    uint FrameArenaUsed,
    uint OpaqueQuads,
    uint OrderedQuads,
    uint MeshDraws,
    uint DrawnQuads,
    int MaxIds,
    int MaxCpuIds,
    int MaxArchetypes,
    long PoolCap,
    int CommandCap,
    int ValueCap,
    int FrameArenaCap,
    long WorldBufferBytes,
    long PoolBufferBytes,
    int ComponentCount,
    int TagCount,
    int InboxCount,
    int OutboxCount,
    int ListCount,
    int BufferCount,
    int SurfacePoolCount,
    int LookCount,
    int PairCount,
    int MeshPairCount,
    IReadOnlyList<GpuArchetypeInfo> Archetypes,
    IReadOnlyList<GpuStepInfo> Steps,
    IReadOnlyList<GpuFusedInfo> FusedRuns,
    int SelectedArchetype,
    int[] SelectedEntityIds,
    int Epoch);

/// <summary>
/// F3's GPU tab data source: bridges the running GPU ECS world (<c>ISpineWorld</c>) and its GPU pass timings
/// to <see cref="GpuWorldPane"/>. Only runs async readbacks and timing capture while <see cref="Showing"/> is true.
/// </summary>
public interface IGpuWorldView
{
    /// <summary>Whether F3's GPU tab is currently visible.</summary>
    bool Showing { get; set; }

    /// <summary>Archetype index whose entity IDs should be sampled on the next readback (-1 for none).</summary>
    int SelectedArchetype { get; set; }

    /// <summary>Latest async snapshot of the GPU ECS world, or null before the first readback finishes.</summary>
    GpuWorldSnapshot? Snapshot { get; }

    /// <summary>The name of the world it follows, or null while no GPU world is running.</summary>
    string? World { get; }

    /// <summary>Whether GPU passes are timed at all: only with the timing layer (Linux, <c>XANADU_GPU_TIMES</c> not 0).</summary>
    bool TimingOn { get; }

    /// <summary>The world's GPU passes in recording order, in ms per frame (live 0.1 s and avg 1 s windows).</summary>
    IReadOnlyList<GpuTimingRow> Timings { get; }

    /// <summary>Updates inspection state and rolls GPU timing windows.</summary>
    void Refresh(float delta);
}
