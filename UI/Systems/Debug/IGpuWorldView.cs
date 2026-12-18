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

/// <summary>Latest async inspection snapshot of the host's GPU ECS world.</summary>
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
/// F3's GPU tab data source: bridges the host's GPU ECS world (<c>ISpineWorld</c>) and its GPU pass timings
/// to <see cref="GpuWorldPane"/>. Only runs async readbacks and timing capture while <see cref="Showing"/> is true.
/// </summary>
public interface IGpuWorldView
{
    /// <summary>Whether F3's GPU tab is currently visible.</summary>
    bool Showing { get; set; }

    /// <summary>Archetype index whose entity IDs should be sampled on the next readback (-1 for none).</summary>
    int SelectedArchetype { get; set; }

    /// <summary>Why the host's GPU world failed to boot, or null.</summary>
    string? Problem { get; }

    /// <summary>Latest async snapshot of the GPU ECS world, or null before the first readback finishes.</summary>
    GpuWorldSnapshot? Snapshot { get; }

    /// <summary>Timed GPU passes under the <c>spine</c> scope (live 0.1 s and avg 1 s windows).</summary>
    IReadOnlyList<GpuTimingRow> Timings { get; }

    /// <summary>
    /// Rows above the Spine's line still drawn by the old path because their material has no look yet, by shader, as
    /// of the last frame.
    /// </summary>
    IReadOnlyDictionary<string, int> WaitingLooks { get; }

    /// <summary>Updates inspection state and rolls GPU timing windows.</summary>
    void Refresh(float delta);
}
