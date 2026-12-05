using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The one GPU world (Docs/gpu-ecs-plan.md, xanadu.world), an archetype store: a stack's <c>[Component]</c> and
/// <c>[Tag]</c> structs become kinds of the world (a number each), its <c>[System]</c>s passes over the world's rows, and
/// its groups the head of <c>graph()</c>. The world is the same few <c>[Shared]</c> lists whatever the kinds. A stack with <c>[Rows]</c> keeps its own systems (<see cref="BuildSystems"/>) and is left alone.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>[Component] struct T { … };</c>: <c>T : IComponent</c> with its number (<see cref="Id"/>), so
/// <c>world.get&lt;T&gt;(e)</c> and friends find its column in an entity's archetype.</item>
/// <item><c>[Tag] struct T {};</c>: <c>T : ITag</c> with its number.</item>
/// <item><c>[System(Group)] [With(T)] [Without(T)] void name(Entity e, in|out|inout T t, …)</c>: a pass over the world's
/// rows (sized on the GPU), running the body on each whose archetype holds every component it names and the tags it asks
/// for, and none it turns away (<see cref="WorldSystem"/>).</item>
/// <item><c>[System(Group, threads, over: n)] void name(uint i)</c>: a plain pass in the group, for what runs over no
/// entity (births, a frame's plan).</item>
/// <item>The groups are the library's (<c>[Group]</c> in xanadu.world), then the stack's own, in order. Within one, the
/// systems run as declared, except that one writing a component runs before one reading it; two writing one component
/// with nothing ordering them is an error. Each group that runs anything ends with the world's flush. The groups run first
/// thing in <c>graph()</c>, but one it calls by name (<c>Collide();</c>) runs there instead, after what comes before it.</item>
/// <item><c>Query&lt;T&gt; name;</c>: a list of the entities holding T, filled at each group's end (<see cref="BuildQueries"/>).</item>
/// </list>
/// </remarks>
public static partial class BuildWorld
{
    /// <summary>The label the generated lines carry in Slang's errors.</summary>
    public const string Label = "world (generated)";

    /// <summary>The places the world holds.</summary>
    public const int Size = 65536;

    /// <summary>The group a system that names none runs in.</summary>
    private const string DefaultGroup = "Sim";

    [GeneratedRegex(@"\[\s*(?<kind>Component|Tag|Group)\s*(?:\((?<args>[^)]*)\)\s*)?\]\s*(?:public\s+)?struct\s+(?<name>\w+)")]
    private static partial Regex Marked();

    [GeneratedRegex(@"(?<attrs>(?:\[\s*(?:System|With|Without)\b[^\]]*\]\s*)+)void\s+(?<name>\w+)\s*\((?<params>[^)]*)\)")]
    private static partial Regex SystemDeclaration();

    [GeneratedRegex(@"\[\s*(?<kind>System|With|Without)\s*(?:\((?<args>[^)]*)\))?\s*\]")]
    private static partial Regex SystemAttribute();

    [GeneratedRegex(@"^\s*(?:(?<mode>in|out|inout)\s+)?(?<type>\w+)\s+(?<name>\w+)\s*$")]
    private static partial Regex Parameter();

