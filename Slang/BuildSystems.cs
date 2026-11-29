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
/// Either is still one dispatch: its one workgroup loops the levels, with a barrier between them.</item>
/// <item><c>[System(…, parents)]</c>: only the rows with children, a thread a row, as <c>[Rows]</c>' <c>parents:</c> lists
/// them (<c>bool parentAt(uint level, uint g, out Row row)</c>).</item>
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

    [GeneratedRegex(@"^\s*(?<parent>\[\s*Parent\s*\]\s*)?(?:(?<mode>in|out|inout)\s+)?(?<type>\w+)\s+(?<name>\w+)\s*$")]
    private static partial Regex Parameter();

    private enum Mode { In, Out, InOut, Row, Parent, Children }

    private enum Walk { None, Downwards, Upwards }

    private sealed record Param(Mode Mode, string Type, string Name, string? List);

    internal sealed record Rows(string Function, string Over, string? Levels, string? Parent, string? Depth, string? Children, string? Next,
        string? Parents);

    private sealed record Declared(string Name, int Index, Walk Walk, bool OverParents, Param[] Params, string[] With, string[] Without);

    /// <summary>The threads of the one workgroup that walks a tree.</summary>
    private const int WalkThreads = 64;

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

        string text = RowSugar.Apply(lowered.ToString(), lists, rows);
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
            args.GetValueOrDefault("children"), args.GetValueOrDefault("next"), args.GetValueOrDefault("parents"));
    }

    private static Declared Read(Match match, Dictionary<string, List<string>> lists)
    {
        Walk walk = Walk.None;
        bool overParents = false;
        List<string> with = [], without = [];
        foreach (Match attribute in SystemAttribute().Matches(match.Groups["attrs"].Value))
        {
            string[] args = [.. attribute.Groups["args"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            switch (attribute.Groups["kind"].Value)
            {
                case "System":
                    walk = args.Contains("downwards") ? Walk.Downwards : args.Contains("upwards") ? Walk.Upwards : Walk.None;
                    overParents = args.Contains("parents");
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

        if (overParents && walk == Walk.None)
            throw new BuildProblem(match.Index, $"{match.Groups["name"].Value} runs over the rows with children: say which way it walks the tree, [System(upwards, parents)] or [System(downwards, parents)].");
        if (parameters.Any(p => p.Mode == Mode.Parent) && walk != Walk.Downwards)
            throw new BuildProblem(match.Index, $"{match.Groups["name"].Value} reads its parent's columns: make it [System(downwards)], so parents are written first.");
        return new Declared(match.Groups["name"].Value, match.Index, walk, overParents, [.. parameters], [.. with], [.. without]);
    }

    /// <summary>The one list holding <paramref name="type"/>: that component's column.</summary>
    private static string ListOf(string type, Dictionary<string, List<string>> lists, int at) =>
        lists.TryGetValue(type, out List<string>? names) && names.Count == 1 ? names[0]
            : throw new BuildProblem(at, names is null
                ? $"{type} has no column: declare a List<{type}>."
                : $"{type} has {names.Count} columns ({string.Join(", ", names)}): a component type names one list.");

    /// <summary>
    /// A system's pass. One walking the tree is a single dispatch of a single workgroup that loops over the levels itself,
    /// its threads sharing each level's rows with a barrier before the next: a dispatch a level cost a GPU barrier each,
    /// far more than the work in one, on trees as deep and narrow as a UI's.
    /// </summary>
    private static string Pass(Declared system, Rows rows)
    {
        var code = new StringBuilder();
        string body = system.Name + "Row";
        if (system.Walk == Walk.None)
            code.Append($"[Pass(over: {rows.Over})]\nvoid {system.Name}(uint index)\n{{\n    Row row;\n    if (!{rows.Function}(index, row)) return;\n");
        else
        {
            if (rows.Levels is null || rows.Depth is null || rows.Parent is null)
                throw new BuildProblem(system.Index, $"{system.Name} walks the tree: [Rows] names its levels:, depth: and parent:.");
            if (system.OverParents && rows.Parents is null)
                throw new BuildProblem(system.Index, $"{system.Name} runs over the rows with children: [Rows] names parents:.");
            string level = system.Walk == Walk.Downwards ? "step" : $"{rows.Levels} - 1 - step";
            code.Append($"[Pass({WalkThreads}, groups: 1)]\nvoid {system.Name}(uint thread)\n{{\n");
            if (!system.OverParents)
                code.Append(Warm(system, rows));
            code.Append($"    for (uint step = 0; step < {rows.Levels}; step++)\n    {{\n");
            if (system.OverParents)
                code.Append($"        Row row;\n        for (uint g = thread; {rows.Parents}({level}, g, row); g += {WalkThreads}) {body}(row);\n");
            else
                code.Append($"        for (uint index = thread; index < {rows.Over}; index += {WalkThreads}) {body}(index, {level});\n");
            code.Append("        AllMemoryBarrierWithGroupSync();\n    }\n}\n\n");
            if (system.OverParents)
                code.Append($"void {body}(Row row)\n{{\n    uint index = row.index;\n");
            else
            {
                code.Append($"void {body}(uint index, uint level)\n{{\n    Row row;\n    if (!{rows.Function}(index, row)) return;\n");
                code.Append($"    if ({rows.Depth}(row) != level) return;\n");
            }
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
            code.Append($"    {p.List}[index] = {p.Name};\n");
        code.Append("}\n\n");
        return code.ToString();
    }

    /// <summary>
    /// Every row's columns touched by all the walk's threads at once, before it starts. Its levels' reads wait on one
    /// another, and one that misses the cache takes several times as long as one that doesn't.
    /// </summary>
    private static string Warm(Declared system, Rows rows)
    {
        var code = new StringBuilder();
        code.Append($"    uint warmth = 0;\n    for (uint index = thread; index < {rows.Over}; index += {WalkThreads})\n    {{\n");
        code.Append($"        Row row;\n        if (!{rows.Function}(index, row)) continue;\n        warmth += {rows.Depth}(row) + {rows.Parent}(row);\n");
        // Only the pointer compile can read a list's first word whatever its element is.
        code.Append("#ifdef XANADU_LIST_POINTERS\n");
        foreach (string list in system.Params.Where(p => p.List is not null).Select(p => p.List!).Concat(system.With).Concat(system.Without).Distinct())
            code.Append($"        warmth += *(uint*)(uint64_t({list} + index));\n");
        code.Append("#endif\n");
        // Never true: it only keeps the reads.
        code.Append("    }\n    if (warmth == 0xDEADBEEFu) DeviceMemoryBarrier();\n    AllMemoryBarrierWithGroupSync();\n");
        return code.ToString();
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
