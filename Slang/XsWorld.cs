using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// The GPU world of an XSlang program (grammar.md §2, §3, §5; Docs/xslang/migration.md §8, phase 6 pulled forward):
/// components and tags as world kinds, queries as the world's listed entities, systems over entities, the statements
/// that change the world, and the groups those systems run in. Plain Slang out, and the plan's parts typed: the world
/// and the queries as library blocks (<see cref="BuildBlocks.Lay"/>), each group's end as calls of the world's library
/// passes on that block (<see cref="BuildBlockCall"/>). The world's own passes stay library code in <c>xanadu.world</c>.
/// </summary>
internal sealed class XsWorld(XsProgram program, string owner)
{
    /// <summary>The block the world is, and its name in every stack.</summary>
    private const string Block = "world";

    private readonly List<(QueryItem Query, int Start, int End)> _queries = [];
    private readonly List<WorldSystem> _systems = [];
    private readonly HashSet<string> _libComponents = StackLibrary.AllComponents();
    private readonly HashSet<string> _libTags = StackLibrary.AllTags();
    private (int Start, int End) _world;

    /// <summary>Whether the program has a world: a component, tag or query, a world system, or a <c>[UsesWorld]</c> block.</summary>
    public bool Any { get; } = program.Items.Any(item => item is ComponentItem or TagItem or QueryItem)
        || program.Systems.Any(system => system.Group is not null || system.Domain is EntityDomain && !system.Draws)
        || program.Items.OfType<BlockItem>().Any(b =>
            StackLibrary.Block(b.Type.IndexOf('<') is var lt and > 0 ? b.Type[..lt].Trim() : b.Type) is { UsesWorld: true });

    /// <summary>The components, by name.</summary>
    public string[] Components { get; } = [.. program.Items.OfType<ComponentItem>().Select(component => component.Name)];

    /// <summary>The tags, by name.</summary>
    public string[] Tags { get; } = [.. program.Items.OfType<TagItem>().Select(tag => tag.Name)];

    private bool HasComponent(string kind) => Components.Contains(kind) || _libComponents.Contains(kind);

    private bool HasTag(string kind) => Tags.Contains(kind) || _libTags.Contains(kind);

    /// <summary>Whether the program lists entities: its groups end by listing them again.</summary>
    public bool Queried => _queries.Count > 0;

    /// <summary><c>[indexed|link] component Name { … }</c> as the struct it is, lines kept.</summary>
    public static string Component(XsFile file, ComponentItem component)
    {
        string written = component.At.Of(file.Text);
        int at = written.IndexOf("component", StringComparison.Ordinal);
        string made = "struct" + written[(at + "component".Length)..];
        return made.TrimEnd().EndsWith(';') ? made : made + ";";
    }

    /// <summary><c>tag Name;</c> as an empty struct.</summary>
    public static string Tag(TagItem tag) => $"struct {tag.Name} {{}};";

    /// <summary>A query's declaration, kept as room the plan's rewrite declares its list in.</summary>
    public string Query(XsFile file, QueryItem query, int start)
    {
        foreach (string kind in query.With.Where(kind => !HasComponent(kind) && !HasTag(kind)))
            throw new XsError(file.Label, query.Line, $"{query.Name} lists entities with {kind}, which is no component or tag of the stack");
        string room = new([.. query.At.Of(file.Text).Select(c => c == '\n' ? '\n' : ' ')]);
        _queries.Add((query, start, start + room.Length));
        return room;
    }

