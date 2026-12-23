namespace XSlang;

/// <summary>A run of a file's text, by offsets: what an item covers, or a part of one.</summary>
public readonly record struct Span(int Start, int End)
{
    /// <summary>The text it covers in <paramref name="text"/>.</summary>
    public string Of(string text) => text[Start..End];
}

/// <summary>A program: every file of a stack, parsed, in the order given.</summary>
public sealed record XsProgram(IReadOnlyList<XsFile> Files)
{
    /// <summary>Every item of every file, in order.</summary>
    public IEnumerable<Item> Items => Files.SelectMany(file => file.Items);

    /// <summary>The declaration of a list, image, resource or query by that name; null when there is none.</summary>
    public Declaration? Declared(string name) => Items.OfType<Declaration>().FirstOrDefault(declared => declared.Name == name);

    /// <summary>The systems, in the order written.</summary>
    public IEnumerable<SystemItem> Systems => Items.OfType<SystemItem>();
}

/// <summary>One file: its label (what errors carry), its text, its tokens and what it holds.</summary>
public sealed record XsFile(string Label, string Text, IReadOnlyList<Token> Tokens, IReadOnlyList<Item> Items);

/// <summary>Something at a file's top level, and the text it covers (<see cref="At"/>) and the line it starts on.</summary>
public abstract record Item(Span At, int Line)
{
    /// <summary>The attributes written before it (<c>[Cached]</c>), as written; which it may take is a lint rule's.</summary>
    public IReadOnlyList<XsAttribute> AttributeList { get; init; } = [];

    /// <summary>Whether <c>public</c> is written before it: visible to other packages (see <c>Packages.md</c>).</summary>
    public bool Exported { get; init; }
}

/// <summary>Plain Slang: imports, structs, functions, constants, extensions. Passed to Slang whole.</summary>
/// <param name="Name">The function's or struct's name, when it is one; what a system reaches through it.</param>
public sealed record SlangItem(Span At, int Line, string? Name) : Item(At, Line);

/// <summary>Syntax the parser flattened away (the braces and headers of a scoped <c>when</c>/<c>else</c> block): blanked so lines stay put.</summary>
public sealed record BlankItem(Span At, int Line) : Item(At, Line);

/// <summary>Something a stack keeps on the GPU, reached by its name: a list, an image, a resource or a query.</summary>
public abstract record Declaration(Span At, int Line, string Type, string Name) : Item(At, Line);

/// <summary>
/// <c>[Kept | Shared | Host | Cached] list T name[n];</c>: <see cref="Size"/> rows of T; <c>[Host] list T name[];</c> as many
/// as the host says each frame (with <c>[Host]</c>, the host writes rows too).
/// </summary>
/// <param name="Size">The rows; null when the host sizes it.</param>
/// <param name="Shared"><c>[Shared]</c>: the frame's, one list for every stack that declares it.</param>
/// <param name="Host">The host may write rows into it too (<c>[Host]</c>), as the systems do.</param>
/// <param name="Cached">Written once, and again only when what its writers read changes (<c>[Cached]</c>).</param>
/// <param name="History"><c>[History(other)] list T name;</c>: what <c>other</c> held last frame, its size; null otherwise.</param>
public sealed record ListItem(Span At, int Line, string Type, string Name, string? Size, bool Kept, bool Shared = false, bool Host = false, bool Cached = false,
    string? History = null)
    : Declaration(At, Line, Type, Name);

/// <summary>
/// <c>inbox T name[n];</c> (or <c>inbox T name;</c>, sized by the host): rows the CPU hands in each frame, read by the
/// systems that say <c>reads name</c>; nothing on the GPU writes them (README §6).
/// </summary>
/// <param name="Size">The most rows; null when the host sizes it.</param>
public sealed record InboxItem(Span At, int Line, string Type, string Name, string? Size) : Declaration(At, Line, Type, Name);

