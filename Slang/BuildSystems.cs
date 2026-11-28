using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// ECS systems on the GPU (Docs/render-graph.md "Systems"): a <c>[System]</c> is written as a CPU system is, its
/// parameters the components it reads (<c>in</c>, the default), writes (<c>out</c>) or both (<c>inout</c>), each named by
/// its type, the one <c>List&lt;T&gt;</c> of that type being its column. Before a stack compiles, each becomes a
/// generated <c>[Pass]</c> over the rows the stack's <c>[Rows]</c> function names, which reads the columns, calls the
/// system and writes back what it wrote; the system's own body is left as written.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>[With(T)]</c> / <c>[Without(T)]</c>: only rows whose tag column <c>T</c> is non-zero / zero.</item>
/// <item><c>Row row</c>: the row itself, as the stack's <c>[Rows]</c> function made it.</item>
/// <item><c>[Parent] T above</c>: the parent row's <c>T</c>, or a default <c>T()</c> at the top.</item>
/// <item><c>[System(downwards)]</c>: run a tree level at a time from the top, so a parent's columns are written before its
/// children read them; <c>[System(upwards)]</c> from the deepest level up, so children are done before their parent.
/// Either's call in the graph becomes a loop over the levels.</item>
/// <item><c>[System(…, together)]</c>: a workgroup of <see cref="Lanes"/> a row instead of a thread, so a row with many
/// children shares them out (the stack's helpers sum, take the most of and walk them in order across the lanes).</item>
/// <item><c>Children children</c>: the row's children, walked with <c>foreach (Row child in children)</c>; any row's
/// components read and written with <c>child.Get&lt;T&gt;()</c>, <c>child.Set&lt;T&gt;(value)</c> and tested with
/// <c>child.Has&lt;T&gt;()</c> (<see cref="RowSugar"/>).</item>
/// </list>
/// The stack declares its rows once: <c>[Rows(over: count, levels: levels, parent: parentOf, depth: depthOf,
/// children: firstChild, next: nextSibling)] bool rowAt(uint index, out Row row)</c>; a <c>Row</c> has an <c>index</c>,
/// and <c>Row firstChild(Row parent)</c> / <c>Row nextSibling(Row child)</c> give one whose index is 0xFFFFFFFF for none.
/// </remarks>
public static partial class BuildSystems
{
    /// <summary>The label the generated passes' lines carry in Slang's errors.</summary>
    public const string Label = "systems (generated)";

    [GeneratedRegex(@"(?<attrs>(?:\[\s*(?:System|With|Without)\b[^\]]*\]\s*)+)void\s+(?<name>\w+)\s*\((?<params>[^)]*)\)")]
    private static partial Regex SystemDeclaration();

    [GeneratedRegex(@"\[\s*(?<kind>System|With|Without)\s*(?:\((?<args>[^)]*)\))?\s*\]")]
    private static partial Regex SystemAttribute();

    [GeneratedRegex(@"\[\s*Rows\s*\((?<args>[^)]*)\)\s*\]\s*bool\s+(?<name>\w+)\s*\(")]
    private static partial Regex RowsDeclaration();

    [GeneratedRegex(@"\[\s*Parent\s*\]")]
    private static partial Regex ParentMark();