    /// <summary>
    /// A system over the world's entities as the function its pass calls, every line where it was: its body takes the
    /// entity and the columns it names. The pass itself goes in the generated tail (<see cref="Tail"/>).
    /// </summary>
    public string Entities(XsFile file, SystemItem system, EntityDomain entities, int start, out BuildPass pass)
    {
        if (system.Group is null)
            throw new XsError(file.Label, system.Line, $"{system.Name} runs over the world's entities, so it says its group: system {system.Name} of Sim each entity …");
        if (entities.Query is not null)
            throw new XsError(file.Label, system.Line, $"{system.Name} runs over the world's rows; in {entities.Query} is for a draw over a query");
        foreach (string kind in entities.Columns.Select(column => column.Type).Where(kind => !HasComponent(kind)))
            throw new XsError(file.Label, system.Line, $"{system.Name} takes a {kind}, which is no component: component {kind} {{ … }}");
        foreach (string kind in entities.With.Concat(entities.Without).Where(kind => !HasComponent(kind) && !HasTag(kind)))
            throw new XsError(file.Label, system.Line, $"{system.Name} filters on {kind}, which is no component or tag");
        if (entities.Columns.Count == 0 && entities.With.Count == 0)
            throw new XsError(file.Label, system.Line, $"{system.Name} names no component or tag, so it would run on every entity: take a column, or with T");

        WorldParam[] parameters = [new WorldParam(WorldMode.Entity, "Entity", entities.Entity),
            .. entities.Columns.Select(column => new WorldParam(column.Access switch
            {
                Access.Out => WorldMode.Out,
                Access.InOut => WorldMode.InOut,
                _ => WorldMode.In,
            }, column.Type, column.Name))];
        var made = new WorldSystem(system.Name, start, system.Group, parameters, [.. entities.With], [.. entities.Without]);
        _systems.Add(made);
        pass = Over(system.Name, start);
        string columns = string.Join(", ", entities.Columns.Select(column => $"{column.Access.ToString().ToLowerInvariant()} {column.Type} {column.Name}"));
        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        return new StringBuilder($"void {made.BodyName}(Entity {entities.Entity}{(columns.Length > 0 ? ", " + columns : "")})")
            .Append(Emit.Blank(header)).Append('{').Append(Body(file, system)).Append('}').ToString();
    }

    /// <summary>A pass of a thread for each of the world's rows.</summary>
    private static BuildPass Over(string name, int start) =>
        new(name, BuildPasses.PassThreads, BuildPasses.ParseAt(Block, start), null, [], start, start) { OverName = Block };

    /// <summary>
    /// After the last file: the world's room, its kinds' numbers, the queries' fills and the systems' passes, as a
    /// generated tail. The passes it makes are added to <paramref name="passes"/>.
    /// </summary>
    public void Tail(StringBuilder text, List<BuildPass> passes)
    {
        text.Append($"\n#line 1 \"{BuildWorld.Label}\"\n");
        int start = text.Length;
        text.Append("/* the world */");
        _world = (start, text.Length);
        text.Append('\n').Append(BuildWorld.Kinds(Components, Tags, owner));
        if (Queried)
        {
            (string cleared, string gathered) = BuildQueries.Fills([.. _queries.Select(entry => (entry.Query.Name, entry.Query.With.ToArray(), System.Array.Empty<string>()))]);
            int at = text.Length;
            text.Append(cleared).Append(gathered);
            passes.Add(new BuildPass(BuildQueries.Cleared, 1, BuildPasses.ParseAt("1", at), null, [], at, at));
            passes.Add(Over(BuildQueries.Gathered, at));
        }

        foreach (WorldSystem system in _systems)
            text.Append(system.Wrapper());
    }

    /// <summary>The world and the queries as the plan's blocks; their lists are added to <paramref name="buffers"/>.</summary>
    public List<BuildBundle> Bundles(List<BuildBuffer> buffers, BuildConstants constants)
    {
        BlockType world = StackLibrary.Block("World") ?? throw new XsError("", 0, "the world needs xanadu.world's World block");
        BlockType gathered = StackLibrary.Block("Gathered") ?? throw new XsError("", 0, "a query needs xanadu.store's Gathered block");
        List<BuildBundle> made = [BuildBlocks.Lay(world, Block, null, [BuildWorld.Size], false, _world.Start, _world.End, buffers, shared: true) with { Type = "EcsWorld" }];
        foreach ((QueryItem query, int start, int end) in _queries)
        {
            BuildValue size = BuildPasses.Evaluate(BuildPasses.ParseAt(query.Most, start), start, constants.Of);
            if (!size.Whole || size.Long < 1)
                throw new XsError(Label(query), query.Line, $"a query lists a whole number of entities, at least 1 ({query.Name} has {size})");
            made.Add(BuildBlocks.Lay(gathered, query.Name, "Entity", [size.Long], false, start, end, buffers));
        }

        return made;
    }

    /// <summary>
    /// The steps of every group the systems run in, in the library's order: each group's systems, the world's flush, and
    /// the queries listed again; with queries and no group, just the listing. <paramref name="steps"/> gives a system's step.
    /// </summary>
    public List<BuildStep> Groups(IReadOnlyList<SystemItem> ordered, System.Func<SystemItem, BuildStep> steps, List<BuildPass> passes, out GraphGroup[] groups)
    {
        List<BuildStep> made = [];
        List<GraphGroup> ran = [];
        List<string> library = BuildWorld.LibraryGroups();
        foreach (SystemItem stray in ordered.Where(system => system.Group is { } group && !library.Contains(group)))
            throw new XsError(Label(stray), stray.Line, $"{stray.Name} runs in {stray.Group}, which is no group: {string.Join(", ", library)}");
        int site = _world.Start;
        for (int gap = 0; gap < library.Count; gap++)
        {
            SystemItem[] members = [.. ordered.Where(system => system.Group == library[gap])];
            if (members.Length == 0)
                continue;
            made.AddRange(members.Select(steps));
            made.AddRange(BuildQueries.FlushPasses.Select(pass => new BuildBlockCall(site, Block, pass[(Block.Length + 1)..])));
            made.AddRange(Refresh(passes, site));
            ran.Add(new GraphGroup(library[gap], [.. members.Select(system => system.Name)], false, gap));
        }

        groups = [.. ran];
        return ran.Count == 0 ? [.. Refresh(passes, site)] : made;
    }

