using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The one GPU world (Docs/gpu-ecs-plan.md, xanadu.world): a stack's <c>[Component]</c> and <c>[Tag]</c> structs become
/// <c>[Shared]</c> columns of the world, its <c>[System]</c>s passes over the world's entities, and its groups the head of
/// <c>graph()</c>. A stack with <c>[Rows]</c> keeps its own systems (<see cref="BuildSystems"/>) and is left alone.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>[Component] struct T { … };</c>: a column <c>world_T</c> and its stamps <c>world_T_stamps</c>, and
/// <c>T : IComponent</c>, so <c>world.get&lt;T&gt;(e)</c> and friends reach them.</item>
/// <item><c>[Tag] struct T {};</c>: stamps <c>world_T_stamps</c> and <c>T : ITag</c>.</item>
/// <item><c>[System(Group)] [With(T)] [Without(T)] void name(Entity e, in|out|inout T t, …)</c>: a pass over the world's
/// live list (as the last group's end left it, sized on the GPU), running the body on each entity holding every component
/// it names and the tags it asks for.</item>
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

    [GeneratedRegex(@"\[\s*(?<kind>Component|Tag|Group)\s*\]\s*(?:public\s+)?struct\s+(?<name>\w+)")]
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

    private enum Mode { In, Out, InOut, Entity }

    private sealed record Param(Mode Mode, string Type, string Name);

    /// <summary>A system as read: its group, what it reads and writes, and (for one over entities) its query.</summary>
    private sealed record Declared(string Name, int Index, string Group, string? PassArgs, Param[] Params, string[] With, string[] Without)
    {
        public bool OverEntities => PassArgs is null;

        public IEnumerable<string> Writes => Params.Where(p => p.Mode is Mode.Out or Mode.InOut).Select(p => p.Type);

        public IEnumerable<string> Reads => Params.Where(p => p.Mode is Mode.In or Mode.InOut).Select(p => p.Type);
    }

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
        List<string> groups = LibraryGroups();
        foreach (Match group in marked.Where(m => m.Groups["kind"].Value == "Group"))
            if (!groups.Contains(group.Groups["name"].Value))
                groups.Add(group.Groups["name"].Value);

        var lowered = new StringBuilder(source);
        var read = new List<Declared>();
        // Back to front, so each place stays where the parse found it.
        foreach (Match match in Enumerable.Reverse(systems))
        {
            Declared system = Read(match, components, tags, groups);
            read.Insert(0, system);
            Group attrs = match.Groups["attrs"], name = match.Groups["name"];
            if (system.OverEntities)
            {
                lowered.Remove(name.Index, name.Length).Insert(name.Index, BodyName(system.Name));
                lowered.Remove(attrs.Index, attrs.Length).Insert(attrs.Index, BuildSystems.Blank(attrs.Value));
            }
            else
                lowered.Remove(attrs.Index, attrs.Length).Insert(attrs.Index, Padded($"[Pass({system.PassArgs})]", attrs.Value));
        }

        foreach (Match match in Enumerable.Reverse(marked))
        {
            Group attribute = match.Groups[0];
            int end = attribute.Value.IndexOf(']') + 1;
            lowered.Remove(attribute.Index, end).Insert(attribute.Index, new string(' ', end));
        }

        string refresh = BuildQueries.Declares(code) ? BuildQueries.Refresh : "";
        string text = WithSchedule(lowered.ToString(), BuildText.Blank(lowered.ToString()), read, groups, refresh, out ran);
        var generated = new StringBuilder(BuildQueries.Lower(text, components, tags, owner, out string queries));
        generated.Append($"\n#line 1 \"{Label}\"\n");
        generated.Append($"[Shared] [Size({Size})] World world;\n");
        foreach (string component in components)
        {
            generated.Append($"[Shared] [Size({Size})] List<{component}> {Column(component, owner)};\n");
            generated.Append($"[Shared] [Size({Size})] List<uint> {Stamps(component, owner)};\n");
            generated.Append($"extension {component} : IComponent\n{{\n    static List<{component}> column() {{ return {Column(component, owner)}; }}\n");
            generated.Append($"    static List<uint> stamps() {{ return {Stamps(component, owner)}; }}\n}}\n");
        }

        foreach (string tag in tags)
        {
            generated.Append($"[Shared] [Size({Size})] List<uint> {Stamps(tag, owner)};\n");
            generated.Append($"extension {tag} : ITag\n{{\n    static List<uint> stamps() {{ return {Stamps(tag, owner)}; }}\n}}\n");
        }

        foreach (Declared system in read.Where(system => system.OverEntities))
            generated.Append(Pass(system, owner));
        return generated.Append(queries).ToString();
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

    /// <summary>The column holding <paramref name="component"/> of stack <paramref name="owner"/>.</summary>
    public static string Column(string component, string owner = "") => $"world_{Owner(owner)}{component}";

    /// <summary>The stamps of <paramref name="component"/> or tag: the generation each place's holds it for.</summary>
    public static string Stamps(string marked, string owner = "") => $"world_{Owner(owner)}{marked}_stamps";

    /// <summary>A stack's name as it starts its columns' names: <c>Lab/fountain</c> is <c>Lab_fountain_</c>.</summary>
    private static string Owner(string owner) =>
        owner.Length == 0 || owner.EndsWith('_') ? owner : Regex.Replace(owner, @"\W+", "_").Trim('_') + "_";

    private static string BodyName(string name) => name + "System";

    /// <summary><paramref name="text"/> in the room <paramref name="was"/> took, lines kept.</summary>
    private static string Padded(string text, string was) => text + new string('\n', was.Count(c => c == '\n'));

    /// <summary>The library's groups, in order (xanadu.world's <c>[Group]</c> structs).</summary>
    private static List<string> LibraryGroups()
    {
        if (StackLibrary.Named("world") is not { } world)
            return [DefaultGroup];
        return [.. Marked().Matches(world.Code).Where(m => m.Groups["kind"].Value == "Group").Select(m => m.Groups["name"].Value)];
    }

    private static Declared Read(Match match, string[] components, string[] tags, List<string> groups)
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

        var parameters = new List<Param>();
        foreach (string written in match.Groups["params"].Value.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
        {
            Match parameter = Parameter().Match(written);
            if (!parameter.Success)
                throw new BuildProblem(match.Index, $"{name}'s parameter '{written.Trim()}' isn't a component: write it as in|out|inout Type name.");
            string type = parameter.Groups["type"].Value;
            if (passArgs is not null)
            {
                parameters.Add(new Param(Mode.In, type, parameter.Groups["name"].Value));
                continue;
            }

            Mode mode = type == "Entity" ? Mode.Entity : parameter.Groups["mode"].Value switch { "out" => Mode.Out, "inout" => Mode.InOut, _ => Mode.In };
            if (mode != Mode.Entity && !components.Contains(type))
                throw new BuildProblem(match.Index, $"{name} takes a {type}, which is no component: mark it [Component] struct {type} {{ … }};.");
            parameters.Add(new Param(mode, type, parameter.Groups["name"].Value));
        }

        if (passArgs is not null)
            return new Declared(name, match.Index, group, passArgs, [], [], []);
        if (!parameters.Any(p => p.Mode != Mode.Entity) && with.Count == 0)
            throw new BuildProblem(match.Index, $"{name} names no component or tag, so it would run on every entity: take one, or [With(T)].");
        return new Declared(name, match.Index, group, null, [.. parameters], [.. with], [.. without]);
    }

    private static string Marked(string type, string[] components, string[] tags, string system, int at) =>
        components.Contains(type) || tags.Contains(type) ? type
            : throw new BuildProblem(at, $"{system} filters on {type}, which is no component or tag: mark it [Tag] struct {type} {{}};.");

    /// <summary>A system's pass: every live place of the world, the body run on each entity its query takes.</summary>
    private static string Pass(Declared system, string owner)
    {
        var code = new StringBuilder();
        code.Append($"[Pass(over: world)]\nvoid {system.Name}(uint k)\n{{\n    uint index = world.living(k);\n    Entity entity = world.at(index);\n");
        code.Append("    if ((entity.generation & 1u) == 0) return;\n");
        foreach (string type in system.Params.Where(p => p.Mode != Mode.Entity).Select(p => p.Type).Concat(system.With).Distinct())
            code.Append($"    if ({Stamps(type, owner)}[index] != entity.generation) return;\n");
        foreach (string type in system.Without)
            code.Append($"    if ({Stamps(type, owner)}[index] == entity.generation) return;\n");

        var arguments = new List<string>();
        foreach (Param p in system.Params)
        {
            switch (p.Mode)
            {
                case Mode.Entity:
                    arguments.Add("entity");
                    break;
                case Mode.In:
                    arguments.Add($"{Column(p.Type, owner)}[index]");
                    break;
                case Mode.Out:
                    code.Append($"    {p.Type} {p.Name};\n");
                    arguments.Add(p.Name);
                    break;
                default:
                    code.Append($"    {p.Type} {p.Name} = {Column(p.Type, owner)}[index];\n");
                    arguments.Add(p.Name);
                    break;
            }
        }

        code.Append($"    {BodyName(system.Name)}({string.Join(", ", arguments)});\n");
        foreach (Param p in system.Params.Where(p => p.Mode is Mode.Out or Mode.InOut))
            code.Append($"    {Column(p.Type, owner)}[index] = {p.Name};\n");
        code.Append("}\n\n");
        return code.ToString();
    }

    /// <summary>
    /// <paramref name="text"/> with every group's systems, in order, and the world's flush after each, called first thing in
    /// <c>graph()</c>, on its opening line so every line after stays put.
    /// </summary>
    private static string WithSchedule(string text, string code, List<Declared> systems, List<string> groups, string refresh, out GraphGroup[] ran)
    {
        ran = [];
        if (systems.Count == 0 && refresh.Length == 0)
            return text;
        Match entry = GraphEntry().Match(code);
        if (!entry.Success)
            throw new BuildProblem(systems.FirstOrDefault()?.Index ?? 0, "systems and queries run from the stack's graph: declare a void graph(), even an empty one.");
        int open = entry.Index + entry.Length - 1, close = BuildText.Matching(code, open);
        string body = code[open..(close + 1)];
        var head = new StringBuilder(" ");
        var placed = new List<(int Start, int End, string Calls)>();
        var made = new List<GraphGroup>();
        foreach (string group in groups)
        {
            List<Declared> members = [.. systems.Where(system => system.Group == group)];
            Match call = Regex.Match(body, $@"(?<![\w.]){group}\s*\(\s*\)\s*;");
            if (members.Count == 0)
            {
                if (call.Success)
                    throw new BuildProblem(open + call.Index, $"graph() runs {group} here, but no system runs in it.");
                continue;
            }

            List<Declared> ordered = Ordered(members, group);
            var calls = new StringBuilder();
            foreach (Declared system in ordered)
                calls.Append($"{system.Name}(); ");
            calls.Append("world.flush(); world.flushed(); world.gathered(); ").Append(refresh);
            if (call.Success)
                placed.Add((open + call.Index, open + call.Index + call.Length, calls.ToString()));
            else
                head.Append(calls);
            made.Add(new GraphGroup(group, [.. ordered.Select(system => system.Name)]));
        }

        ran = [.. made];
        if (made.Count == 0)
            head.Append(refresh);
        foreach ((int start, int end, string calls) in placed.OrderByDescending(place => place.Start))
            text = text[..start] + calls + text[end..];
        int at = entry.Index + entry.Length;
        return text[..at] + head + text[at..];
    }

    /// <summary>
    /// A group's systems as declared, except that a writer of a component runs before its readers. A loop, or two writers
    /// of one component with nothing ordering them, is a <see cref="BuildProblem"/>.
    /// </summary>
    private static List<Declared> Ordered(List<Declared> members, string group)
    {
        int n = members.Count;
        var after = new List<int>[n];
        var waits = new int[n];
        for (int k = 0; k < n; k++)
            after[k] = [];
        for (int w = 0; w < n; w++)
            for (int r = 0; r < n; r++)
                if (w != r && members[w].Writes.Intersect(members[r].Reads).Any())
                {
                    after[w].Add(r);
                    waits[r]++;
                }

        var order = new List<int>();
        var ready = new SortedSet<int>(Enumerable.Range(0, n).Where(k => waits[k] == 0));
        while (ready.Count > 0)
        {
            int next = ready.Min;
            ready.Remove(next);
            order.Add(next);
            foreach (int r in after[next])
                if (--waits[r] == 0)
                    ready.Add(r);
        }

        if (order.Count < n)
        {
            string[] looped = [.. Enumerable.Range(0, n).Where(k => !order.Contains(k)).Select(k => members[k].Name)];
            throw new BuildProblem(members[Enumerable.Range(0, n).First(k => !order.Contains(k))].Index,
                $"{string.Join(" and ", looped)} read what each other write in {group}: put one in a later group.");
        }

        bool Reaches(int from, int to)
        {
            var seen = new HashSet<int>();
            var stack = new Stack<int>([from]);
            while (stack.Count > 0)
                foreach (int next in after[stack.Pop()])
                    if (next == to)
                        return true;
                    else if (seen.Add(next))
                        stack.Push(next);
            return false;
        }

        for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
                if (members[a].Writes.Intersect(members[b].Writes).FirstOrDefault() is { } clash && !Reaches(a, b) && !Reaches(b, a))
                    throw new BuildProblem(members[b].Index,
                        $"{members[a].Name} and {members[b].Name} both write {clash} in {group}, with nothing ordering them: put one in a later group.");
        return [.. order.Select(k => members[k])];
    }
}