/// <summary>
/// <c>outbox T name[n];</c>: rows the GPU writes for the host, which reads them back each frame, a few frames late
/// (README §6). <c>outbox T name;</c> is one row, read and written by its plain name like a resource; <c>outbox T name[];</c>
/// is <paramref name="HostSized"/>: the host sets how many rows it has.
/// </summary>
/// <param name="Size">The rows; null for one row by its plain name.</param>
/// <param name="Shared"><c>[Shared]</c>: the frame's, one for every stack that declares it (sized only).</param>
public sealed record OutboxItem(Span At, int Line, string Type, string Name, string? Size, bool HostSized = false, bool Shared = false) : Declaration(At, Line, Type, Name);

/// <summary>How long an image's pixels last.</summary>
public enum ImageLife
{
    /// <summary>One frame: written, read, gone.</summary>
    Frame,

    /// <summary><c>[Kept]</c>: from frame to frame.</summary>
    Kept,

    /// <summary><c>[Cached]</c>: written once, and again only when what its writers read changes.</summary>
    Cached,

    /// <summary><c>[Shared]</c>: the frame's, the screen's size, one for every stack that declares it, cleared each frame.</summary>
    Shared,
}

/// <summary><c>[Cached | Kept | Shared | View] [Precise | Compact | Depth] [Scale(s)] [Clear(v)] [History(other)] image T name[[w, h]];</c>.</summary>
/// <param name="Previous">For a history image, the image whose last frame it holds; null otherwise.</param>
/// <param name="View"><c>[View]</c>: the canvas drawn again before the stack runs, from the subtree its material names.</param>
/// <param name="Scale"><c>[Scale(s)]</c>: the box's size times s, rounded up; null for the box's own.</param>
/// <param name="Width">With <see cref="Height"/>, <c>[w, h]</c>: a fixed size in texels; null for the box's.</param>
/// <param name="Clear"><c>[Clear(v)]</c>: what each texel starts as, every channel; null for 0 (1 for a depth).</param>
/// <param name="Depth"><c>[Depth]</c>: a hardware depth (32-bit float), the depth draws that name it test against.</param>
public sealed record ImageItem(Span At, int Line, string Type, string Name, ImageLife Life, string? Previous, bool View = false,
    string? Scale = null, string? Width = null, string? Height = null, string? Clear = null, string? Texel = null, bool Depth = false)
    : Declaration(At, Line, Type, Name);

/// <summary><c>[Shared] resource T name;</c>: one row, kept, read by its plain name.</summary>
public sealed record ResourceItem(Span At, int Line, string Type, string Name, bool Shared = false) : Declaration(At, Line, Type, Name);

/// <summary><c>query name = entity with A, B max n;</c>: the world's rows with those components, listed.</summary>
public sealed record QueryItem(Span At, int Line, string Name, IReadOnlyList<string> With, string Most) : Declaration(At, Line, "Entity", Name);

/// <summary><c>module name;</c>: names the XSlang module defined by this file.</summary>
public sealed record ModuleItem(Span At, int Line, string Name) : Item(At, Line);

/// <summary><c>use name [as alias];</c>: imports a live XSlang module (its public names, or only as <c>alias.Name</c>).</summary>
public sealed record ImportItem(Span At, int Line, string Module, string? Alias = null) : Item(At, Line);

/// <summary>What kind of pooled GPU resource a <see cref="PoolItem"/> declares.</summary>
public enum PoolKind { Surface, Buffer, List }

/// <summary><c>pool Surface|Buffer|List name[count] { key: value, … };</c>: pre-declared VRAM pool.</summary>
public sealed record PoolItem(Span At, int Line, PoolKind Kind, string Name, string Count, IReadOnlyDictionary<string, string> Options)
    : Declaration(At, Line, Kind == PoolKind.Surface ? "Surface" : Kind == PoolKind.List ? "List" : "Buffer", Name);

/// <summary>
/// <c>world { key: value, … }</c>: caps of the plan's GPU world, each a whole-number
/// constant expression. Every module may declare some; the plan takes the largest of each, else the default.
/// </summary>
public sealed record WorldItem(Span At, int Line, IReadOnlyDictionary<string, string> Caps) : Item(At, Line)
{
    public static readonly string[] Keys = ["pool", "commands", "values", "archetypes"];
}

