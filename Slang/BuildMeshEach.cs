using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Mesh draws written for what they draw, not for a thread (Docs/render-graph.md "Each"): before a stack compiles,
/// <c>[MeshDraw(each: grid(8, 6), count: starsIn, shade: look)] mesh.Star&lt;6&gt; star(Cell c, uint nth)</c> becomes a
/// plain <c>[MeshDraw(13, 12, shade: look, task: star_count, copies: 48)] MeshPart star(MeshPart m)</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A function handing back a shape (an <c>IMeshShape</c>: <c>mesh.Star&lt;N&gt;</c>, <c>mesh.Polygon&lt;N&gt;</c>,
/// <c>mesh.Ring&lt;N&gt;</c>, <c>mesh.Quad</c>, or one of the stack's own) gets the draw's sizes from the shape's
/// <c>CORNERS</c> and <c>TRIANGLES</c>, and each thread takes its corner and triangle (<c>MeshPart.shaped</c>). One
/// handing back <c>MeshPart</c> takes <c>MeshPart m</c> and places corners itself.</item>
/// <item><c>each: grid(w, h)</c> draws a copy for every cell (<c>Cell c</c>); <c>each: list</c> one for every thing of a
/// <c>[Size(n)] List</c> or <c>Lives</c> (the thing, and a <c>Life</c>), the dead dropped before the mesh stage.</item>
/// <item><c>count: f</c> asks <c>uint f(…)</c>, taking the same parameters, how many of a copy to draw (0 drops it):
/// a task stage. <c>uint nth</c> says which of them this is; any other <c>uint</c> is the copy's number.</item>
/// </list>
/// </remarks>
public static partial class BuildMeshEach
{
    /// <summary>The label the generated draws' lines carry in Slang's errors.</summary>
    public const string Label = "mesh each (generated)";

    [GeneratedRegex(@"(?<attrs>\[\s*MeshDraw\s*(?:\((?<args>[^\]]*)\))?\s*\](?:\s*\[[^\]]*\])*)\s*(?<type>(?:\w+\.)?\w+(?:\s*<[^<>()]*>)?)\s+(?<name>\w+)\s*\((?<params>[^)]*)\)")]
    private static partial Regex MeshDeclaration();

    [GeneratedRegex(@"\[\s*MeshDraw\s*(?:\([^\]]*\))?\s*\]")]
    private static partial Regex MeshAttribute();

    [GeneratedRegex(@"^\s*(?<type>\w+)\s+(?<name>\w+)\s*$")]
    private static partial Regex Parameter();

    [GeneratedRegex(@"^grid\s*\(\s*(?<w>[^,()]+)\s*,\s*(?<h>[^,()]+)\s*\)$")]
    private static partial Regex Grid();

    [GeneratedRegex(@"^(?:(?<space>\w+)\.)?(?<shape>\w+)(?:\s*<\s*(?<n>[^<>]+?)\s*>)?$")]
    private static partial Regex ShapeType();

    private enum Mode { Part, Cell, Life, Nth, Place, Thing }

    private sealed record Param(Mode Mode, string Type, string Name);

    /// <summary>What a mesh draw runs over: the grid it lays out (<c>w × h</c>), or a list.</summary>
    private sealed record Over(string? Width, string? Height, BuildEach.Things? List)
    {
        public string Copies => List?.Size ?? $"{Width} * {Height}";
    }

