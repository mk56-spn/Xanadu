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

/// <summary>
/// One declared component in the GPU World ECS, and the module that declares it (null outside one). <see cref="Index"/>,
/// <see cref="IndexField"/> and <see cref="IndexValueType"/> say when it is indexed: by its field's value or by the entity
/// its field links to.
/// </summary>
public sealed record SpineComponent(string Name, bool IsPublic, string BodyText, int Line, string SourceLabel, string? Module = null,
    ComponentIndexKind Index = ComponentIndexKind.None, string? IndexField = null, string? IndexValueType = null, bool Saved = false, int BodyLine = 0)
{
    /// <summary>Kept in snapshots, but left out when two runs are compared (<c>[Uncompared]</c>).</summary>
    public bool Uncompared { get; init; }
}

/// <summary>
/// An index source: either an indexed/link component's column (<see cref="Component"/> and <see cref="Field"/> name it),
/// or rows of (key, source entity) another feature keeps (<see cref="Gather"/> is Slang statements run inside
/// <c>_spineIndexGather_&lt;Name&gt;(uint t)</c>, t the lane 0..255, pushing rows with
/// <c>_spineIndexPush_&lt;Name&gt;(uint key, uint sourceId)</c>; rows must come in ascending source id order). <see cref="Kind"/> is <see cref="ComponentIndexKind.Link"/>
/// for a key that is a target entity id (relations), or Value for a value field.
/// </summary>
public sealed record SpineIndexSource(string Name, ComponentIndexKind Kind, string ValueType, string? Component = null, string? Field = null, string? Gather = null, int Capacity = 0);

/// <summary>One declared zero-size tag in the GPU World ECS (bit in entity presence mask), and its module.</summary>
public sealed record SpineTag(string Name, bool IsPublic, int Line, string SourceLabel, string? Module = null, bool Saved = false);

/// <summary>
/// A prefab, or a singleton built as one, by its place among them all in tree order (from 1): the
/// <paramref name="Span"/> numbers from its own on are it and everything built on it. An archetype's key holds one number,
/// so a prefab takes none of a world's kinds.
/// </summary>
public sealed record SpinePrefab(string Name, int Line, string SourceLabel, string? Module, int Number, int Span)
{
    /// <summary>Whether <paramref name="other"/> is this prefab or is built on it.</summary>
    public bool Holds(SpinePrefab other) => other.Number >= Number && other.Number < Number + Span;
}

/// <summary>One declared typed event stream: its struct's fields, the most rows a frame (null for the default), and its module.</summary>
public sealed record SpineEvent(string Name, bool IsPublic, string BodyText, string? CapacityExpr, int Line, string SourceLabel, string? Module = null, int BodyLine = 0)
{
    /// <summary>The rows a frame an event holds without a capacity written (<c>event Hit { … }</c>).</summary>
    public const int DefaultCapacity = 4096;

    /// <summary>Whether a step's rows are only the steps' and the frame's only the frame's (<c>[EachClock]</c>, frame-lists.md §7.1).</summary>
    public bool EachClock { get; init; }

    /// <summary>A function of the thread its sort step also runs, once its rows are in order (an entity's events, <c>FrameEvents</c>); null for none.</summary>
    public string? Group { get; init; }
}

/// <summary>
/// One declared relation type (Friflo's <c>IRelation&lt;TKey&gt;</c>): its struct's fields, its key field and that field's
/// type (<c>Entity</c> for a link relation), the most rows the world holds (null for the default), and its module.
/// </summary>
public sealed record SpineRelation(string Name, bool IsPublic, string BodyText, string Key, string KeyType, string? CapacityExpr,
    int Line, string SourceLabel, string? Module = null, bool Saved = false, int BodyLine = 0)
{
    /// <summary>Keyed by an entity: a link relation (Friflo's <c>ILinkRelation</c>), dropped when its target is despawned.</summary>
    public bool IsLink => XSlang.RelationKeys.IsLink(KeyType);
}

/// <summary>One CPU-&gt;GPU typed inbox channel, and the file that declares it (empty when the compiler made it).</summary>
public sealed record SpineInbox(string Name, string Type, string? CapacityExpr)
{
    public string SourceLabel { get; init; } = "";
}

/// <summary>One GPU-&gt;CPU typed outbox channel, and the file that declares it (empty when the compiler made it).</summary>
public sealed record SpineOutbox(string Name, string Type, string? CapacityExpr, bool HostSized)
{
    /// <summary>Rows an outbox has that the host sizes.</summary>
    public const int DefaultRows = 1024;

    public string SourceLabel { get; init; } = "";

    public int Line { get; init; }
}

