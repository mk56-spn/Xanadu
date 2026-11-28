using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Passes and draws written for one thing of a list, not for a thread (Docs/render-graph.md "Each"): before a stack
/// compiles, <c>[Each] void move(inout Spark s)</c> becomes a <c>[Pass(over: n)]</c> that reads the thing, calls the
/// body as written and writes back what it may have changed, and <c>[Draw(each: sparks, …)] ItemVertex
/// speck(Spark s, ItemVertex v)</c> a <c>[Draw(copies: n, …)]</c> that hands the body the copy's thing.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The list is a <c>[Size(n)] List&lt;T&gt;</c> or a <c>[Size(n)] Lives&lt;T&gt;</c>, found by the parameter's type, or
/// named when two hold it: <c>[Each(sparks)]</c>.</item>
/// <item>A <c>uint</c> parameter is the thing's place; a <c>Life</c> one (a <c>Lives</c> only) its age, length and
/// births.</item>
/// <item>A <c>Lives</c> runs only its living: a pass skips the rest and a draw folds their quads away. Its ageing,
/// ending and rebirth (calling <c>T.born(inout Birth b)</c>) run inside the first <c>[Each]</c> over it that the graph
/// calls once, at its top level; when none is, in a generated <c>name_lives</c> pass the graph runs first.</item>
/// </list>
/// The bodies keep their lines; what is made goes after the last line.
/// </remarks>
public static partial class BuildEach
{
    /// <summary>The label the generated passes' lines carry in Slang's errors.</summary>
    public const string Label = "each (generated)";

    [GeneratedRegex(@"\[\s*Each\s*(?:\(\s*(?<list>\w*)\s*\))?\s*\]\s*void\s+(?<name>\w+)\s*\((?<params>[^)]*)\)")]
    private static partial Regex EachDeclaration();

    [GeneratedRegex(@"(?<attrs>\[\s*Draw\s*\((?<args>[^\]]*\beach\s*:[^\]]*)\)\s*\](?:\s*\[[^\]]*\])*)\s*ItemVertex\s+(?<name>\w+)\s*\((?<params>[^)]*)\)")]
    private static partial Regex EachDraw();

    [GeneratedRegex(@"(?<attrs>(?:\[[^\]]*\]\s*)*)\b(?<kind>List|Lives)\s*<\s*(?<type>\w+)\s*>\s+(?<name>\w+)\s*;")]
    private static partial Regex ListDeclaration();

    [GeneratedRegex(@"\[\s*Size\s*\((?<size>[^\]]*)\)\s*\]")]
    private static partial Regex SizeAttribute();

    [GeneratedRegex(@"\beach\s*:\s*(?<list>\w+)\s*,?\s*")]
    private static partial Regex EachArgument();

    [GeneratedRegex(@"^\s*(?:(?<mode>in|out|inout)\s+)?(?<type>\w+)\s+(?<name>\w+)\s*$")]
    private static partial Regex Parameter();

    [GeneratedRegex(@"\bvoid\s+graph\s*\(\s*\)\s*\{")]
    private static partial Regex GraphEntry();

    private enum Mode { In, Out, InOut, Place, Life, Vertex }

    private sealed record Param(Mode Mode, string Type, string Name);

    /// <summary>A list things are run over: its name, what it holds, its size as written, and whether it is a <c>Lives</c>.</summary>
    internal sealed record Things(string Name, string Type, string Size, bool Lives)
    {
        /// <summary>The list holding the things themselves.</summary>
        public string Items => Lives ? $"{Name}_items" : Name;
    }

    private sealed record Declared(string Name, int Index, bool Draw, string Args, Things Over, Param[] Params, bool Ages = false);

