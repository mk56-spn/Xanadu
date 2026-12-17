namespace XSlang.Compiler;

/// <summary>Lifetime of a pooled GPU Surface or Buffer slot.</summary>
public enum PoolLife
{
    OneFrame,
    MultiFrame,
}

/// <summary>Blend mode on a Doll 3 <c>merge</c> statement.</summary>
public enum MergeBlend
{
    Replace,
    Mix,
    Premultiplied,
    Add,
    Multiply,
    Max,
}

/// <summary>One declared component in the GPU World ECS, and the module that declares it (null outside one).</summary>
public sealed record SpineComponent(string Name, bool IsPublic, string BodyText, int Line, string SourceLabel, string? Module = null);

/// <summary>One declared zero-size tag in the GPU World ECS (bit in entity presence mask), and its module.</summary>
public sealed record SpineTag(string Name, bool IsPublic, int Line, string SourceLabel, string? Module = null);

/// <summary>One declared typed event stream: its struct's fields, the most rows a frame (null for the default), and its module.</summary>
public sealed record SpineEvent(string Name, bool IsPublic, string BodyText, string? CapacityExpr, int Line, string SourceLabel, string? Module = null);

/// <summary>One CPU-&gt;GPU typed inbox channel.</summary>
public sealed record SpineInbox(string Name, string Type, string? CapacityExpr);

/// <summary>One GPU-&gt;CPU typed outbox channel.</summary>
public sealed record SpineOutbox(string Name, string Type, string? CapacityExpr, bool HostSized);

/// <summary>One scalar uniform parameter.</summary>
public sealed record SpineUniform(string Name, string Type, string Attributes);

/// <summary>One bound texture resource.</summary>
public sealed record SpineTexture(string Name, bool Layers);

/// <summary>Pre-declared VRAM pool of Surface entities. <c>after: a b</c> draws its passes after those pools' passes.</summary>
public sealed record SpineSurfacePool(
    string Name,
    int Count,
    string Format,
    int Width,
    int Height,
    bool ScreenSized,
    int Mips,
    bool DepthStencil,
    PoolLife Life,
    bool History,
    bool Cached,
    IReadOnlyList<string>? After = null);

/// <summary>
/// <c>pool Buffer name[count] { type: T, rows: n[, file: "path" | bytes: "path"] }</c>: a kept storage buffer of
/// <c>count</c> slots of <c>n</c> rows of T, reached by its name (<c>name[i]</c> over every row, <c>name.slot(s)</c> for
/// one slot's rows). With <see cref="File"/>, the world fills it from that shader data file when it loads the plan, and
/// writes it back there when asked to save (Storage, <c>Assets/ShaderData/&lt;file&gt;.xsd</c>). With
/// <see cref="Asset"/> (a <c>uint</c> buffer only), it fills it with the raw bytes of that file under <c>Assets/</c>,
/// zero-padded to whole words, and never saves it.
/// </summary>
public sealed record SpineBufferPool(
    string Name, int Count, string ElementType, string Rows, string? File, string? Asset, int Line, string SourceLabel);

/// <summary>Stencil test/write mode for a Doll 3 fragment system.</summary>
public enum SpineStencilMode { None, Volume, Equal, NotEqual, Clear }

/// <summary>One <c>merge expr into target [with blend mode];</c> found in a Doll 3 fragment system.</summary>
public sealed record SpineMergeTarget(string TargetExpr, MergeBlend Blend, int ColorSlot);

/// <summary>
/// <c>list T name[capacity];</c> written inside a system body: a GPU buffer the system owns, reached by its plain name
/// inside the system and as <c>system.name</c> from later ones (Docs/xslang/spine.md §8).
/// </summary>
public sealed record SpineLocalList(string System, string Name, string Type, string Capacity)
{
    /// <summary>The name its storage goes by in generated code.</summary>
    public string Global => $"{System}__{Name}";
}

/// <summary><c>repeat r &lt; count [max most]</c>: the rounds run, and the most the runner dispatches when the count is the GPU's.</summary>
public sealed record SpineRepeat(string Round, string Count, int Most);

/// <summary>Doll 1 compute system: sim, UI layout/input, 3D transforms/culling, dynamic mesh deform, pixel ops.</summary>
public sealed record SpineDoll1System(
    string Name,
    bool IsPublic,
    Domain Domain,
    IReadOnlyList<string> After,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Writes,
    SpineRepeat? Repeat,
    string? When,
    string? LaunchedBy,
    string BodyText,
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<SpineLocalList> Lists,
    int Line,
    string SourceLabel,
    int BodyLine = 0);

/// <summary>Doll 2 geometry system: meshlet stage feeding Raster with explicit Varyings.</summary>
public sealed record SpineGeometrySystem(
    string Name,
    bool IsPublic,
    MeshletDomain Meshlet,
    Launcher? Launch,
    IReadOnlyList<string> After,
    string? When,
    string BodyText,
    IReadOnlyList<Statement> Statements,
    int Line,
    string SourceLabel,
    int BodyLine = 0);