    [GeneratedRegex(@"\bList\s*<\s*(?<type>\w+)\s*>\s+(?<name>\w+)\s*;")]
    private static partial Regex ListDeclaration();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)\s*\{")]
    private static partial Regex GraphEntry();

    [GeneratedRegex(@"^\s*(?<parent>\[\s*Parent\s*\]\s*)?(?:(?<mode>in|out|inout)\s+)?(?<type>\w+)\s+(?<name>\w+)\s*$")]
    private static partial Regex Parameter();

    private enum Mode { In, Out, InOut, Row, Parent, Children }

    private enum Walk { None, Downwards, Upwards }

    private sealed record Param(Mode Mode, string Type, string Name, string? List);

    internal sealed record Rows(string Function, string Over, string? Levels, string? Parent, string? Depth, string? Children, string? Next,
        string? Parents, string? Most);

    private sealed record Declared(string Name, int Index, Walk Walk, bool Together, Param[] Params, string[] With, string[] Without);

    /// <summary>The lanes of a <c>together</c> system's workgroup, one workgroup a row; the stack declares <c>static uint lane;</c>.</summary>
    public const int Lanes = 256;

    /// <summary>
    /// <paramref name="source"/> with every <c>[System]</c> lowered to a <c>[Pass]</c> after its last line; unchanged when
    /// it has none. A problem throws a <see cref="BuildProblem"/> at its place.
    /// </summary>
    public static string Lower(string source)
    {
        MatchCollection found = SystemDeclaration().Matches(source);
        List<Match> systems = [.. found.Where(match => SystemAttribute().Matches(match.Groups["attrs"].Value).Any(a => a.Groups["kind"].Value == "System"))];
        if (systems.Count == 0)
            return source;

        Rows rows = RowsOf(source, systems[0].Index);
        Dictionary<string, List<string>> lists = [];
        foreach (Match list in ListDeclaration().Matches(source))
        {
            if (!lists.TryGetValue(list.Groups["type"].Value, out List<string>? names))
                lists[list.Groups["type"].Value] = names = [];
            names.Add(list.Groups["name"].Value);
        }

        var lowered = new StringBuilder(source);
        var read = new List<Declared>();
        // Back to front, so each declaration's place stays where the parse found it.
        foreach (Match match in Enumerable.Reverse(systems))
        {
            Declared system = Read(match, lists);
            read.Add(system);
            Group attrs = match.Groups["attrs"], name = match.Groups["name"], parameters = match.Groups["params"];
            string written = ParentMark().Replace(parameters.Value, mark => Blank(mark.Value));
            lowered.Remove(parameters.Index, parameters.Length).Insert(parameters.Index, Regex.Replace(written, @"\bChildren\b", "Row"));
            lowered.Remove(name.Index, name.Length).Insert(name.Index, BodyName(system.Name));
            lowered.Remove(attrs.Index, attrs.Length).Insert(attrs.Index, Blank(attrs.Value));
        }

        Group rowsAttribute = RowsDeclaration().Match(lowered.ToString()) is { Success: true } declared ? declared.Groups[0] : throw new BuildProblem(0, "no [Rows]");
        int open = rowsAttribute.Value.IndexOf("bool", StringComparison.Ordinal);
        lowered.Remove(rowsAttribute.Index, open).Insert(rowsAttribute.Index, Blank(rowsAttribute.Value[..open]));

        string text = RowSugar.Apply(LoopLevels(lowered.ToString(), read, rows), lists, rows);
        var generated = new StringBuilder(text);
        generated.Append($"\n#line 1 \"{Label}\"\n");
        foreach (Declared system in Enumerable.Reverse(read))
            generated.Append(Pass(system, rows));
        return generated.ToString();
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

    private static Rows RowsOf(string source, int at)
    {
        MatchCollection found = RowsDeclaration().Matches(source);
        if (found.Count != 1)
            throw new BuildProblem(at, found.Count == 0
                ? "a [System] runs over the stack's rows: declare them once, [Rows(over: count)] bool rowAt(uint index, out Row row)."
                : "a stack declares its [Rows] once.");
        Dictionary<string, string> args = Arguments(found[0].Groups["args"].Value);
        return new Rows(found[0].Groups["name"].Value,
            args.TryGetValue("over", out string? over) ? over : throw new BuildProblem(found[0].Index, "[Rows] says what it runs over: over: a count."),
            args.GetValueOrDefault("levels"), args.GetValueOrDefault("parent"), args.GetValueOrDefault("depth"),
            args.GetValueOrDefault("children"), args.GetValueOrDefault("next"), args.GetValueOrDefault("parents"), args.GetValueOrDefault("most"));
    }

    private static Declared Read(Match match, Dictionary<string, List<string>> lists)
    {
        Walk walk = Walk.None;
        bool together = false;
        List<string> with = [], without = [];
        foreach (Match attribute in SystemAttribute().Matches(match.Groups["attrs"].Value))
        {
            string[] args = [.. attribute.Groups["args"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            switch (attribute.Groups["kind"].Value)
            {
                case "System":
                    walk = args.Contains("downwards") ? Walk.Downwards : args.Contains("upwards") ? Walk.Upwards : Walk.None;
                    together = args.Contains("together");
                    break;
                case "With":
                    with.AddRange(args.Select(tag => ListOf(tag, lists, match.Index)));
                    break;
                default:
                    without.AddRange(args.Select(tag => ListOf(tag, lists, match.Index)));
                    break;
            }
        }

        var parameters = new List<Param>();
        foreach (string written in match.Groups["params"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            Match parameter = Parameter().Match(written);
            if (!parameter.Success)
                throw new BuildProblem(match.Index, $"{match.Groups["name"].Value}'s parameter '{written.Trim()}' isn't a component: write it as [Parent] in|out|inout Type name.");
            string type = parameter.Groups["type"].Value, name = parameter.Groups["name"].Value;
            Mode mode = type == "Row" ? Mode.Row
                : type == "Children" ? Mode.Children
                : parameter.Groups["parent"].Success ? Mode.Parent
                : parameter.Groups["mode"].Value switch { "out" => Mode.Out, "inout" => Mode.InOut, _ => Mode.In };
            parameters.Add(new Param(mode, type, name, mode is Mode.Row or Mode.Children ? null : ListOf(type, lists, match.Index)));
        }

        if (together && walk == Walk.None)
            throw new BuildProblem(match.Index, $"{match.Groups["name"].Value} works through its children together: say which way it walks the tree, [System(upwards, together)] or [System(downwards, together)].");
        if (parameters.Any(p => p.Mode == Mode.Parent) && walk != Walk.Downwards)
            throw new BuildProblem(match.Index, $"{match.Groups["name"].Value} reads its parent's columns: make it [System(downwards)], so parents are written first.");
        return new Declared(match.Groups["name"].Value, match.Index, walk, together, [.. parameters], [.. with], [.. without]);
    }

    /// <summary>The one list holding <paramref name="type"/>: that component's column.</summary>
    private static string ListOf(string type, Dictionary<string, List<string>> lists, int at) =>
        lists.TryGetValue(type, out List<string>? names) && names.Count == 1 ? names[0]
            : throw new BuildProblem(at, names is null
                ? $"{type} has no column: declare a List<{type}>."
                : $"{type} has {names.Count} columns ({string.Join(", ", names)}): a component type names one list.");

    /// <summary>Each system walking the tree has its call in the graph as a loop over the levels: from the top (downwards) or the deepest (upwards).</summary>
    private static string LoopLevels(string text, List<Declared> systems, Rows rows)
    {
        if (!systems.Any(system => system.Walk != Walk.None))
            return text;
        Match entry = GraphEntry().Match(text);
        if (!entry.Success)
            return text;

        int end = Closing(text, entry.Index + entry.Length - 1);
        string graph = text[entry.Index..end];
        foreach (Declared system in systems.Where(system => system.Walk != Walk.None))
        {
            if (rows.Levels is null || rows.Depth is null || rows.Parent is null)
                throw new BuildProblem(system.Index, $"{system.Name} walks the tree: [Rows] names its levels:, depth: and parent:.");
            string level = system.Walk == Walk.Downwards ? "step" : $"{rows.Levels} - 1 - step";
            graph = Regex.Replace(graph, $@"\b{system.Name}\s*\(\s*\)\s*;",
                $"for (uint step = 0; step < {rows.Levels}; step++) {system.Name}({level});");
        }

        return text[..entry.Index] + graph + text[end..];
    }

    private static string Pass(Declared system, Rows rows)
    {
        var code = new StringBuilder();
        bool walks = system.Walk != Walk.None;
        string level = walks ? ", uint level" : "";
        // Together: a workgroup for each row with children at the level, its lanes sharing out the children; lane 0
        // writes the row's own.
        if (system.Together)
        {
            if (rows.Parents is null || rows.Most is null)
                throw new BuildProblem(system.Index, $"{system.Name} works through children together: [Rows] names parents: and most:.");
            code.Append($"[Pass({Lanes}, groups: {rows.Most})]\nvoid {system.Name}(uint thread{level})\n{{\n    lane = thread % {Lanes};\n");
            code.Append($"    Row row;\n    if (!{rows.Parents}(level, thread / {Lanes}, row)) return;\n    uint index = row.index;\n");
        }
        else
        {
            code.Append($"[Pass(over: {rows.Over})]\nvoid {system.Name}(uint index{level})\n{{\n");
            code.Append($"    Row row;\n    if (!{rows.Function}(index, row)) return;\n");
            if (walks)
                code.Append($"    if ({rows.Depth}(row) != level) return;\n");
        }
        foreach (string tag in system.With)
            code.Append($"    if ({tag}[index] == 0) return;\n");
        foreach (string tag in system.Without)
            code.Append($"    if ({tag}[index] != 0) return;\n");
        if (system.Params.Any(p => p.Mode == Mode.Parent))
            code.Append($"    uint above = {rows.Parent}(row);\n");

        var arguments = new List<string>();
        foreach (Param p in system.Params)
        {
            switch (p.Mode)
            {
                case Mode.Row or Mode.Children:
                    arguments.Add("row");
                    break;
                case Mode.In:
                    arguments.Add($"{p.List}[index]");
                    break;
                case Mode.Parent:
                    arguments.Add($"(above == 0xFFFFFFFFu ? {p.Type}() : {p.List}[above])");
                    break;
                case Mode.Out:
                    code.Append($"    {p.Type} {p.Name};\n");
                    arguments.Add(p.Name);
                    break;
                default:
                    code.Append($"    {p.Type} {p.Name} = {p.List}[index];\n");
                    arguments.Add(p.Name);
                    break;
            }
        }

        code.Append($"    {BodyName(system.Name)}({string.Join(", ", arguments)});\n");
        foreach (Param p in system.Params.Where(p => p.Mode is Mode.Out or Mode.InOut))
            code.Append(system.Together ? $"    if (lane == 0)\n        {p.List}[index] = {p.Name};\n" : $"    {p.List}[index] = {p.Name};\n");
        code.Append("}\n\n");
        return code.ToString();
    }

    /// <summary>Just past the brace closing the one at <paramref name="open"/>.</summary>
    private static int Closing(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
                depth++;
            else if (text[i] == '}' && --depth == 0)
                return i + 1;
        }

        return text.Length;
    }

    private static string BodyName(string name) => name + "System";

    /// <summary>Spaces as long as <paramref name="text"/>, its line breaks kept: every place after it stays put.</summary>
    private static string Blank(string text) => Regex.Replace(text, @"[^\n]", " ");

    private static Dictionary<string, string> Arguments(string args)
    {
        var said = new Dictionary<string, string>();
        foreach (string arg in args.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = arg.IndexOf(':');
            if (colon > 0)
                said[arg[..colon].Trim()] = arg[(colon + 1)..].Trim();
        }

        return said;
    }
}