/// <summary>How a component is indexed: not at all, by the value of its one field, or by the entity its one field links to.</summary>
public enum ComponentIndexKind
{
    None,
    Value,
    Link,
}

/// <summary>
/// <c>[public] component Name { fields and methods }</c> (or <c>indexed component</c> / <c>link component</c>: a world kind
/// whose one field is its indexed value or linked entity); <see cref="Body"/> is inside the braces.
/// </summary>
public sealed record ComponentItem(Span At, int Line, string Name, Span Body, bool IsPublic = false,
    ComponentIndexKind Index = ComponentIndexKind.None) : Item(At, Line);

/// <summary>
/// <c>[public] event Name[capacity] { fields }</c>: a typed stream of rows one frame long; <see cref="Body"/> is inside
/// the braces, and <see cref="Capacity"/> the most rows a frame (null for the default).
/// </summary>
public sealed record EventItem(Span At, int Line, string Name, Span Body, bool IsPublic = false, string? Capacity = null) : Item(At, Line);

/// <summary>
/// <c>[public] relation Name[capacity] by key { fields }</c>: a component an entity carries any number of, one per value of
/// its <see cref="Key"/> field (Friflo's <c>IRelation&lt;TKey&gt;</c>; an <c>Entity</c> key makes it a link relation,
/// <c>ILinkRelation</c>). <see cref="Body"/> is inside the braces, <see cref="Capacity"/> the most rows the world holds
/// (null for the default).
/// </summary>
public sealed record RelationItem(Span At, int Line, string Name, string Key, Span Body, bool IsPublic = false, string? Capacity = null) : Item(At, Line);

/// <summary>
/// <c>[attributes] uniform T name;</c>: a value the material sets, starting at its <c>[Default(…)]</c> (the type's zero
/// without one). <see cref="Attributes"/> are plain Slang attributes written before it (<c>[Options(…)]</c>), as written.
/// </summary>
public sealed record UniformItem(Span At, int Line, string Attributes, string Type, string Name) : Item(At, Line);

/// <summary>
/// <c>texture name;</c>: a picture the host binds (a material's texture, or what a hosted stack is handed), sampled with
/// <c>name.Sample(uv)</c>; <c>[Layers] texture name;</c> is a stack of pictures, sampled at <c>float3(uv, layer)</c>.
/// </summary>
public sealed record TextureItem(Span At, int Line, string Name, bool Layers) : Item(At, Line);

/// <summary><c>[public] tag Name;</c>. A prefab's own tag has <paramref name="Prefab"/>, the prefabs it is built on counting itself; 0 for a plain tag.</summary>
public sealed record TagItem(Span At, int Line, string Name, bool IsPublic = false, int Prefab = 0) : Item(At, Line);

/// <summary><c>sound SoundHit = "Assets/Audio/Gameplay/hit.flac";</c>: a sound the host plays when a system asks for it by that name.</summary>
public sealed record SoundItem(Span At, int Line, string Name, string File) : Item(At, Line);

/// <summary>
/// <c>scene Level = "learn/scene";</c>: a scene file (<c>Assets/Scenes/&lt;path&gt;.xscene</c>) a stack names; its name
/// is its index in the plan's scene list, which <c>sceneSave</c>, <c>sceneLoad</c> and <c>sceneInstance</c> take. The
/// first declaration is the stack's own scene file (loaded when it starts, written by SAVE SCENE).
/// </summary>
public sealed record SceneItem(Span At, int Line, string Name, string File) : Item(At, Line);

/// <summary><c>string Story = "first " "second\n";</c>: text as UTF-8 bytes, lowered to a packed <c>uint</c> array and its length.</summary>
public sealed record StringItem(Span At, int Line, string Name, byte[] Bytes) : Item(At, Line);

