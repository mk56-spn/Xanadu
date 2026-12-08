using System.Collections.Generic;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>How a Doll 1 compute step is dispatched by <c>SpineRunner</c>.</summary>
public enum Doll1DispatchKind
{
    Once,
    Entities,
    Index,
    Groups,
    Pixels,
    Indirect,
}

/// <summary>Compiled Doll 1 compute step in topological execution order.</summary>
public sealed record Doll1Step(
    string Name,
    CompiledShader Shader,
    Doll1DispatchKind DispatchKind,
    int GroupSizeX,
    int GroupSizeY,
    string? CountExpr,
    string? GroupCountExpr,
    string? PixelTargetExpr,
    Repeat? Repeat,
    string? When,
    string? LaunchedBy,
    int[] ReadsSlots,
    int[] WritesSlots,
    bool WritesOnlyCached,
    int CachedGroupId);

/// <summary>Compiled Doll 2 geometry (meshlet/vertex) shader entry.</summary>
public sealed record GeometryShaderEntry(
    int Id,
    string Name,
    CompiledShader Shader,
    string? EntityComponent,
    string? EmitsVarying,
    int MaxVertices,
    int MaxTriangles);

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

/// <summary>Registry of all compiled Doll 2 and Doll 3 shaders in a <see cref="SpinePlan"/>.</summary>
public sealed record ShaderRegistry(
    IReadOnlyList<GeometryShaderEntry> Geometry,
    IReadOnlyList<FragmentShaderEntry> Fragments)
{
    public FragmentShaderEntry? FindFragmentByComponent(string componentName)
    {
        for (int i = 0; i < Fragments.Count; i++)
        {
            if (Fragments[i].PrimaryComponent == componentName)
                return Fragments[i];
        }
        return null;
    }
}

/// <summary>One flat SoA component table slot in the GPU World ECS.</summary>
public sealed record SpineComponentSlot(string Name, int ComponentId, int BdaSlot);

/// <summary>One zero-size tag bit in the GPU World ECS entity mask.</summary>
public sealed record SpineTagBit(string Name, int BitIndex);

/// <summary>One CPU-&gt;GPU inbox buffer slot in the global BDA table.</summary>
public sealed record SpineInboxSlot(string Name, string Type, int BdaSlot, int Capacity);

/// <summary>One GPU-&gt;CPU outbox buffer slot in the global BDA table.</summary>
public sealed record SpineOutboxSlot(string Name, string Type, int BdaSlot, int Capacity, bool HostSized);

/// <summary>Dirty-bit cache dependency group for <c>Cached</c> surfaces/buffers.</summary>
public sealed record SpineCacheGroup(int GroupId, int[] InputSlots, int[] OutputSlots);

/// <summary>
/// Pure compiled execution plan for the 3-Doll Matryoshka Spine (Docs/xslang/spine.md §4).
/// Contains zero references to source text or AST nodes.
/// </summary>
public sealed record SpinePlan(
    int BdaSlotCount,
    int FrameArenaBytes,
    IReadOnlyList<SpineComponentSlot> Components,
    IReadOnlyList<SpineTagBit> Tags,
    IReadOnlyList<SpineInboxSlot> Inboxes,
    IReadOnlyList<SpineOutboxSlot> Outboxes,
    IReadOnlyList<SpineSurfacePool> SurfacePools,
    IReadOnlyList<SpineBufferPool> BufferPools,
    IReadOnlyList<Doll1Step> Doll1Steps,
    ShaderRegistry Shaders,
    IReadOnlyList<SpineCacheGroup> CachedGroups)
{
    public const int WorldMetaSlot = 0;
    public const int FrameArenaSlot = 1;
    public const int FirstUserSlot = 2;
}