/// <summary>One scalar uniform parameter, and the file that declares it (empty when the compiler made it).</summary>
public sealed record SpineUniform(string Name, string Type, string Attributes)
{
    public string SourceLabel { get; init; } = "";
}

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
    IReadOnlyList<string>? After = null)
{
    /// <summary>The file that declares it.</summary>
    public string SourceLabel { get; init; } = "";
    /// <summary>Line in <see cref="SourceLabel"/>.</summary>
    public int Line { get; init; }
    /// <summary>Width expression when not a plain literal, resolved by <c>SpineConstants</c>.</summary>
    public string? WidthExpr { get; init; }
    /// <summary>Height expression when not a plain literal, resolved by <c>SpineConstants</c>.</summary>
    public string? HeightExpr { get; init; }
    /// <summary>Count expression when not a plain literal, resolved by <c>SpineConstants</c>.</summary>
    public string? CountExpr { get; init; }
    /// <summary>Mips expression when not a plain literal, resolved by <c>SpineConstants</c>.</summary>
    public string? MipsExpr { get; init; }
}

/// <summary>
/// <c>pool Buffer name[count] { type: T, rows: n[, file: "path" | bytes: "path"] }</c>: a kept storage buffer of
/// <c>count</c> slots of <c>n</c> rows of T, reached by its name (<c>name[i]</c> over every row, <c>name.slot(s)</c> for
/// one slot's rows). With <see cref="File"/>, the world fills it from that shader data file when it loads the plan, and
/// writes it back there when asked to save (Storage, <c>Assets/ShaderData/&lt;file&gt;.xsd</c>). With
/// <see cref="Asset"/> (a <c>uint</c> buffer only), it fills it with the raw bytes of that file under <c>Assets/</c>,
/// zero-padded to whole words, and never saves it.
/// </summary>
public sealed record SpineBufferPool(
    string Name, int Count, string ElementType, string Rows, string? File, string? Asset, int Line, string SourceLabel)
{
    /// <summary>Working memory: kept across frames, but not snapshotted, carried or shown (Docs/xslang/frame-lists.md §5.4).</summary>
    public bool Scratch { get; init; }
    /// <summary>Kept in snapshots, but left out when two runs are compared (<c>[Uncompared]</c>, Docs/xslang/frame-lists.md §7.1).</summary>
    public bool Uncompared { get; init; }
    /// <summary>For <c>pool List</c>, the companion <c>uint</c> buffer holding the live used row count per slot.</summary>
    public string? CountBuffer { get; init; }
    /// <summary>Count expression when not a plain literal, resolved by <c>SpineConstants</c>.</summary>
    public string? CountExpr { get; init; }
    /// <summary>Whether this pool is a <c>pool List</c> tracking its used row count.</summary>
    public bool IsList => CountBuffer is not null;
}

/// <summary>
/// A step of a frame list's beginning (Docs/xslang/frame-lists.md §7): part of the <c>Start</c> of <paramref name="Module"/>,
/// run on the first frame of a world that has not had that module; or, with none, what gives singletons their first
/// values, run on the first frame of any world made, carried in or put back, for what that world has not had.
/// </summary>
public sealed record SpineStart(string? Module);

/// <summary>Stencil test/write mode for a Doll 3 fragment system.</summary>
public enum SpineStencilMode { None, Volume, Equal, NotEqual, Clear }

/// <summary>One <c>merge expr into target [with blend mode];</c> found in a Doll 3 fragment system.</summary>
public sealed record SpineMergeTarget(string TargetExpr, MergeBlend Blend, int ColorSlot);

/// <summary><paramref name="Rows"/> rows for every <paramref name="Ids"/> entity ids the world has room for: it grows with them.</summary>
public readonly record struct SpineRowsPerIds(int Ids, int Rows)
{
    /// <summary>The rows a world of <paramref name="ids"/> takes.</summary>
    public int For(int ids) => checked((ids + Ids - 1) / Ids * Rows);
}