    /// <summary>
    /// <paramref name="source"/> with every mesh draw written for what it draws lowered after its last line; unchanged
    /// when it has none. A problem throws a <see cref="BuildProblem"/> at its place.
    /// </summary>
    public static string Lower(string source)
    {
        List<Match> found = [.. MeshDeclaration().Matches(source).Cast<Match>().Where(Sugared)];
        if (found.Count == 0)
            return source;

        Dictionary<string, BuildEach.Things> lists = BuildEach.ListsOf(source);
        var constants = new BuildConstants(BuildText.Blank(source));
        var lowered = new StringBuilder(source);
        var made = new List<string>();
        foreach (Match match in Enumerable.Reverse(found))
        {
            made.Insert(0, Made(match, source, lists, constants));
            Group name = match.Groups["name"], attrs = match.Groups["attrs"];
            lowered.Remove(name.Index, name.Length).Insert(name.Index, name.Value + "Each");
            lowered.Remove(attrs.Index, attrs.Length).Insert(attrs.Index, BuildEach.Blank(attrs.Value));
        }

        return $"{lowered}\n#line 1 \"{Label}\"\n{string.Concat(made)}";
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

    /// <summary>A mesh draw this lowers: it hands back a shape, or runs over each: or count:.</summary>
    private static bool Sugared(Match match) =>
        match.Groups["type"].Value != "MeshPart" || Regex.IsMatch(match.Groups["args"].Value, @"\b(each|count)\s*:");

    private static string Made(Match match, string source, Dictionary<string, BuildEach.Things> lists, BuildConstants constants)
    {
        string name = match.Groups["name"].Value, type = match.Groups["type"].Value;
        int at = match.Index;
        List<string> sizes = [];
        var named = new List<(string Key, string Value)>();
        foreach (string arg in TopLevel(match.Groups["args"].Value))
        {
            int colon = arg.IndexOf(':');
            if (colon < 0)
                sizes.Add(arg);
            else
                named.Add((arg[..colon].Trim(), arg[(colon + 1)..].Trim()));
        }

        string? Take(string key)
        {
            int k = named.FindIndex(n => n.Key == key);
            if (k < 0)
                return null;
            string value = named[k].Value;
            named.RemoveAt(k);
            return value;
        }

        string? each = Take("each"), count = Take("count"), copies = Take("copies");
        if (each is not null && copies is not null)
            throw new BuildProblem(at, $"{name} is drawn once for each of {each}: each: says how many, so it takes no copies:.");
        if (count is not null && named.Exists(n => n.Key == "task"))
            throw new BuildProblem(at, $"{name}'s count: is its task stage: it takes no task: as well.");

        Param[] parameters = Read(name, match.Groups["params"].Value, at, part: type == "MeshPart");
        BuildEach.Things? thing = null;
        Over? over = null;
        if (each is not null)
        {
            Match grid = Grid().Match(each);
            Param? held = parameters.FirstOrDefault(p => p.Mode == Mode.Thing);
            over = grid.Success ? new Over(grid.Groups["w"].Value.Trim(), grid.Groups["h"].Value.Trim(), null)
                : new Over(null, null, thing = BuildEach.OverOf(name, held?.Type ?? "", each, lists, at));
        }

        Check(name, parameters, over, at);
        var code = new StringBuilder();
        string? task = named.Find(n => n.Key == "task").Value;
        if (count is not null || thing is { Lives: true })
        {
            task = $"{name}_count";
            code.Append($"uint {task}()\n{{\n");
            if (thing is { Lives: true })
                code.Append($"    if (!{thing.Name}_lives[copy].alive) return 0;\n");
            if (count is null)
                code.Append("    return 1;\n}\n\n");
            else
            {
                Match asked = Regex.Match(source, $@"\buint\s+{count}\s*\((?<params>[^)]*)\)");
                if (!asked.Success)
                    throw new BuildProblem(at, $"{name} counts its copies with {count}: declare uint {count}(…), taking what {name} takes.");
                Param[] counted = Read(count, asked.Groups["params"].Value, asked.Index, part: false);
                if (counted.Any(p => p.Mode == Mode.Nth))
                    throw new BuildProblem(asked.Index, $"{count} says how many of a copy there are, so it has no nth.");
                Check(count, counted, over, asked.Index);
                code.Append($"    return {count}({Arguments(counted, over, null)});\n}}\n\n");
            }
        }
        else if (parameters.Any(p => p.Mode == Mode.Nth))
            throw new BuildProblem(at, $"{name}'s nth counts the copies count: asks for: give it count: as well.");

        if (type != "MeshPart")
        {
            if (sizes.Count > 0)
                throw new BuildProblem(at, $"{name} draws a {type}, which says its own corners and triangles: give [MeshDraw] no sizes.");
            (long corners, long triangles) = ShapeSizes(type, source, constants, at);
            sizes = [corners.ToString(), triangles.ToString()];
        }

        named.RemoveAll(n => n.Key == "task");
        List<string> args = [.. sizes, .. named.Select(n => $"{n.Key}: {n.Value}")];
        if (task is not null)
            args.Add($"task: {task}");
        if ((over?.Copies ?? copies) is { } n)
            args.Add($"copies: {n}");
        string attrs = MeshAttribute().Replace(Regex.Replace(match.Groups["attrs"].Value, @"\s+", " ").Trim(), $"[MeshDraw({string.Join(", ", args)})]", 1);
        string call = $"{name}Each({Arguments(parameters, over, "m")})";
        code.Append($"{attrs}\nMeshPart {name}(MeshPart m)\n{{\n    return {(type == "MeshPart" ? call : $"m.shaped({call})")};\n}}\n\n");
        return code.ToString();
    }

    private static Param[] Read(string name, string written, int at, bool part)
    {
        var parameters = new List<Param>();
        foreach (string one in written.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
        {
            Match parameter = Parameter().Match(one);
            if (!parameter.Success)
                throw new BuildProblem(at, $"{name}'s parameter '{one.Trim()}' isn't what a mesh draw hands on: Cell, a list's thing, Life, uint nth, uint or MeshPart.");
            string type = parameter.Groups["type"].Value, called = parameter.Groups["name"].Value;
            parameters.Add(new Param(type switch
            {
                "MeshPart" when part => Mode.Part,
                "Cell" => Mode.Cell,
                "Life" => Mode.Life,
                "uint" => called == "nth" ? Mode.Nth : Mode.Place,
                _ => Mode.Thing,
            }, type, called));
        }

        if (part != parameters.Any(p => p.Mode == Mode.Part))
            throw new BuildProblem(at, part ? $"{name} places corners itself: take MeshPart m and hand it back." : $"{name} hands back a shape, so it takes no MeshPart.");
        return [.. parameters];
    }

    /// <summary>Each parameter has what it reads: a Cell a grid, a thing or Life a list.</summary>
    private static void Check(string name, Param[] parameters, Over? over, int at)
    {
        if (parameters.Any(p => p.Mode == Mode.Cell) && over is not { List: null })
            throw new BuildProblem(at, $"{name} takes a Cell: lay a grid over the box with each: grid(across, down).");
        if (parameters.FirstOrDefault(p => p.Mode == Mode.Thing) is { } thing && over?.List?.Type != thing.Type)
            throw new BuildProblem(at, $"{name} takes a {thing.Type}: draw it once for each of a list holding them, each: list.");
        if (parameters.Any(p => p.Mode == Mode.Life) && over?.List is not { Lives: true })
            throw new BuildProblem(at, $"{name} reads a Life, which only a Lives keeps: each: one.");
    }

    private static string Arguments(Param[] parameters, Over? over, string? part) =>
        string.Join(", ", parameters.Select(p => p.Mode switch
        {
            Mode.Part => part!,
            Mode.Cell => $"Cell(copy, uint2({over!.Width}, {over.Height}), boxSize)",
            Mode.Life => $"{over!.List!.Name}_lives[copy]",
            Mode.Nth => "launch",
            Mode.Place => "copy",
            _ => $"{over!.List!.Items}[copy]",
        }));

    /// <summary>The corners and triangles of shape <paramref name="type"/>: the stack's own, else the library's.</summary>
    private static (long, long) ShapeSizes(string type, string source, BuildConstants constants, int at)
    {
        Match written = ShapeType().Match(type);
        string shape = written.Groups["shape"].Value;
        foreach ((string code, BuildConstants? own) in new[] { (BuildText.Blank(source), (BuildConstants?)null) }
                     .Concat(StackLibrary.Named(written.Groups["space"].Success ? written.Groups["space"].Value : "mesh") is { } library
                         ? [(library.Code, (BuildConstants?)new BuildConstants(library.Code))] : []))
        {
            Match declared = Regex.Match(code, $@"\bstruct\s+{shape}\s*(?:<\s*let\s+(?<param>\w+)\s*:\s*\w+\s*>)?\s*:[^{{]*\bIMeshShape\b[^{{]*\{{");
            if (!declared.Success)
                continue;
            int open = declared.Index + declared.Length - 1;
            string body = code[open..BuildText.Matching(code, open)];
            BuildValue? n = written.Groups["n"].Success ? BuildPasses.Evaluate(BuildPasses.ParseAt(written.Groups["n"].Value, at), at, constants.Of) : null;
            if (declared.Groups["param"].Success != n is not null)
                throw new BuildProblem(at, n is null ? $"{shape} says how many: {shape}<n>." : $"{shape} takes no count: drop the <…>.");
            BuildValue? Lookup(string word) => word == declared.Groups["param"].Value ? n : own?.Of(word) ?? constants.Of(word);
            long Size(string part) =>
                Regex.Match(body, $@"\b{part}\s*=\s*(?<e>[^;]+);") is { Success: true } size
                && BuildPasses.Evaluate(BuildPasses.ParseAt(size.Groups["e"].Value, at), at, Lookup) is { Whole: true } value
                    ? value.Long
                    : throw new BuildProblem(at, $"{shape} says how many corners and triangles it has: static const uint CORNERS = …; and TRIANGLES.");
            return (Size("CORNERS"), Size("TRIANGLES"));
        }

        throw new BuildProblem(at, $"{type} isn't a mesh shape: hand back MeshPart, or a shape such as mesh.Star<5> (an IMeshShape).");
    }

    /// <summary>The comma-separated parts of <paramref name="args"/> outside parentheses, trimmed.</summary>
    private static IEnumerable<string> TopLevel(string args)
    {
        int depth = 0, start = 0;
        for (int i = 0; i <= args.Length; i++)
        {
            if (i == args.Length || args[i] == ',' && depth == 0)
            {
                if (args[start..i].Trim() is { Length: > 0 } part)
                    yield return part;
                start = i + 1;
            }
            else if (args[i] == '(')
                depth++;
            else if (args[i] == ')')
                depth--;
        }
    }
}
