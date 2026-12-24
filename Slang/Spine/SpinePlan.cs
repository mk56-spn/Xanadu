using System;
using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;
using XSlang.Frames;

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
    int[] WritesSlots,
    SpineAccess Sync,
    SpineAccess? ArgsSync,
    bool Batched = false,
    bool Fusable = false,
    bool Prewritten = false,
    SpineStart? Start = null,
    string? Path = null)
{
    // Start: set for a step that runs only as a world begins (Docs/xslang/frame-lists.md §7).
    // Path: a frame list's call path (e.g. Frame/UpdatePlay/JudgePresses), shown by the graph, PERF, and step cut.

    /// <summary>The number its first round runs as (<see cref="SpineDoll1System.FirstRound"/>).</summary>
    public uint FirstRound { get; init; }

    /// <summary>The query its threads run over (<see cref="SpineDispatch.Query"/>).</summary>
    public int Query { get; init; }

    /// <summary>The step's readable name: its call path when it has one, else its generated/entry name.</summary>
    public string Label => Path ?? Name;

    /// <summary>The step records structural commands (spawn, despawn, add, remove), so playback runs after it.</summary>
    public bool Records => System.Array.IndexOf(WritesSlots, SpinePlan.CommandsSlot) >= 0;
}

/// <summary>
/// Compiled Doll 2 meshlet shader, one a mesh pair (<see cref="SpinePairs.Mesh"/>): its meshlet system drawn with the
/// look at <see cref="Fragment"/>. <see cref="Id"/> is the pair's place, its pipeline's index and its record region.
/// </summary>
public sealed record GeometryShaderEntry(
    int Id,
    string Name,
    CompiledShader Shader,
    int Fragment,
    string? EmitsVarying,
    int MaxVertices,
    int MaxTriangles);

/// <summary>
/// Compiled Doll 2 corner system: a vertex stage drawing an entity's <c>DynamicMesh</c>, an instance a primitive.
/// <see cref="Source"/> is its vertex source in DrawPrep (0 is the full-target quad): a draw's pipeline is
/// the place of its <see cref="SpinePair"/> in <see cref="ShaderRegistry.Pairs"/>.
/// </summary>
public sealed record CornerShaderEntry(int Source, string Name, CompiledShader Shader);

/// <summary>
/// Compiled Doll 3 fragment shader entry with full Doll ancestry and MRT merge targets. It is keyed by its
/// <see cref="PrimaryComponent"/>, or by its <see cref="PrimaryTag"/> when it reads none.
/// </summary>
public sealed record FragmentShaderEntry(
    int Id,
    string Name,
    CompiledShader Shader,
    string? PrimaryComponent,
    string? PrimaryTag,
    bool ReadsBackdrop,
    bool Opaque,
    bool OrderDepth,
    SpineStencilMode Stencil,
    IReadOnlyList<SpineMergeTarget> Merges);

/// <summary>Every compiled Doll 2 and Doll 3 shader in a <see cref="SpinePlan"/>.</summary>
public sealed record ShaderRegistry(
    IReadOnlyList<GeometryShaderEntry> Geometry,
    IReadOnlyList<CornerShaderEntry> Corners,
    IReadOnlyList<FragmentShaderEntry> Fragments,
    IReadOnlyList<SpinePair> Pairs);

/// <summary>
/// The Spine's own passes, compiled against the plan's ABI: world init, draw prep, ordered sort, the quad vertex stage.
/// ArgsAll runs the <c>BatchedArgs</c> batched systems' args, the <c>FramedArgs</c> whose args a frame may change first.
/// </summary>
public sealed record SpineRuntimeShaders(CompiledShader Init, CompiledShader Carry, CompiledShader PrepArgs, CompiledShader Prep, CompiledShader Sort, CompiledShader QuadVertex,
    CompiledShader ArgsAll, int BatchedArgs, int FramedArgs, CompiledShader BackdropFirst, CompiledShader BackdropDown, CompiledShader Upload);

/// <summary>
/// One component: its kind (its bit in an archetype key), the bytes of one row (scalar layout), where each field sits
/// in it, by name (empty until reflection reads them), and the module that declares it; its rows live in the world
/// buffer's heaps.
/// </summary>
public sealed record SpineComponentSlot(
    string Name, int Kind, int Stride, IReadOnlyDictionary<string, SpineFieldSlot> Fields, string? Module,
    XSlang.ComponentIndexKind Index = XSlang.ComponentIndexKind.None, string? IndexField = null, string? IndexValueType = null);

