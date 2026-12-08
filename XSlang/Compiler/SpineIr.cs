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

/// <summary>One declared component in the GPU World ECS (flat SoA table indexed by Entity.id).</summary>
public sealed record SpineComponent(string Name, bool IsPublic, string BodyText, int Line, string SourceLabel);

/// <summary>One declared zero-size tag in the GPU World ECS (bit in entity presence mask).</summary>
public sealed record SpineTag(string Name, bool IsPublic, int Line, string SourceLabel);

/// <summary>One CPU-&gt;GPU typed inbox channel.</summary>
public sealed record SpineInbox(string Name, string Type, string? CapacityExpr);

/// <summary>One GPU-&gt;CPU typed outbox channel.</summary>
public sealed record SpineOutbox(string Name, string Type, string? CapacityExpr, bool HostSized);

/// <summary>One scalar uniform parameter.</summary>
public sealed record SpineUniform(string Name, string Type, string Attributes);

/// <summary>One bound texture resource.</summary>
public sealed record SpineTexture(string Name, bool Layers);

/// <summary>Pre-declared VRAM pool of Surface entities.</summary>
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
    bool Cached);

/// <summary>Pre-declared VRAM pool of Buffer entities.</summary>
public sealed record SpineBufferPool(
    string Name,
    int Count,
    string ElementType,
    PoolLife Life,
    bool History,
    bool Cached);

/// <summary>Stencil test/write mode for a Doll 3 fragment system (Docs/xslang/spine.md §7.2).</summary>
public enum SpineStencilMode { None, Volume, Equal, NotEqual, Clear }

/// <summary>One <c>merge expr into target [with blend mode];</c> found in a Doll 3 fragment system.</summary>
public sealed record SpineMergeTarget(string TargetExpr, MergeBlend Blend, int ColorSlot);

/// <summary>Doll 1 compute system: sim, UI layout/input, 3D transforms/culling, dynamic mesh deform, pixel ops.</summary>
public sealed record SpineDoll1System(
    string Name,
    bool IsPublic,
    Domain Domain,
    IReadOnlyList<string> After,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Writes,
    Repeat? Repeat,
    string? When,
    string? LaunchedBy,
    string BodyText,
    IReadOnlyList<Statement> Statements,
    int Line,
    string SourceLabel);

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
    string SourceLabel);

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
    string SourceLabel);

/// <summary>Plain Slang helper code (structs, functions, constants, imports) preserved verbatim.</summary>
public sealed record SpineHelper(string? Name, string Text, int Line, string SourceLabel);

/// <summary>
/// Pure typed Intermediate Representation of a compiled XSlang program for the 3-Doll Matryoshka Spine.
/// </summary>
public sealed record SpineIr(
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Imports,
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
    IReadOnlyList<SpineFragmentSystem> FragmentSystems,
    IReadOnlyList<SpineHelper> Helpers,
    int FrameArenaBytes = 16 * 1024 * 1024);

/// <summary>Result of front-end XSlang compilation into <see cref="SpineIr"/>.</summary>
public sealed record CompileResult(SpineIr? Ir, IReadOnlyList<XsError> Problems)
{
    public bool Success => Ir is not null && Problems.Count == 0;

    public static CompileResult Ok(SpineIr ir) => new(ir, []);
    public static CompileResult Fail(IEnumerable<XsError> problems) => new(null, [.. problems]);
}