    /// <summary>
    /// <paramref name="source"/> with every <c>[Each]</c> and <c>[Draw(each:)]</c> lowered after its last line; unchanged
    /// when it has none. A problem throws a <see cref="BuildProblem"/> at its place.
    /// </summary>
    public static string Lower(string source)
    {
        List<Match> passes = [.. EachDeclaration().Matches(source).Cast<Match>()], draws = [.. EachDraw().Matches(source).Cast<Match>()];
        Dictionary<string, Things> lists = ListsOf(source);
        List<Things> lives = [.. lists.Values.Where(list => list.Lives)];
        if (passes.Count == 0 && draws.Count == 0 && lives.Count == 0)
            return source;

        var declared = new List<Declared>();
        var lowered = new StringBuilder(source);
        // Back to front, so each declaration's place stays where the parse found it.
        foreach (Match match in passes.Concat(draws).OrderByDescending(match => match.Index))
        {
            bool draw = match.Groups["args"].Success;
            Declared each = Read(match, draw, lists);
            declared.Add(each);
            Group name = match.Groups["name"];
            lowered.Remove(name.Index, name.Length).Insert(name.Index, BodyName(each.Name));
            Group attrs = draw ? match.Groups["attrs"] : match.Groups[0];
            int end = draw ? attrs.Index + attrs.Length : source.IndexOf("void", match.Index, System.StringComparison.Ordinal);
            lowered.Remove(attrs.Index, end - attrs.Index).Insert(attrs.Index, Blank(source[attrs.Index..end]));
        }

        declared.Reverse();
        string text = lowered.ToString();
        var made = new StringBuilder();
        foreach (Things list in lives)
        {
            if (!Regex.IsMatch(source, $@"\bstatic\s+{list.Type}\s+born\s*\(\s*inout\s+Birth\s+\w+\s*\)"))
                throw new BuildProblem(source.IndexOf(list.Name, System.StringComparison.Ordinal),
                    $"{list.Name} makes each life with {list.Type}.born: give {list.Type} a static {list.Type} born(inout Birth b).");
            string? ages = AgedIn(text, declared.Where(each => !each.Draw && each.Over == list).Select(each => each.Name));
            if (ages is null)
            {
                text = CalledFirst(text, $"{list.Name}_lives");
                made.Append($"[Pass(over: {list.Size})]\nvoid {list.Name}_lives(uint index)\n{{\n{Ageing(list)}}}\n\n");
            }

            int aged = declared.FindIndex(each => each.Name == ages);
            if (aged >= 0)
                declared[aged] = declared[aged] with { Ages = true };
        }

        foreach (Declared each in declared)
            made.Append(each.Draw ? DrawOf(each) : PassOf(each));
        return made.Length == 0 ? text : $"{text}\n#line 1 \"{Label}\"\n{made}";
    }

    /// <summary><see cref="Lower(string)"/>, its problems worded as Slang's errors are, at their file and line in <paramref name="name"/>.</summary>
    public static string Lower(string name, string source)
    {
        try
        {
            return Lower(source);
        }
        catch (BuildProblem problem)
        {
            throw new InvalidOperationException($"{SlangShaders.Where(name, source, problem.Index)}: error: {problem.Message}");
        }
    }

    /// <summary>Every sized list and every <c>Lives</c> the stack declares, by name.</summary>
    internal static Dictionary<string, Things> ListsOf(string source)
    {
        var lists = new Dictionary<string, Things>();
        foreach (Match list in ListDeclaration().Matches(source))
        {
            Match size = SizeAttribute().Match(list.Groups["attrs"].Value);
            bool lives = list.Groups["kind"].Value == "Lives";
            if (!size.Success)
            {
                if (lives)
                    throw new BuildProblem(list.Index, $"{list.Groups["name"].Value} says how many it holds: [Size(n)] Lives<{list.Groups["type"].Value}> {list.Groups["name"].Value};.");
                continue;
            }

            lists[list.Groups["name"].Value] = new Things(list.Groups["name"].Value, list.Groups["type"].Value, size.Groups["size"].Value.Trim(), lives);
        }

        return lists;
    }