/// <summary>
/// One field of a component's row: its byte offset and size (scalar layout), whether it holds whole numbers, and
/// whether a whole number is signed (an <c>int</c>; false for <c>uint</c>).
/// </summary>
public readonly record struct SpineFieldSlot(int Offset, int Size, bool Whole = false, bool Signed = false);

/// <summary>One zero-size tag: its presence kind (after every component's), and the module that declares it.</summary>
public sealed record SpineTagBit(string Name, int Kind, string? Module = null);

/// <summary>One CPU→GPU inbox: its BDA slot, row stride and where the GPU reads its row count.</summary>
public sealed record SpineInboxSlot(string Name, string Type, int BdaSlot, int Stride);

/// <summary>One GPU→CPU outbox: its BDA slot, row stride and rows.</summary>
public sealed record SpineOutboxSlot(string Name, string Type, int BdaSlot, int Stride, int Capacity, bool HostSized);

/// <summary>
/// One typed event stream: its row type's name, the BDA slots of its rows, sort records (<see cref="SortSize"/> of
/// them, 16 bytes each) and count, its reflected row stride, the most rows a frame and whether anything consumes it.
/// A built-in structural-change stream (<see cref="Change"/>) has a display <see cref="Name"/> (<c>Added&lt;Health&gt;</c>)
/// and a generated code <see cref="Identifier"/> for its row type and helpers, and watches the kind <see cref="SubjectKind"/>.
/// </summary>
public sealed record SpineEventSlot(string Name, int BdaSlot, int OrderBdaSlot, int CountBdaSlot, int Stride, int Capacity, int SortSize, bool Consumed,
    string? Code = null, XSlang.ChangeEventKind? Change = null, uint? SubjectKind = null, string? Subject = null)
{
    /// <summary>The name generated Slang uses for this stream's helper functions (the declared event's name, or the built-in stream's code).</summary>
    public string Identifier => Code ?? Name;

    /// <summary>The generated row struct's name: the declared event's name, or a safe name for a built-in change stream.</summary>
    public string RowType => Change is null ? Name : $"_spineChangeEvent_{Identifier}";

    /// <summary>The generated sort step's name.</summary>
    public string SortStep => SpineEvents.SortStep(Identifier);

    /// <summary>The module that declares it; null for a built-in change stream.</summary>
    public string? Module { get; init; }

    /// <summary>Whether it is one of the engine's own, whose code emits it whether or not this program consumes it.</summary>
    internal bool IsEngine => XSlang.EngineModules.Has(Module);

    /// <summary>Whether an <c>emit</c> of it is compiled.</summary>
    internal bool Emitted => Consumed || IsEngine;

    /// <summary>Its row's leaves by name (<see cref="SpineRows"/>), empty before reflection reads them.</summary>
    public IReadOnlyDictionary<string, SpineFieldSlot> Fields { get; init; } = new Dictionary<string, SpineFieldSlot>();

    /// <summary>Bytes of its rows' buffer, and of its sort records' (16 bytes each).</summary>
    public long RowsBytes => System.Math.Max(16L, (long)Capacity * System.Math.Max(Stride, 4));
    public long OrderBytes => System.Math.Max(16L, (long)SortSize * 16);
}

/// <summary>
/// One used index: the name lookups use (<c>indexCount&lt;Name&gt;</c>), whether its key is a value or a linked entity,
/// the value's type, the component kind it gathers from (-1 for another feature's source), the BDA slots of its sorted
/// entries and sort scratch (64-bit rows), its distinct values, its meta words (<see cref="SpineIndex.MetaWords"/>), a
/// radix/gather block-count buffer, and the entries it has room for in a new world.
/// </summary>
public sealed record SpineIndexSlot(
    string Name,
    XSlang.ComponentIndexKind Kind,
    string ValueType,
    int ComponentKind,
    int EntriesBdaSlot,
    int ValuesBdaSlot,
    int MetaBdaSlot,
    int Capacity,
    int SortBdaSlot,
    int CountsBdaSlot);

/// <summary>
/// One <c>pool Buffer</c>: its BDA slot, row type and stride, slots and rows a slot (the buffer holds
/// <c>Count * Rows</c> rows), the shader data file it is filled from and saved to, or null, and the asset file under
/// <c>Assets/</c> whose raw bytes fill it read-only (<c>bytes:</c>), or null.
/// </summary>
public sealed record SpineBufferSlot(string Name, string Type, int BdaSlot, int Stride, int Count, int Rows, string? File, string? Asset)
{
    /// <summary>Every row of every slot.</summary>
    public long Bytes => (long)Stride * Count * Rows;