    [GeneratedRegex(@"\[\s*Rows\s*\(")]
    private static partial Regex RowsMarker();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)\s*\{")]
    private static partial Regex GraphEntry();

    /// <summary>
    /// <paramref name="source"/> with its world lowered: unchanged when it declares no component, tag or system, or keeps
    /// its own <c>[Rows]</c>. A problem throws a <see cref="BuildProblem"/> at its place.
    /// </summary>
    public static string Lower(string source) => Lowered(source, "", out _);

    private static string Lowered(string source, string owner, out GraphGroup[] ran)
    {
        ran = [];
        owner = Owner(owner);
        string code = BuildText.Blank(source);
        if (RowsMarker().IsMatch(code))
            return source;
        List<Match> marked = [.. Marked().Matches(code).Cast<Match>()];
        List<Match> systems = [.. SystemDeclaration().Matches(code)
            .Where(match => SystemAttribute().Matches(match.Groups["attrs"].Value).Any(a => a.Groups["kind"].Value == "System"))];
        if (systems.Count == 0 && !marked.Any(match => match.Groups["kind"].Value is "Component" or "Tag"))
            return source;
        if (Regex.Match(code, @"\bWorld\s+world\s*;") is { Success: true } own)
            throw new BuildProblem(own.Index, "the world is declared for you: use world.spawn(), world.get<T>(e), … as they are.");

        string[] components = [.. marked.Where(m => m.Groups["kind"].Value == "Component").Select(m => m.Groups["name"].Value)];
        string[] tags = [.. marked.Where(m => m.Groups["kind"].Value == "Tag").Select(m => m.Groups["name"].Value)];
        List<string> library = LibraryGroups();
        List<WorldGroups.Declared> declared = [];
        foreach (Match group in marked.Where(m => m.Groups["kind"].Value == "Group"))
        {
            string name = group.Groups["name"].Value;
            (string? anchor, bool before) = WorldGroups.Anchor(group.Groups["args"].Value, name, group.Index);
            declared.Add(new WorldGroups.Declared(name, group.Index, anchor, before));
        }

        List<(string Name, bool Own, int Gap)> arranged = WorldGroups.Arrange(library, declared);
        List<string> groups = [.. arranged.Select(group => group.Name)];

        var lowered = new StringBuilder(source);
        // The marks first: blanking keeps every length, so the systems' places below still hold.
        foreach (Match match in marked)
        {
            Group attribute = match.Groups[0];
            int end = attribute.Value.IndexOf(']') + 1;
            lowered.Remove(attribute.Index, end).Insert(attribute.Index, new string(' ', end));
        }

        var read = new List<WorldSystem>();
        // Back to front, so each place stays where the parse found it (a system's new name changes the length).
        foreach (Match match in Enumerable.Reverse(systems))
        {
            WorldSystem system = Read(match, code, components, tags, groups);
            read.Insert(0, system);
            Group attrs = match.Groups["attrs"], name = match.Groups["name"];
            if (system.Body is not null)
            {
                // A schedule system's calls run in its group: the function itself goes, its lines kept.
                int end = BuildText.Matching(code, code.IndexOf('{', match.Index + match.Length)) + 1;
                lowered.Remove(match.Index, end - match.Index).Insert(match.Index, Padded("", source[match.Index..end]));
            }
            else if (system.OverEntities)
            {
                lowered.Remove(name.Index, name.Length).Insert(name.Index, system.BodyName);
                lowered.Remove(attrs.Index, attrs.Length).Insert(attrs.Index, BuildSystems.Blank(attrs.Value));
            }
            else
                lowered.Remove(attrs.Index, attrs.Length).Insert(attrs.Index, Padded($"[Pass({system.PassArgs})]", attrs.Value));
        }

        bool queried = BuildQueries.Declares(code);
        string text = WithSchedule(lowered.ToString(), BuildText.Blank(lowered.ToString()), read, arranged, queried, out ran);
        var generated = new StringBuilder(BuildQueries.Lower(text, components, tags, out string queries));
        generated.Append($"\n#line 1 \"{Label}\"\n");
        generated.Append($"[Shared] [Size({Size})] World world;\n");
        generated.Append(Kinds(components, tags, owner));

        generated.Append(queries);
        foreach (WorldSystem system in read.Where(system => system.OverEntities))
            generated.Append(system.Pass());
        return generated.ToString();
    }

    /// <summary>
    /// <see cref="Lower(string)"/> for stack <paramref name="name"/>, its problems worded as Slang's errors are, at their file
    /// and line. A component or tag is its stack's, so two stacks' <c>Particle</c>s are two columns.
    /// </summary>
    public static string Lower(string name, string source, out GraphGroup[] groups)
    {
        try
        {
            return Lowered(source, name, out groups);
        }
        catch (BuildProblem problem)
        {
            throw new System.InvalidOperationException($"{SlangShaders.Where(name, source, problem.Index)}: error: {problem.Message}");
        }
    }

    /// <summary>
    /// The number of <paramref name="kind"/> (a component or tag) of stack <paramref name="owner"/>: a hash of both, so two
    /// stacks' <c>Particle</c>s are two kinds and every stack names one kind the same, never 0.
    /// </summary>
    public static uint Id(string kind, string owner = "")
    {
        uint hash = 2166136261u;
        foreach (char c in Owner(owner) + kind)
            hash = (hash ^ c) * 16777619u;
        return hash == 0 ? 1u : hash;
    }

    /// <summary>
    /// Plain Slang every stack with a world carries: how library code reaches its world, and each component's and tag's
    /// number, so <c>world.get&lt;T&gt;(e)</c> and friends find its column.
    /// </summary>
    internal static string Kinds(IEnumerable<string> components, IEnumerable<string> tags, string owner)
    {
        var made = new StringBuilder("World worldReached() { return world.itself(); }\nexport struct WorldReach : IWorldReach { static World get() { return worldReached(); } }\n");
        foreach (string component in components)
            made.Append($"extension {component} : IComponent {{ static uint id() {{ return {Id(component, owner)}u; }} }}\n");
        foreach (string tag in tags)
            made.Append($"extension {tag} : ITag {{ static uint id() {{ return {Id(tag, owner)}u; }} }}\n");
        return made.ToString();
    }

    /// <summary>A stack's name as it starts its columns' names: <c>Lab/fountain</c> is <c>Lab_fountain_</c>.</summary>
    private static string Owner(string owner) =>
        owner.Length == 0 || owner.EndsWith('_') ? owner : Regex.Replace(owner, @"\W+", "_").Trim('_') + "_";

    /// <summary><paramref name="text"/> in the room <paramref name="was"/> took, lines kept.</summary>
    private static string Padded(string text, string was) => text + new string('\n', was.Count(c => c == '\n'));

    /// <summary>The library's groups, in order (xanadu.world's <c>[Group]</c> structs).</summary>
    internal static List<string> LibraryGroups()
    {
        if (StackLibrary.Named("world") is not { } world)
            return [DefaultGroup];
        return [.. Marked().Matches(world.Code).Where(m => m.Groups["kind"].Value == "Group").Select(m => m.Groups["name"].Value)];
    }

    private static WorldSystem Read(Match match, string code, string[] components, string[] tags, List<string> groups)
    {
        string name = match.Groups["name"].Value;
        string group = DefaultGroup;
        string? passArgs = null;
        List<string> with = [], without = [];
        foreach (Match attribute in SystemAttribute().Matches(match.Groups["attrs"].Value))
        {
            string[] args = [.. BuildText.SplitTop(attribute.Groups["args"].Value).Select(arg => arg.Trim()).Where(arg => arg.Length > 0)];
            switch (attribute.Groups["kind"].Value)
            {
                case "System":
                    if (args.Length > 0 && Regex.IsMatch(args[0], @"^[A-Za-z_]\w*$"))
                    {
                        group = groups.Contains(args[0]) ? args[0]
                            : throw new BuildProblem(match.Index, $"{name} runs in {args[0]}, which is no group: {string.Join(", ", groups)}, or declare it, [Group] struct {args[0]} {{}};.");
                        args = args[1..];
                    }

                    if (args.Any(arg => Regex.IsMatch(arg, @"^(?:over|groups)\s*:")))
                        passArgs = string.Join(", ", args);
                    else if (args.Length > 0)
                        throw new BuildProblem(match.Index, $"{name} runs over the world's entities, so it takes only its group: [System({group})]. A system over threads says over: or groups:.");
                    break;
                case "With":
                    with.AddRange(args.Select(tag => Marked(tag, components, tags, name, match.Index)));
                    break;
                default:
                    without.AddRange(args.Select(tag => Marked(tag, components, tags, name, match.Index)));
                    break;
            }
        }

        var parameters = new List<WorldParam>();
        foreach (string written in match.Groups["params"].Value.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
        {
            Match parameter = Parameter().Match(written);
            if (!parameter.Success)
                throw new BuildProblem(match.Index, $"{name}'s parameter '{written.Trim()}' isn't a component: write it as in|out|inout Type name.");
            string type = parameter.Groups["type"].Value;
            if (passArgs is not null)
            {
                parameters.Add(new WorldParam(WorldMode.In, type, parameter.Groups["name"].Value));
                continue;
            }

            WorldMode mode = type == "Entity" ? WorldMode.Entity
                : parameter.Groups["mode"].Value switch { "out" => WorldMode.Out, "inout" => WorldMode.InOut, _ => WorldMode.In };
            if (mode != WorldMode.Entity && !components.Contains(type))
                throw new BuildProblem(match.Index, $"{name} takes a {type}, which is no component: mark it [Component] struct {type} {{ … }};.");
            parameters.Add(new WorldParam(mode, type, parameter.Groups["name"].Value));
        }

        if (passArgs is not null)
            return new WorldSystem(name, match.Index, group, passArgs, [], [], []);
        if (parameters.Count == 0 && with.Count == 0 && without.Count == 0)
            return new WorldSystem(name, match.Index, group, null, [], [], [], Schedule(code, match, name));
        if (!parameters.Any(p => p.Mode != WorldMode.Entity) && with.Count == 0)
            throw new BuildProblem(match.Index, $"{name} names no component or tag, so it would run on every entity: take one, or [With(T)].");
        return new WorldSystem(name, match.Index, group, null, [.. parameters], [.. with], [.. without]);
    }

    /// <summary>A schedule system's body, its calls on one line.</summary>
    private static string Schedule(string code, Match match, string name)
    {
        int open = code.IndexOf('{', match.Index + match.Length);
        if (open < 0 || code[(match.Index + match.Length)..open].Trim().Length > 0)
            throw new BuildProblem(match.Index, $"{name} takes nothing, so it is a schedule: write its calls in braces, {{ build(); sort.radix(…); }}.");
        return Regex.Replace(code[(open + 1)..BuildText.Matching(code, open)], @"\s+", " ").Trim();
    }

    private static string Marked(string type, string[] components, string[] tags, string system, int at) =>
        components.Contains(type) || tags.Contains(type) ? type
            : throw new BuildProblem(at, $"{system} filters on {type}, which is no component or tag: mark it [Tag] struct {type} {{}};.");

    /// <summary>
    /// <paramref name="text"/> with every group's systems, in order, and the world's flush after each, called first thing in
    /// <c>graph()</c>, on its opening line so every line after stays put. The host runs each group's part for every stack
    /// at once, the library's groups shared.
    /// </summary>
    private static string WithSchedule(string text, string code, List<WorldSystem> systems, List<(string Name, bool Own, int Gap)> groups,
        bool queried, out GraphGroup[] ran)
    {
        ran = [];
        if (systems.Count == 0 && !queried)
            return text;
        Match entry = GraphEntry().Match(code);
        if (!entry.Success)
            throw new BuildProblem(systems.FirstOrDefault()?.Index ?? 0, "systems and queries run from the stack's graph: declare a void graph(), even an empty one.");
        int open = entry.Index + entry.Length - 1, close = BuildText.Matching(code, open);
        string body = code[open..(close + 1)];
        var head = new StringBuilder(" ");
        var made = new List<GraphGroup>();
        foreach ((string group, bool own, int gap) in groups)
        {
            if (Regex.Match(body, $@"(?<![\w.]){group}\s*\(\s*\)\s*;") is { Success: true } call)
                throw new BuildProblem(open + call.Index, $"groups run where the frame puts them, not from graph(): say where on the group, [Group(after: Sim)] struct {group} {{}};.");
            List<WorldSystem> members = [.. systems.Where(system => system.Group == group)];
            if (members.Count == 0)
                continue;
            List<WorldSystem> ordered = WorldGroups.Ordered(members, group);
            foreach (WorldSystem system in ordered)
                head.Append(system.Body is { } calls ? calls + " " : $"{system.Name}(); ");
            head.Append(BuildQueries.GroupEnd(queried));
            string[] passes = [.. ordered.SelectMany(system => system.Body is { } calls
                ? Regex.Matches(calls, @"(?<name>[\w.]+)\s*\(").Select(m => m.Groups["name"].Value) : [system.Name])];
            made.Add(new GraphGroup(group, passes, own, gap));
        }

        ran = [.. made];
        if (made.Count == 0)
            head.Append(BuildQueries.Refresh);
        int at = entry.Index + entry.Length;
        return text[..at] + head + text[at..];
    }
}