/// <summary>
/// <c>list T name[capacity];</c> written inside a system body: a GPU buffer the system owns, reached by its plain name
/// inside the system and as <c>system.name</c> from later ones (Docs/xslang/spine.md §8).
/// </summary>
public sealed record SpineLocalList(string System, string Name, string Type, string Capacity)
{
    /// <summary>The rows it takes for the world's ids beside its capacity; null for a list whose size isn't the world's.</summary>
    public SpineRowsPerIds? PerIds { get; init; }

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
    int BodyLine = 0)
{
    /// <summary>Its indirect dispatch is written into the args table by another generated step, not an args entry of its own.</summary>
    public bool Prewritten { get; init; }

    /// <summary>
    /// A frame list's branch it runs under (Docs/xslang/frame-lists.md §8.4), as a Slang bool over the frame's gate words;
    /// null when it always runs. Its args give 0 groups when it is false, and it keeps a batched system batched: the
    /// test steps of <see cref="GateTests"/> work its args out again once they have written their words.
    /// </summary>
    public string? Gate { get; init; }

    /// <summary>The tests whose words <see cref="Gate"/> reads, outermost first.</summary>
    public IReadOnlyList<int> GateTests { get; init; } = [];

    /// <summary>Set for a step that runs only as a world begins (§7).</summary>
    public SpineStart? Start { get; init; }

    /// <summary>
    /// A frame list's test step: it writes gate word <see cref="Test"/>, then works out again the args of every batched
    /// system whose <see cref="GateTests"/> hold it (<c>_spineGateArgs_k</c>, emitted into its entry). Null for any other.
    /// </summary>
    public int? Test { get; init; }

    /// <summary>
    /// The round its first one runs as (<c>_spineRound</c>): how a frame list's call hands over the number it passes, so
    /// that a <c>for</c>'s calls, alike but for it, share one shader.
    /// </summary>
    public uint FirstRound { get; init; }

    /// <summary>Whether it is of a <c>FixedStep</c> (Docs/xslang/frame-lists.md §7.1): the runner goes round all such steps once for each step it records.</summary>
    public bool InStep { get; init; }

    /// <summary>A frame list's call path (e.g. <c>Frame/UpdatePlay/JudgePresses</c>, <c>Frame/if@12</c>); null for old-syntax systems.</summary>
    public string? Path { get; init; }

    /// <summary>The events it reads without running over them: an entity's (Docs/xslang/frame-lists.md §5.1).</summary>
    public IReadOnlyList<string> EventsRead { get; init; } = [];

    /// <summary>The events the helpers it calls send: its body doesn't say them.</summary>
    public IReadOnlyList<string> EventsSent { get; init; } = [];

    /// <summary>Whether it reads an event's stream, so runs after its last sender and its sort.</summary>
    public bool Consumes(string e) => Domain is EventDomain domain && domain.Type == e || EventsRead.Contains(e);
}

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
/// <param name="Records">It holds recording statements (<c>spawn</c>, <c>add … to …</c>, <c>emit</c>, …), lowered as a system's are.</param>
public sealed record SpineHelper(string? Name, string Text, int Line, string SourceLabel, bool Records = false);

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

    /// <summary>The prefabs and the singletons built as one, by number.</summary>
    public IReadOnlyList<SpinePrefab> Prefabs { get; init; } = [];

    /// <summary>A prefab's own name and its bases'; any other name alone.</summary>
    public IEnumerable<string> WithBases(string name) => Prefabs.FirstOrDefault(p => p.Name == name) is { } made
        ? Prefabs.Where(p => p.Holds(made)).Select(p => p.Name)
        : [name];

    /// <summary>The relation types a program declares, in declaration order.</summary>
    public IReadOnlyList<SpineRelation> Relations { get; init; } = [];
    /// <summary>Extra index sources another feature provides (a link relation's rows); none by default.</summary>
    public IReadOnlyList<SpineIndexSource> IndexSources { get; init; } = [];

    /// <summary>A frame-list program's steps in the order they run, each <c>Start</c>'s and then the frame's (Docs/xslang/frame-lists.md §8); null for the old syntax.</summary>
    public IReadOnlyList<string>? Row { get; init; }

    /// <summary>How many steps a second its <c>FixedStep</c> takes (Docs/xslang/frame-lists.md §7.1); 0 without one.</summary>
    public int StepRate { get; init; }

    /// <summary>The indexed and link components (and extra sources) some system reads an index of, in declaration order; set by <c>SpineIndex.Prepare</c>.</summary>
    public IReadOnlyList<SpineIndexSource> Indexes { get; init; } = [];

    /// <summary>The loops a guarded build watches, by site number (<see cref="SpineLoopGuards"/>); none without guards.</summary>
    public IReadOnlyList<SpineSite> LoopSites { get; init; } = [];

    /// <summary>The asserts an IDE build checks, by site number (<see cref="SpineAsserts"/>); none in a game's build.</summary>
    public IReadOnlyList<SpineSite> AssertSites { get; init; } = [];

    /// <summary>The indexes into pools and lists an IDE build checks, by site number (<see cref="SpineBounds"/>).</summary>
    public IReadOnlyList<SpineSite> BoundsSites { get; init; } = [];

    /// <summary>The files of the program's <c>sound</c>s (game paths), each at the number its name stands for.</summary>
    public IReadOnlyList<string> Sounds { get; init; } = [];

    /// <summary>For a packaged program, each emitted Slang name's readable declaration: what the CPU and IDE show.</summary>
    public IReadOnlyDictionary<string, PackageNameRef> Names { get; init; } = new Dictionary<string, PackageNameRef>();

    /// <summary>The declared scene files (<c>scene Name = "path";</c>), in program order: a declaration's name is its index here.</summary>
    public IReadOnlyList<string> Scenes { get; init; } = [];
}

/// <summary>Result of front-end XSlang compilation into <see cref="SpineIr"/>.</summary>
public sealed record CompileResult(SpineIr? Ir, IReadOnlyList<XsError> Problems)
{
    public IReadOnlyList<XsError> Warnings { get; init; } = [];

    public bool Success => Ir is not null && Problems.Count == 0;

    public static CompileResult Ok(SpineIr ir) => new(ir, []);
    public static CompileResult Fail(IEnumerable<XsError> problems) => new(null, [.. problems]);
}