    /// <summary>Working memory: kept across frames, but not snapshotted, carried or shown.</summary>
    public bool Scratch { get; init; }

    /// <summary>For <c>pool List</c>, the companion <c>uint</c> buffer holding the live used row count per slot.</summary>
    public string? CountBuffer { get; init; }

    /// <summary>Whether this pool is a <c>pool List</c> tracking its used row count.</summary>
    public bool IsList => CountBuffer is not null;

    /// <summary>A frame-list singleton's row, or its entity's handle.</summary>
    public bool Singleton => Name.StartsWith(FrameCompiler.SingletonPrefix, StringComparison.Ordinal);

    /// <summary>Its name as the code says it: a singleton's own.</summary>
    public string Shown => Singleton ? Name[FrameCompiler.SingletonPrefix.Length..] : Name;

    /// <summary>The engine's own bookkeeping, or working memory: nothing to show.</summary>
    public bool Hidden => Scratch || Name.StartsWith(FrameCompiler.MadePrefix, StringComparison.Ordinal) || Name.StartsWith("_spineListLen_", StringComparison.Ordinal);

    /// <summary>Its row's leaves by name (<see cref="SpineRows"/>; "" for a type that is no struct), empty before reflection reads them.</summary>
    public IReadOnlyDictionary<string, SpineFieldSlot> Fields { get; init; } = new Dictionary<string, SpineFieldSlot>();
}

/// <summary>
/// One CPU-set scalar in the plan's scalar block: its Slang type, where it sits and how big it is, and the value its
/// <c>[Default(…)]</c> gives it (zero without one), which the world starts with.
/// </summary>
/// <summary>A uniform in the scalars block: its <c>[Default(…)]</c>, and the names its <c>[Options("a|b")]</c> gives a whole-number value's choices (0 first; null without).</summary>
public sealed record SpineScalarSlot(string Name, string Type, int Offset, int Size, System.Numerics.Vector4 Default = default, string[]? Options = null);

/// <summary>One saved leaf of a <c>[Saved]</c> component or relation: its name (<c>stats.hp</c> inside a struct) and the type a scene file stores it as.</summary>
public sealed record SpineSavedField(string Name, string Type);

/// <summary>One <c>[Saved]</c> kind the plan lists: its displayed name, its kind (or relation ordinal), its layout and, for a relation, its key.</summary>
public sealed record SpineSavedKind(string Name, int Kind, IReadOnlyList<SpineSavedField> Fields, string? Key = null, string? KeyType = null);

/// <summary>The plan's saved kinds and layouts (<see cref="SpineSavedKind"/>), and its scene membership component when it has one.</summary>
public sealed record SpineSavedLayout(IReadOnlyList<SpineSavedKind> Components, IReadOnlyList<SpineSavedKind> Tags,
    IReadOnlyList<SpineSavedKind> Relations, SpineSavedKind? SceneId = null);

