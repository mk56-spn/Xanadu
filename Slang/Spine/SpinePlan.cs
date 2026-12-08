using System.Collections.Generic;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A compiled Doll 1 compute step in execution order. Steps whose count, <c>repeat</c> or <c>when</c> the GPU decides
/// carry an <see cref="Args"/> entry that writes their indirect dispatch at <see cref="Index"/> in the args table
/// (0 groups to skip a round); the rest dispatch <see cref="Direct"/> groups.
/// </summary>
public sealed record Doll1Step(
    string Name,
    int Index,
    CompiledShader Shader,
    CompiledShader? Args,
    int GroupSizeX,
    int GroupSizeY,
    int Rounds,
    uint DirectX,
    uint DirectY,
    int[] ReadsSlots,
    int[] WritesSlots);

/// <summary>Compiled Doll 2 geometry (meshlet) shader entry.</summary>
public sealed record GeometryShaderEntry(
    int Id,
    string Name,
    CompiledShader Shader,
    string? EntityComponent,
    string? EmitsVarying,
    int MaxVertices,
    int MaxTriangles);

/// <summary>
/// Compiled Doll 2 corner system: a vertex stage drawing an entity's <c>DynamicMesh</c>, an instance a primitive.
/// <see cref="Source"/> is its vertex source in DrawPrep (0 is the full-target quad): a draw's pipeline is
/// <c>Source * fragments + fragment</c>.
/// </summary>
public sealed record CornerShaderEntry(int Source, string Name, CompiledShader Shader);

/// <summary>Compiled Doll 3 fragment shader entry with full Doll ancestry and MRT merge targets.</summary>
public sealed record FragmentShaderEntry(
    int Id,
    string Name,
    CompiledShader Shader,
    string? PrimaryComponent,
    bool ReadsBackdrop,
    bool Opaque,
    bool OrderDepth,
    SpineStencilMode Stencil,
    IReadOnlyList<SpineMergeTarget> Merges);

/// <summary>Every compiled Doll 2 and Doll 3 shader in a <see cref="SpinePlan"/>.</summary>
public sealed record ShaderRegistry(
    IReadOnlyList<GeometryShaderEntry> Geometry,
    IReadOnlyList<CornerShaderEntry> Corners,
    IReadOnlyList<FragmentShaderEntry> Fragments)
{
    public FragmentShaderEntry? FindFragmentByComponent(string componentName)
    {
        foreach (FragmentShaderEntry fragment in Fragments)
            if (fragment.PrimaryComponent == componentName)
                return fragment;
        return null;
    }
}

/// <summary>The Spine's own passes, compiled against the plan's ABI: world init, draw prep, ordered sort, the quad vertex stage.</summary>
public sealed record SpineRuntimeShaders(CompiledShader Init, CompiledShader Prep, CompiledShader Sort, CompiledShader QuadVertex);

/// <summary>One component column: its presence kind, its BDA slot and the bytes of one row (scalar layout).</summary>
public sealed record SpineComponentSlot(string Name, int Kind, int BdaSlot, int Stride);

/// <summary>One zero-size tag: its presence kind (after every component's).</summary>
public sealed record SpineTagBit(string Name, int Kind);

/// <summary>One CPU→GPU inbox: its BDA slot, row stride and where the GPU reads its row count.</summary>
public sealed record SpineInboxSlot(string Name, string Type, int BdaSlot, int Stride, int CountIndex);

/// <summary>One GPU→CPU outbox: its BDA slot, row stride and rows.</summary>
public sealed record SpineOutboxSlot(string Name, string Type, int BdaSlot, int Stride, int Capacity, bool HostSized);

/// <summary>One system-local list: its generated name, BDA slot, row stride and rows.</summary>
public sealed record SpineListSlot(string Name, string Type, int BdaSlot, int Stride, int Capacity);

/// <summary>One CPU-set scalar in the plan's scalar block: its Slang type, where it sits and how big it is.</summary>
public sealed record SpineScalarSlot(string Name, string Type, int Offset, int Size);

/// <summary>
/// Pure compiled execution plan for the 3-Doll Matryoshka Spine (Docs/xslang/spine.md §4, §8).
/// Contains zero references to source text or AST nodes.
/// </summary>
public sealed record SpinePlan(
    int BdaSlotCount,
    int FrameArenaBytes,
    int WorldEntities,
    int CpuEntities,
    IReadOnlyList<SpineComponentSlot> Components,
    IReadOnlyList<SpineTagBit> Tags,
    IReadOnlyList<SpineInboxSlot> Inboxes,
    IReadOnlyList<SpineOutboxSlot> Outboxes,
    IReadOnlyList<SpineListSlot> Lists,
    IReadOnlyList<SpineScalarSlot> Scalars,
    int ScalarBytes,
    IReadOnlyList<SpineSurfacePool> SurfacePools,
    IReadOnlyList<SpineBufferPool> BufferPools,
    IReadOnlyList<Doll1Step> Doll1Steps,
    ShaderRegistry Shaders,
    SpineRuntimeShaders Runtime)
{
    // Fixed BDA slots, in the global table's order (SpineAbi).
    public const int WorldMetaSlot = 0;
    public const int FrameArenaSlot = 1;
    public const int PresenceSlot = 2;
    public const int ScalarsSlot = 3;
    public const int CountsSlot = 4;
    public const int ArgsSlot = 5;
    public const int OpaqueCommandsSlot = 6;
    public const int OrderedCommandsSlot = 7;
    public const int OpaqueMeshCommandsSlot = 8;
    public const int OrderedMeshCommandsSlot = 9;
    public const int DrawCountsSlot = 10;
    public const int FirstUserSlot = 11;

    /// <summary>Most surfaces a plan can hold (bindless table rows in the world meta).</summary>
    public const int MaxSurfaces = 256;

    /// <summary>Most entities one meshlet system draws in a pass.</summary>
    public const int MeshEntitiesPerShader = 512;

    /// <summary>Most draws a pass's opaque or ordered stream holds.</summary>
    public const int MaxDraws = 16384;

    /// <summary>Most fragment or geometry shaders a plan draws with.</summary>
    public const int MaxShaders = 32;

    /// <summary>Threads of the draw sort's one workgroup a stream.</summary>
    public const int SortThreads = 1024;

    /// <summary>Bytes of one indirect dispatch in the args table: groups x, y, z and a pad.</summary>
    public const int ArgsStride = 16;

    /// <summary>Presence kinds: every component, then every tag.</summary>
    public int KindCount => Components.Count + Tags.Count;

    /// <summary>uint words of one kind's presence bitset.</summary>
    public int PresenceWords => (WorldEntities + 31) / 32;

    /// <summary>
    /// Bytes of the world meta (SpineAbi): a 16-byte header, then targets, reads, materials, themes and draw
    /// orders (a uint an entity each), then the sampled and storage surface tables, then the mesh entity lists.
    /// </summary>
    public int WorldMetaBytes => 16 + 5 * 4 * WorldEntities + 2 * 4 * MaxSurfaces + 4 * MeshEntitiesPerShader * MaxShaders;

    /// <summary>Where the sampled surface table starts in the world meta.</summary>
    public int SurfaceTablesOffset => 16 + 5 * 4 * WorldEntities;
}