/// <summary><c>name(arguments) [after a, b] [when v];</c> at the top level: a library system used with these arguments (<c>present(shown);</c>).</summary>
public sealed record UseItem(Span At, int Line, string Name, IReadOnlyList<string> Arguments, string? When = null, IReadOnlyList<string>? After = null) : Item(At, Line)
{
    /// <summary>A block's library pass run (<c>field.spread(fade, spread);</c>): the block, and what it does; null for present.</summary>
    public (string Block, string Verb)? OnBlock => Name.IndexOf('.') is var dot and > 0 ? (Name[..dot], Name[(dot + 1)..]) : null;
}

/// <summary>How a system's row reaches a column: <c>in</c> reads it, <c>out</c> writes it, <c>inout</c> both.</summary>
public enum Access
{
    In,
    Out,
    InOut,
}

/// <summary>One column a system's row hands it: <c>inout Spark s</c>.</summary>
public sealed record Column(Access Access, string Type, string Name);

/// <summary>What a system runs over.</summary>
public abstract record Domain;

/// <summary><c>once</c>: one thread.</summary>
public sealed record OnceDomain : Domain;

/// <summary><c>each i &lt; count [max most]</c>: a thread per number below <see cref="Count"/>.</summary>
/// <param name="Most">The bound when <see cref="Count"/> is read on the GPU; null when the count is the bound.</param>
/// <param name="Groups">
/// <c>each i in count groups of k</c>: <see cref="Count"/> is how many groups of <see cref="Group"/> threads run, every
/// thread of each (a list's first row when the GPU counts them: the dispatch is indirect); i is still the thread's number.
/// </param>
public sealed record IndexDomain(string Index, string Count, string? Most, string? Group = null, bool Groups = false) : Domain;

/// <summary><c>each i given by host</c>: a draw's copies, as many as the host says each time it draws (its jobs); i is the copy.</summary>
public sealed record HostCopiesDomain(string Index) : Domain;

/// <summary><c>where Name == value</c> (exact) or <c>where Name between min and max</c> (range) over an indexed component.</summary>
public sealed record ValueFilter(string Name, string? Value, string? Min = null, string? Max = null)
{
    /// <summary>Whether it is a range (<c>between min and max</c>) rather than one value.</summary>
    public bool IsRange => Min is not null;
}

/// <summary><c>each entity e (columns) with … without … [where filter] [from query]</c>.</summary>
public sealed record EntityDomain(string Entity, IReadOnlyList<Column> Columns, IReadOnlyList<string> With, IReadOnlyList<string> Without,
    string? Query, ValueFilter? Where = null) : Domain;

/// <summary><c>each row k (columns) in list</c>: a thread per row of a list, <see cref="Row"/> its number.</summary>
public sealed record RowDomain(string Row, IReadOnlyList<Column> Columns, string List) : Domain;

/// <summary><c>each event h of Event</c>: a thread per event emitted this frame, <see cref="Row"/> the event's row (read-only).</summary>
public sealed record EventDomain(string Row, string Type) : Domain;

/// <summary>
/// <c>each event h of Spawned</c>, <c>of Despawned</c>, <c>of Added&lt;Health&gt;</c>, <c>of Removed&lt;Health&gt;</c>,
/// <c>of TagAdded&lt;Frozen&gt;</c> or <c>of TagRemoved&lt;Frozen&gt;</c>: a thread per structural change of that kind
/// raised by this frame's command playbacks; <see cref="Row"/> is the event's row (read-only).
/// </summary>
public sealed record ChangeEventDomain(string Row, ChangeEventKind Kind, string? Subject = null) : Domain;

/// <summary>
/// <c>each relation r of Relation [of entity e]</c>: a thread per relation row the world holds (Friflo's
/// <c>QueryRelation</c>), <see cref="Row"/> the row (written back but for its key), <see cref="Owner"/> the entity carrying it.
/// </summary>
public sealed record RelationDomain(string Row, string Type, string? Owner) : Domain;

/// <summary><c>each pixel px in image</c>: a thread per pixel of the image.</summary>
public sealed record PixelDomain(string Pixel, string Image) : Domain;