/// <summary>
/// Doll 2 corner system: a vertex stage that places each corner of each primitive in an entity's <c>DynamicMesh</c>
/// (one instanced draw an entity: an instance a primitive).
/// </summary>
public sealed record SpineCornerSystem(
    string Name,
    CornerDomain Corner,
    string BodyText,
    int Line,
    string SourceLabel,
    int BodyLine = 0);

/// <summary>Doll 3 decoupled fragment system: shades pixels of any entity wearing its component(s).</summary>
public sealed record SpineFragmentSystem(
    string Name,
    bool IsPublic,
    FragmentDomain Domain,
    bool ReadsBackdrop,
    bool Opaque,
    bool OrderDepth,
    SpineStencilMode Stencil,
    IReadOnlyList<SpineMergeTarget> Merges,
    string BodyText,
    IReadOnlyList<Statement> Statements,
    int Line,
    string SourceLabel,
    int BodyLine = 0);

/// <summary>Plain Slang helper code (structs, functions, constants, imports) preserved verbatim.</summary>
public sealed record SpineHelper(string? Name, string Text, int Line, string SourceLabel);

/// <summary>
/// Pure typed Intermediate Representation of a compiled XSlang program for the 3-Doll Matryoshka Spine.
/// </summary>
/// <param name="Imports">XSlang modules pulled in with <c>use</c>.</param>
/// <param name="SlangImports">Pure Slang library modules pulled in with <c>import</c> (xanadu.math, …), hoisted to the top.</param>
public sealed record SpineIr(
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Imports,
    IReadOnlyList<string> SlangImports,
    IReadOnlyList<SpineComponent> Components,
    IReadOnlyList<SpineTag> Tags,
    IReadOnlyList<SpineInbox> Inboxes,
    IReadOnlyList<SpineOutbox> Outboxes,
    IReadOnlyList<SpineUniform> Uniforms,
    IReadOnlyList<SpineTexture> Textures,
    IReadOnlyList<SpineSurfacePool> SurfacePools,
    IReadOnlyList<SpineBufferPool> BufferPools,
    IReadOnlyList<SpineDoll1System> Doll1Systems,
    IReadOnlyList<SpineGeometrySystem> GeometrySystems,
    IReadOnlyList<SpineCornerSystem> CornerSystems,
    IReadOnlyList<SpineFragmentSystem> FragmentSystems,
    IReadOnlyList<SpineHelper> Helpers,
    int FrameArenaBytes = 16 * 1024 * 1024,
    int WorldEntities = SpineIr.DefaultWorldEntities,
    int CpuEntities = SpineIr.DefaultCpuEntities,
    IReadOnlyList<IReadOnlyDictionary<string, string>>? WorldCaps = null)
{
    /// <summary>Entity ids in the GPU world (the node table's rows; columns live in archetypes).</summary>
    public const int DefaultWorldEntities = 1 << 20;

    /// <summary>Ids below this are the CPU ECS's mirrored entities; GPU <c>spawn</c> starts here.</summary>
    public const int DefaultCpuEntities = 32768;

    /// <summary>Every system-local list, in system order.</summary>
    public IEnumerable<SpineLocalList> Lists => Doll1Systems.SelectMany(system => system.Lists);

    /// <summary>The typed event streams a program declares, in declaration order.</summary>
    public IReadOnlyList<SpineEvent> Events { get; init; } = [];

    /// <summary>The loops a guarded build watches, by site number (<see cref="SpineLoopGuards"/>); none without guards.</summary>
    public IReadOnlyList<SpineSite> LoopSites { get; init; } = [];

    /// <summary>The asserts an IDE build checks, by site number (<see cref="SpineAsserts"/>); none in a game's build.</summary>
    public IReadOnlyList<SpineSite> AssertSites { get; init; } = [];

    /// <summary>The indexes into pools and lists an IDE build checks, by site number (<see cref="SpineBounds"/>).</summary>
    public IReadOnlyList<SpineSite> BoundsSites { get; init; } = [];

    /// <summary>The files of the program's <c>sound</c>s (game paths), each at the number its name stands for.</summary>
    public IReadOnlyList<string> Sounds { get; init; } = [];
}

/// <summary>Result of front-end XSlang compilation into <see cref="SpineIr"/>.</summary>
public sealed record CompileResult(SpineIr? Ir, IReadOnlyList<XsError> Problems)
{
    public bool Success => Ir is not null && Problems.Count == 0;

    public static CompileResult Ok(SpineIr ir) => new(ir, []);
    public static CompileResult Fail(IEnumerable<XsError> problems) => new(null, [.. problems]);
}
