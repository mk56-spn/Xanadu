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
/// <item>The list is a <c>[Size(n)] List&lt;T&gt;</c>, found by the parameter's type, or named when two hold it:
/// <c>[Each(sparks)]</c>. Things that are born and die are the world's entities instead (xanadu.world).</item>
/// <item>A <c>uint</c> parameter is the thing's place.</item>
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

    [GeneratedRegex(@"(?<attrs>(?:\[[^\]]*\]\s*)*)\b(?<kind>List)\s*<\s*(?<type>\w+)\s*>\s+(?<name>\w+)\s*;")]
    private static partial Regex ListDeclaration();

    [GeneratedRegex(@"\[\s*Size\s*\((?<size>[^\]]*)\)\s*\]")]
    private static partial Regex SizeAttribute();

    [GeneratedRegex(@"\beach\s*:\s*(?<list>\w+)\s*,?\s*")]
    private static partial Regex EachArgument();

    [GeneratedRegex(@"^\s*(?:(?<mode>in|out|inout)\s+)?(?<type>\w+)\s+(?<name>\w+)\s*$")]
    private static partial Regex Parameter();

    private enum Mode { In, Out, InOut, Place, Vertex }

    private sealed record Param(Mode Mode, string Type, string Name);

    /// <summary>A list things are run over: its name, what it holds and its size as written.</summary>
    internal sealed record Things(string Name, string Type, string Size)
    {
        /// <summary>The list holding the things themselves.</summary>
        public string Items => Name;
    }

    private sealed record Declared(string Name, int Index, bool Draw, string Args, Things Over, Param[] Params);

    /// <summary>
    /// <paramref name="source"/> with every <c>[Each]</c> and <c>[Draw(each:)]</c> lowered after its last line; unchanged
    /// when it has none. A problem throws a <see cref="BuildProblem"/> at its place.
    /// </summary>
    public static string Lower(string source)
    {
        List<Match> passes = [.. EachDeclaration().Matches(source).Cast<Match>()], draws = [.. EachDraw().Matches(source).Cast<Match>()];
        if (passes.Count == 0 && draws.Count == 0)
            return source;
        Dictionary<string, Things> lists = ListsOf(source);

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

    /// <summary>Every sized list the stack declares, by name.</summary>
    internal static Dictionary<string, Things> ListsOf(string source)
    {
        var lists = new Dictionary<string, Things>();
        foreach (Match list in ListDeclaration().Matches(source))
        {
            Match size = SizeAttribute().Match(list.Groups["attrs"].Value);
            if (size.Success)
                lists[list.Groups["name"].Value] = new Things(list.Groups["name"].Value, list.Groups["type"].Value, size.Groups["size"].Value.Trim());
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
                "ItemVertex" when draw => Mode.Vertex,
                _ => mode switch { "out" => Mode.Out, "inout" => Mode.InOut, _ => Mode.In },
            };
            if (kind is Mode.Place && mode is "out" or "inout")
                throw new BuildProblem(match.Index, $"{name} reads its thing's place, never writes it: take it as {type} {parameter.Groups["name"].Value}.");
            parameters.Add(new Param(kind, type, parameter.Groups["name"].Value));
        }

        List<Param> things = [.. parameters.Where(p => p.Mode is Mode.In or Mode.Out or Mode.InOut)];
        if (draw && (parameters.Count(p => p.Mode == Mode.Vertex) != 1 || things.Any(p => p.Mode != Mode.In)))
            throw new BuildProblem(match.Index, $"{name} draws a thing: take it as it is and one ItemVertex, {name}(T thing, ItemVertex v).");
        if (things.Count != 1)
            throw new BuildProblem(match.Index, $"{name} runs for one thing of a list: give it one parameter of the list's type ({things.Count} now).");

        string? named = draw ? EachArgument().Match(match.Groups["args"].Value).Groups["list"].Value : match.Groups["list"].Value;
        Things over = OverOf(name, things[0].Type, named is { Length: > 0 } ? named : null, lists, match.Index);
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
                    ? $"{name} runs over {named}, which isn't a [Size(n)] List the stack declares."
                    : $"{named} holds {list.Type}, but {name} takes a {type}.");
        List<Things> holding = [.. lists.Values.Where(list => list.Type == type)];
        return holding.Count == 1 ? holding[0]
            : throw new BuildProblem(at, holding.Count == 0
                ? $"{name} takes a {type}, but no [Size(n)] List<{type}> holds one."
                : $"{holding.Count} lists hold {type} ({string.Join(", ", holding.Select(list => list.Name))}): name the one, [Each({holding[0].Name})].");
    }

    private static string PassOf(Declared each)
    {
        var code = new StringBuilder($"[Pass(over: {each.Over.Size})]\nvoid {each.Name}(uint index)\n{{\n");

        Param thing = each.Params.First(p => p.Mode is Mode.In or Mode.Out or Mode.InOut);
        code.Append(thing.Mode == Mode.Out ? $"    {thing.Type} {thing.Name};\n" : $"    {thing.Type} {thing.Name} = {each.Over.Items}[index];\n");
        code.Append($"    {BodyName(each.Name)}({string.Join(", ", each.Params.Select(p => p.Mode switch
        {
            Mode.Place => "index",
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
        code.Append($"    return {BodyName(each.Name)}({string.Join(", ", each.Params.Select(p => p.Mode switch
        {
            Mode.Place => "copy",
            Mode.Vertex => vertex,
            _ => $"{each.Over.Items}[copy]",
        }))});\n");
        return code.Append("}\n\n").ToString();
    }

    private static string BodyName(string name) => name + "Each";

    /// <summary>Spaces as long as <paramref name="text"/>, its line breaks kept: every place after it stays put.</summary>
    internal static string Blank(string text) => Regex.Replace(text, @"[^\n]", " ");
}