/// <summary>
/// Pure compiled execution plan for the 3-Doll Matryoshka Spine.
/// Contains zero references to source text or AST nodes.
/// </summary>
public sealed record SpinePlan(
    int BdaSlotCount,
    int FrameArenaBytes,
    int WorldEntities,
    int CpuEntities,
    SpineWorldLayout World,
    IReadOnlyList<SpineComponentSlot> Components,
    IReadOnlyList<SpineTagBit> Tags,
    IReadOnlyList<SpineInboxSlot> Inboxes,
    IReadOnlyList<SpineOutboxSlot> Outboxes,
    IReadOnlyList<SpineListSlot> Lists,
    IReadOnlyList<SpineEventSlot> Events,
    IReadOnlyList<SpineIndexSlot> Indexes,
    IReadOnlyList<SpineScalarSlot> Scalars,
    int ScalarBytes,
    IReadOnlyList<SpineSurfacePool> SurfacePools,
    IReadOnlyList<SpineBufferSlot> Buffers,
    IReadOnlyList<Doll1Step> Doll1Steps,
    ShaderRegistry Shaders,
    SpineRuntimeShaders Runtime,
    CompiledShader Playback)
{
    // Fixed BDA slots, in the global table's order (SpineAbi).
    public const int WorldMetaSlot = 0;
    public const int FrameArenaSlot = 1;
    public const int WorldSlot = 2;
    public const int ScalarsSlot = 3;
    public const int CountsSlot = 4;
    public const int ArgsSlot = 5;
    public const int OpaqueCommandsSlot = 6;
    public const int OrderedCommandsSlot = 7;
    public const int OpaqueMeshCommandsSlot = 8;
    public const int OrderedMeshCommandsSlot = 9;
    public const int DrawCountsSlot = 10;
    public const int CommandsSlot = 11;
    /// <summary>The carry pass's table of the world it carries (<see cref="SpineCarryCodegen"/>), the first frame after a keeping load.</summary>
    public const int CarrySlot = 12;
    /// <summary>The mesh pairs' <c>(entity, part)</c> records draw prep writes.</summary>
    public const int MeshletsSlot = 13;
    /// <summary>The world's tables that grow (<see cref="SpineWorldLayout"/>): the entities', the archetype records, the commands' values, a playback's fold and changes.</summary>
    public const int EntitiesSlot = 14, ArchsSlot = 15, ValuesSlot = 16, FoldSlot = 17, ChangesSlot = 18;
    /// <summary>What the engine's passes know of the game (<see cref="SpineTables"/>).</summary>
    public const int TablesSlot = 19;
    public const int FirstUserSlot = 20;

    /// <summary>Most surfaces a plan can hold (bindless table rows in the world meta).</summary>
    public const int MaxSurfaces = 256;

    /// <summary>
    /// The names this plan's tags and systems went by in the world a keeping load carries from, old to new: a stack
    /// renamed (<see cref="SpineMove.Renames"/>) keeps its world's tagged entities and its systems' lists.
    /// </summary>
    public IReadOnlyDictionary<string, string> Renamed { get; init; } = new Dictionary<string, string>();

    /// <summary>Meshlets a mesh pair (a meshlet system with a look) has room for in a new world: it grows.</summary>
    public const int FirstMeshlets = 4096;

    /// <summary>Draws a pass's opaque or ordered stream has room for in a new world: it grows.</summary>
    public const int FirstDraws = 16384;

    /// <summary>Most mesh pairs (a meshlet system with a look, <see cref="SpinePairs.Mesh"/>) a plan draws with.</summary>
    public const int MaxGeometry = 32;

    /// <summary>Most pipelines a pass holds (<see cref="SpinePairs"/>): the device layer's execution set, <c>SET_MOST</c>.</summary>
    public const int MaxPipelines = 256;

    /// <summary>Threads of the draw sort's one workgroup a stream.</summary>
    public const int SortThreads = 1024;

    /// <summary>Passes a frame whose sorted streams are kept, to be copied while what they draw is unchanged.</summary>
    public const int DrawCacheSlots = 4;

    /// <summary>Commands the quad buffer holds at so many draws a stream: both streams, what is drawn, each kept stream, then their keys.</summary>
    public static long QuadCommandRecords(int draws) => (4L + 2 * DrawCacheSlots) * draws + 2 + 2 * DrawCacheSlots;

    /// <summary>Bytes of one indirect dispatch in the args table: groups x, y, z and a pad.</summary>
    public const int ArgsStride = 16;

    public const int NumbersUniform = 1;

    /// <summary>The words of the numbers' block (<see cref="SpinePlaces"/>), at uniform slot <see cref="NumbersUniform"/> in every stage: what the engine's programs read of this plan's kinds, offsets and sizes.</summary>
    public uint[] Numbers { get; init; } = [];

    /// <summary>The words of the game's tables (<see cref="SpineTables"/>), its components' defaults left out.</summary>
    public int TableWords { get; init; }

    /// <summary>Bytes of the tables' buffer: the defaults are after the words, a row of its stride a component.</summary>
    public long TableBytes => 4L * TableWords + Components.Sum(c => (c.Stride + 15L) & ~15L);

    /// <summary>The loops a guarded build watches, by site number (<see cref="SpineLoopHits"/>); none without guards.</summary>
    public IReadOnlyList<XSlang.Compiler.SpineSite> LoopSites { get; init; } = [];

    /// <summary>What the compiler warned about, each on its file and line, for the IDE's problem list.</summary>
    public IReadOnlyList<XSlang.XsError> Warnings { get; init; } = [];

    /// <summary>Runs of steps each recorded as one dispatch (<see cref="SpineFusedRun"/>), in plan order; none unless compiled to fuse.</summary>
    public IReadOnlyList<SpineFusedRun> Fused { get; init; } = [];

    /// <summary>Whether a fused run before step <paramref name="at"/> (its place in the plan) writes its args (<see cref="SpineFusedRun.Ahead"/>).</summary>
    public bool ArgsAhead(int at)
    {
        foreach (SpineFusedRun run in Fused)
            if (System.Array.IndexOf(run.Ahead, at) >= 0)
                return true;
        return false;
    }

    /// <summary>The asserts an IDE build checks, by site number (<see cref="SpineAssertHits"/>); none in a game's build.</summary>
    public IReadOnlyList<XSlang.Compiler.SpineSite> AssertSites { get; init; } = [];

    /// <summary>The indexes into pools and lists an IDE build checks, by site number (<see cref="SpineBoundsHits"/>).</summary>
    public IReadOnlyList<XSlang.Compiler.SpineSite> BoundsSites { get; init; } = [];

    /// <summary>The relation types and their storage (Docs/xslang/spine.md §9.4f), in declaration order.</summary>
    public IReadOnlyList<SpineRelationSlot> Relations { get; init; } = [];

    /// <summary>What each system and look touches, by its name.</summary>
    public IReadOnlyDictionary<string, SpineUses> Uses { get; init; } = new Dictionary<string, SpineUses>();

    /// <summary>The files of the program's <c>sound</c>s (game paths), each at the number its name stands for: what the host's bank plays.</summary>
    public IReadOnlyList<string> Sounds { get; init; } = [];

    /// <summary>The kinds a scene saves, with their layouts; <see cref="SpineScene"/> is on when <see cref="SpineSavedLayout.SceneId"/> is.</summary>
    public SpineSavedLayout Saved { get; init; } = new([], [], []);

    /// <summary>The program's declared modules (<c>module a.b;</c>), in file order.</summary>
    public IReadOnlyList<string> Modules { get; init; } = [];

    /// <summary>The declared scene files (<c>scene Name = "path";</c>), in program order: each declaration's name stands for its index here.</summary>
    public IReadOnlyList<string> SceneFiles { get; init; } = [];

    /// <summary>The BDA slot of the scene scratch buffer (host-sized from the scene), or -1 without a scene.</summary>
    public int SceneScratchSlot { get; init; } = -1;

    /// <summary>The prefabs and the singletons built as one, by number: they take no kind.</summary>
    public IReadOnlyList<SpinePrefabSlot> Prefabs { get; init; } = [];

    /// <summary>Presence kinds: every component, then every tag.</summary>
    public int KindCount => Components.Count + Tags.Count;

    /// <summary>Bytes of the world meta's counters (SpineAbi's <c>SpineWorldMeta</c>): error words, then counts.</summary>
    public const int MetaHeaderBytes = 4 * SpineWorldLayout.MetaHeaderWords;

    /// <summary>Where draw prep's args sit in the args table: after every step's.</summary>
    public int PrepArgsIndex => Doll1Steps.Count;

    /// <summary>Where the backdrop pyramid's levels' args sit (<see cref="SpineBackdropCodegen"/>): after draw prep's.</summary>
    public int BackdropArgsIndex => Doll1Steps.Count + 1;

    /// <summary>Indirect dispatches the args table holds: every step's, draw prep's, then the backdrop levels'.</summary>
    public int ArgsCount => Doll1Steps.Count + 1 + SpineBackdropCodegen.Levels;

    /// <summary>
    /// Threads a system of the batched systems' args (<c>_spine_args_all</c>, playback): a warp, its first lane working,
    /// so each system's args run in a warp of their own. Several in one warp ran one after another, each a different
    /// branch of the switch.
    /// </summary>
    public const int ArgsAllThreads = 32;

    /// <summary>Threads of structural playback's one workgroup (<see cref="SpinePlaybackCodegen"/>).</summary>
    public const int PlaybackThreads = 1024;

    /// <summary>Bytes of the world meta (SpineAbi): the counters, then the sampled and storage surface tables.</summary>
    public const int WorldMetaBytes = MetaHeaderBytes + 2 * 4 * MaxSurfaces;

    /// <summary>Threads the world's init pass runs: one per row of the largest table it clears, or its list rows.</summary>
    public long InitThreads => SpineRuntimeCodegen.InitThreads(World, Lists, FrameArenaBytes);

    /// <summary>Where the sampled surface table starts in the world meta.</summary>
    public int SurfaceTablesOffset => MetaHeaderBytes;
}