/// <summary><c>groups count of size</c>: workgroup-cooperative Doll 1 compute dispatch.</summary>
public sealed record GroupsDomain(string Count, string GroupSize) : Domain;

/// <summary>
/// <c>each fragment px of entity e (columns) [with …] [without …] [into pool]</c>: decoupled Doll 3 fragment system.
/// Without <c>into</c> it draws an entity into the surface its <c>Target</c> names; with it, into every surface of the
/// pool, each entity that wears its columns and tags (a shadow caster drawn from the sun as well as the eye).
/// </summary>
public sealed record FragmentDomain(string Pixel, string Entity, IReadOnlyList<Column> Columns, IReadOnlyList<string> With,
    IReadOnlyList<string> Without, string? Into = null) : Domain;

/// <summary>
/// <c>each meshlet m (n corners, t triangles) [of entity e (columns) [with T…] [parts p]] [emits Varying]</c> or
/// <c>each meshlet m (Shape)</c>: a workgroup that writes corners and triangles for the rasterizer. An entity it draws
/// wears every column and every <c>with</c> tag (a shape's kind is a tag). <c>parts p</c> is how
/// many meshlets an entity takes, an expression over its columns worked out on the GPU by draw prep (1 without);
/// the body reads which with <c>m.part</c> and its thread with <c>m.thread</c>.
/// </summary>
public sealed record MeshletDomain(string Part, string? Corners, string? Triangles, string? Shape, string? Counts = null,
    string? Entity = null, IReadOnlyList<Column>? Columns = null, string? Emits = null, string? Parts = null,
    IReadOnlyList<string>? With = null) : Domain;

/// <summary>
/// <c>each point v of grid (across, down) of entity e (columns) [with T…]</c>: a shape one point at a time (spine.md
/// §9.3 item 3, level 2). The body places point <c>v</c> (at <c>v.uv</c>, 0..1 both ways) with <c>v.place(p)</c>, in the
/// shape's own space; the compiler makes it a meshlet system (<c>SpineGrids</c>) that cuts the grid into tiles, places
/// it by the entity's <c>Transform</c> and works out normals.
/// </summary>
public sealed record PointGridDomain(string Point, string Across, string Down, string Entity, IReadOnlyList<Column> Columns,
    IReadOnlyList<string> With) : Domain;

/// <summary>
/// <c>each corner c &lt; n of T p of entity e (columns)</c>: a Doll 2 vertex system. The entity's <c>DynamicMesh</c>
/// holds its primitives (rows of <c>T</c> in the frame arena); each primitive is an instance of <c>n</c> corners and
/// <c>c</c> places one of them.
/// </summary>
public sealed record CornerDomain(string Corner, string Count, string? PrimitiveType, string? Primitive, string Entity, IReadOnlyList<Column> Columns,
    IReadOnlyList<string>? With = null) : Domain;

/// <summary>What starts the copies of a mesh draw: a grid over the item (<see cref="Launch"/>) or a list's or block's rows (<see cref="RowLaunch"/>).</summary>
public abstract record Launcher;

/// <summary>
/// <c>launch grid(w, h) [cell c] [count f(c)]</c>: the launcher starts a copy of a mesh draw for each cell of a grid over
/// the item, <see cref="Cell"/> naming it when given; <see cref="Count"/>, when given, is how many workgroups each cell launches
/// (a task stage), 0 dropping the cell.
/// </summary>
public sealed record Launch(string Width, string Height, string? Cell, string? Count) : Launcher;

/// <summary>
/// <c>launch [row r] in rows</c>: a copy of a mesh draw for each row of a list or block, as many as it holds (a block's
/// count is the GPU's: the copies are indirect); <see cref="Row"/>, when given, is the copy's row, <c>rows[copy]</c>.
/// </summary>
public sealed record RowLaunch(string? Row, string Rows) : Launcher;

/// <summary>A statement the compiler owns, found in a body by its tokens: where it is and what kind.</summary>
public sealed record Statement(StatementKind Kind, Span At, int Line);