    private static Declared Read(Match match, bool draw, Dictionary<string, Things> lists)
    {
        string name = match.Groups["name"].Value;
        var parameters = new List<Param>();
        foreach (string written in match.Groups["params"].Value.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
        {
            Match parameter = Parameter().Match(written);
            if (!parameter.Success)
                throw new BuildProblem(match.Index, $"{name}'s parameter '{written.Trim()}' isn't a thing of a list: write it as in|out|inout Type name.");
            string type = parameter.Groups["type"].Value, mode = parameter.Groups["mode"].Value;
            Mode kind = type switch
            {
                "uint" => Mode.Place,
                "Life" => Mode.Life,
                "ItemVertex" when draw => Mode.Vertex,
                _ => mode switch { "out" => Mode.Out, "inout" => Mode.InOut, _ => Mode.In },
            };
            if (kind is Mode.Place or Mode.Life && mode is "out" or "inout")
                throw new BuildProblem(match.Index, $"{name} reads its thing's {(kind == Mode.Life ? "life" : "place")}, never writes it: take it as {type} {parameter.Groups["name"].Value}.");
            parameters.Add(new Param(kind, type, parameter.Groups["name"].Value));
        }

        List<Param> things = [.. parameters.Where(p => p.Mode is Mode.In or Mode.Out or Mode.InOut)];
        if (draw && (parameters.Count(p => p.Mode == Mode.Vertex) != 1 || things.Any(p => p.Mode != Mode.In)))
            throw new BuildProblem(match.Index, $"{name} draws a thing: take it as it is and one ItemVertex, {name}(T thing, ItemVertex v).");
        if (things.Count != 1)
            throw new BuildProblem(match.Index, $"{name} runs for one thing of a list: give it one parameter of the list's type ({things.Count} now).");

        string? named = draw ? EachArgument().Match(match.Groups["args"].Value).Groups["list"].Value : match.Groups["list"].Value;
        Things over = OverOf(name, things[0].Type, named is { Length: > 0 } ? named : null, lists, match.Index);
        if (parameters.Any(p => p.Mode == Mode.Life) && !over.Lives)
            throw new BuildProblem(match.Index, $"{name} reads a Life, which only a Lives<{over.Type}> keeps; {over.Name} is a List.");
        string args = draw ? EachArgument().Replace(match.Groups["attrs"].Value, "") : "";
        if (draw && Regex.IsMatch(args, @"\bcopies\s*:"))
            throw new BuildProblem(match.Index, $"{name} is drawn once for each of {over.Name}: each: says how many, so it takes no copies:.");
        return new Declared(name, match.Index, draw, args, over, [.. parameters]);
    }

    /// <summary>The list <paramref name="name"/> runs over: <paramref name="named"/>, or the one sized list holding <paramref name="type"/>.</summary>
    internal static Things OverOf(string name, string type, string? named, Dictionary<string, Things> lists, int at)
    {
        if (named is not null)
            return lists.TryGetValue(named, out Things? list) && list.Type == type ? list
                : throw new BuildProblem(at, list is null
                    ? $"{name} runs over {named}, which isn't a [Size(n)] List or Lives the stack declares."
                    : $"{named} holds {list.Type}, but {name} takes a {type}.");
        List<Things> holding = [.. lists.Values.Where(list => list.Type == type)];
        return holding.Count == 1 ? holding[0]
            : throw new BuildProblem(at, holding.Count == 0
                ? $"{name} takes a {type}, but no [Size(n)] List<{type}> or Lives<{type}> holds one."
                : $"{holding.Count} lists hold {type} ({string.Join(", ", holding.Select(list => list.Name))}): name the one, [Each({holding[0].Name})].");
    }

    /// <summary>
    /// The pass among <paramref name="names"/> the graph calls first, if it calls it once and at its top level, so its
    /// thread may age the thing; null when none is called that way.
    /// </summary>
    private static string? AgedIn(string text, IEnumerable<string> names)
    {
        Match entry = GraphEntry().Match(text);
        if (!entry.Success)
            return null;
        int open = entry.Index + entry.Length - 1;
        string graph = text[open..BuildText.Matching(text, open)];
        (string Name, int At)? first = null;
        foreach (string name in names)
            if (Regex.Match(graph, $@"\b{name}\s*\(") is { Success: true } call && (first is null || call.Index < first.Value.At))
                first = (name, call.Index);
        if (first is not { } called || Regex.Matches(graph, $@"\b{called.Name}\s*\(").Count != 1)
            return null;

        // A loop's header holds semicolons of its own: read it as the word alone.
        string before = Regex.Replace(graph[..called.At], @"\b(for|while|if)\s*\((?>[^()]+|\((?<d>)|\)(?<-d>))*\)", "$1 ");
        int depth = before.Count(c => c == '{') - before.Count(c => c == '}');
        string statement = before[(before.LastIndexOfAny([';', '{', '}']) + 1)..];
        return depth == 1 && !Regex.IsMatch(statement, @"\b(for|if|else|while)\b") ? called.Name : null;
    }

    /// <summary><paramref name="text"/> with <paramref name="pass"/> called first in its graph, on the graph's own line.</summary>
    private static string CalledFirst(string text, string pass)
    {
        Match entry = GraphEntry().Match(text);
        return entry.Success ? text.Insert(entry.Index + entry.Length, $" {pass}();") : text;
    }

    /// <summary>
    /// One thing's ageing, in a pass whose place is <c>index</c>: a life never lived is made and waits a random share of
    /// its length, so they don't all start at once; one whose age runs out is born again. Leaves its life in <c>life</c>.
    /// </summary>
    private static string Ageing(Things list) => $$"""
            Life life = {{list.Name}}_lives[index];
            if (life.births == 0 || life.age + dt >= life.lasts)
            {
                Birth birth = Birth(index, life.births + 1);
                {{list.Items}}[index] = {{list.Type}}.born(birth);
                float waits = life.births == 0 ? random(uint3(index, 0, 0)) * birth.lasts : 0;
                life.births = birth.births;
                life.lasts = max(birth.lasts, 1e-4);
                life.age = -waits;
            }
            else
                life.age += dt;
            {{list.Name}}_lives[index] = life;

        """;

    private static string PassOf(Declared each)
    {
        var code = new StringBuilder($"[Pass(over: {each.Over.Size})]\nvoid {each.Name}(uint index)\n{{\n");
        if (each.Ages)
            code.Append(Ageing(each.Over));
        else if (each.Over.Lives)
            code.Append($"    Life life = {each.Over.Name}_lives[index];\n");
        if (each.Over.Lives)
            code.Append("    if (!life.alive) return;\n");

        Param thing = each.Params.First(p => p.Mode is Mode.In or Mode.Out or Mode.InOut);
        code.Append(thing.Mode == Mode.Out ? $"    {thing.Type} {thing.Name};\n" : $"    {thing.Type} {thing.Name} = {each.Over.Items}[index];\n");
        code.Append($"    {BodyName(each.Name)}({string.Join(", ", each.Params.Select(p => p.Mode switch
        {
            Mode.Place => "index",
            Mode.Life => "life",
            _ => p.Name,
        }))});\n");
        if (thing.Mode != Mode.In)
            code.Append($"    {each.Over.Items}[index] = {thing.Name};\n");
        return code.Append("}\n\n").ToString();
    }

    private static string DrawOf(Declared each)
    {
        string vertex = each.Params.First(p => p.Mode == Mode.Vertex).Name;
        // copies: goes last, as a draw writes it.
        string attrs = Regex.Replace(Regex.Replace(each.Args, @"\[\s*Draw\s*\((?<args>[^\]]*?)\s*,?\s*\)\s*\]",
            match => $"[Draw({match.Groups["args"].Value}{(match.Groups["args"].Length > 0 ? ", " : "")}copies: {each.Over.Size})]"), @"\(\s*,\s*", "(");
        var code = new StringBuilder($"{Regex.Replace(attrs, @"\s+", " ").Trim()}\nItemVertex {each.Name}(ItemVertex {vertex})\n{{\n");
        if (each.Over.Lives)
        {
            // A thing not living this frame folds its quad onto one point: it draws nothing.
            code.Append($"    Life life = {each.Over.Name}_lives[copy];\n");
            code.Append($"    if (!life.alive)\n    {{\n        {vertex}.position = {vertex}.rest.position;\n        return {vertex};\n    }}\n");
        }

        code.Append($"    return {BodyName(each.Name)}({string.Join(", ", each.Params.Select(p => p.Mode switch
        {
            Mode.Place => "copy",
            Mode.Life => "life",
            Mode.Vertex => vertex,
            _ => $"{each.Over.Items}[copy]",
        }))});\n");
        return code.Append("}\n\n").ToString();
    }

    private static string BodyName(string name) => name + "Each";

    /// <summary>Spaces as long as <paramref name="text"/>, its line breaks kept: every place after it stays put.</summary>
    internal static string Blank(string text) => Regex.Replace(text, @"[^\n]", " ");
}