    private IEnumerable<BuildStep> Refresh(List<BuildPass> passes, int site) => Queried
        ? [new BuildCall(site, passes.FindIndex(pass => pass.Name == BuildQueries.Cleared), []),
            new BuildCall(site, passes.FindIndex(pass => pass.Name == BuildQueries.Gathered), [])]
        : [];

    /// <summary>What a system writes and reads of the world's kinds, through its columns: for ordering within a group.</summary>
    public static (IEnumerable<string> Writes, IEnumerable<string> Reads) Columns(SystemItem system) => system.Domain is EntityDomain { Query: null } entities && !system.Draws
        ? (entities.Columns.Where(column => column.Access != Access.In).Select(column => column.Type),
            entities.Columns.Where(column => column.Access != Access.Out).Select(column => column.Type))
        : ([], []);

    /// <summary>
    /// A system's body as plain Slang, the world's statements (grammar.md §5) made library calls on the stack's world:
    /// <c>spawn</c>, <c>add x to e;</c>, <c>remove T from e;</c>, <c>despawn e;</c>, <c>e is none</c>. Statements of
    /// other kinds are left for the caller.
    /// </summary>
    public string Body(XsFile file, SystemItem system) => Emit.Replaced(system.Body.Of(file.Text), Swaps(file, system));

    /// <summary>The world's statements in a system's body, by their places in it, and what each becomes.</summary>
    public List<(Span, string)> Swaps(XsFile file, SystemItem system)
    {
        List<(Span, string)> swaps = [];
        foreach (Statement statement in system.Statements)
        {
            XSlang.Token[] words = [.. file.Tokens.Where(token => token.Start >= statement.At.Start && token.End <= statement.At.End)];
            string Between(int from, int to) => file.Text[words[from].Start..words[to - 1].End];
            int Word(string text) => System.Array.FindIndex(words, token => token.Is(text));
            string made;
            if (statement.Kind is StatementKind.Add or StatementKind.Remove && words.Length > 1 && words[1].Is("child"))
                throw new XsError(file.Label, statement.Line, "the entity tree (add child … to …, remove child … from …) is the Spine's: this stack isn't one");
            switch (statement.Kind)
            {
                case StatementKind.Spawn:
                    if (words.Length > 1)
                        throw new XsError(file.Label, statement.Line, "spawn with kinds isn't built yet: spawn, then add each");
                    made = $"{Block}.spawn()";
                    break;
                case StatementKind.Add:
                    string added = Between(1, Word("to"));
                    string to = Between(Word("to") + 1, words.Length - 1);
                    made = HasTag(added) ? $"{Block}.tag<{added}>({to});" : $"{Block}.set({to}, {added});";
                    break;
                case StatementKind.Remove:
                    string removed = Between(1, Word("from"));
                    string from = Between(Word("from") + 1, words.Length - 1);
                    made = HasTag(removed) ? $"{Block}.untag<{removed}>({from});"
                        : HasComponent(removed) ? $"{Block}.remove<{removed}>({from});"
                        : throw new XsError(file.Label, statement.Line, $"remove names a component or tag, and {removed} is neither");
                    break;
                case StatementKind.Despawn:
                    made = $"{Block}.despawn({Between(1, words.Length - 1)});";
                    break;
                case StatementKind.IsNone:
                    made = ".isNone";
                    break;
                default:
                    continue;
            }

            if (!Any)
                throw new XsError(file.Label, statement.Line, $"{statement.Kind.ToString().ToLowerInvariant()} changes the world, and the stack declares no component");
            string written = statement.At.Of(file.Text);
            swaps.Add((new Span(statement.At.Start - system.Body.Start, statement.At.End - system.Body.Start), made + Emit.Blank(written)));
        }

        return swaps;
    }

    private string Label(Item item) => program.Files.First(file => file.Items.Contains(item)).Label;
}