/// <summary>The statements a body may hold that are XSlang's, not Slang's.</summary>
public enum StatementKind
{
    Spawn,
    Add,
    Remove,
    Despawn,
    IsNone,
    Raster,
    Fragment,
    Merge,
    Emit,
}

/// <summary>
/// <c>system name [of Group] [after a, b] [repeat r &lt; n] [when v] (once | each …) [in …] [out …] { body }</c>.
/// <see cref="Reads"/> and <see cref="Writes"/> are what its header says (<c>in</c>, <c>out</c>); the rest of its access the
/// back end reads from the compiled code.
/// <see cref="Body"/> is inside the braces; <see cref="Statements"/> are XSlang's statements found in it.
/// </summary>
/// <param name="Launch">For a mesh draw, the grid or rows its copies are launched over; null for one copy and for other systems.</param>
/// <param name="Repeat">Run that many times in a row, the body seeing its round; null to run once a frame.</param>
/// <param name="When">A value read on the CPU: the system runs only when it isn't 0; null to always run.</param>
/// <param name="LaunchedBy">A block of commands another system fills: the GPU picks whether, and over how much, this runs.</param>
public sealed record SystemItem(Span At, int Line, string Name, string? Group, IReadOnlyList<string> After, Domain Domain,
    IReadOnlyList<string> Reads, IReadOnlyList<string> Writes, Span Body, IReadOnlyList<Statement> Statements, Launcher? Launch = null,
    Repeat? Repeat = null, string? When = null, string? LaunchedBy = null) : Item(At, Line)
{
    /// <summary><c>[OrderDepth]</c> on a draw: each corner's depth is its z in the slice, kept exactly (early depth).</summary>
    public bool OrderDepth { get; init; }

    /// <summary>Names the body indexes beyond the program's buffers, with their row counts: what an IDE build also checks.</summary>
    public IReadOnlyDictionary<string, string>? Checked { get; init; }

    /// <summary><c>[Opaque]</c> on a draw into the frame: it writes depth, overwrites and never discards.</summary>
    public bool Opaque { get; init; }

    /// <summary><c>reads backdrop</c> on a Doll 3 fragment system: triggers a Pass Epoch backdrop mip snapshot.</summary>
    public bool ReadsBackdrop { get; init; }

    /// <summary><c>public</c> visibility on a module system.</summary>
    public bool IsPublic { get; init; }

    /// <summary><c>[Stencil(Volume | Equal | NotEqual | Clear)]</c> on a Doll 3 fragment system.</summary>
    public string? Stencil { get; init; }

    /// <summary>
    /// <c>[Fitted(float2(w, h))]</c>, written by a fixture's <c>draw.screen = …;</c>: the draw places its corners in a screen
    /// that size, in pixels, fitted onto the item it previews on; its fragment sees its pixel in that screen. Null without.
    /// </summary>
    public string? Fitted { get; init; }

    /// <summary>Whether its body draws: it holds a <c>raster</c>.</summary>
    public bool Draws => Statements.Any(statement => statement.Kind == StatementKind.Raster);

    /// <summary>What it writes by its domain: the list its rows are, or the image its pixels are; null for the others, and for a draw.</summary>
    public string? Own => Draws ? null : Domain switch
    {
        RowDomain rows => rows.List,
        PixelDomain pixels => pixels.Image,
        _ => null,
    };

    /// <summary>What it reads by its domain: the list a draw's copies are; null for the others.</summary>
    public string? Drawn => Draws && Domain is RowDomain rows ? rows.List : null;
}

/// <summary><c>repeat r &lt; n</c>: rounds 0 to n - 1, one after the other, the round named <see cref="Round"/>.</summary>
public sealed record Repeat(string Round, string Count);

/// <summary>
/// <c>[Cached | Shared] block T name[a, b];</c>: storage a library makes (<c>[Cached] block Meshes pool[PAGES];</c>): the
/// library's type gives its lists and methods, the declaration its sizes and life.
/// </summary>
public sealed record BlockItem(Span At, int Line, string Type, string Name, IReadOnlyList<string> Sizes, bool Cached, bool Shared)
    : Declaration(At, Line, Type, Name);
