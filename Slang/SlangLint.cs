using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The editor's own warnings, for mistakes Slang doesn't report on code that
/// compiles. Each is a rule in <c>Docs/shader-style.md</c>, named in its message.
/// <list type="bullet">
/// <item>XS002: a whole-number division where a float is wanted, in SlangWholeDivision.cs.</item>
/// <item>XS003: a local declared without a value (<c>colour c;</c>) whose first
/// use reads it. Slang leaves locals as whatever was there, so the result is
/// noise. A first use that assigns it, or one of its fields (<c>c = …</c>,
/// <c>t.id = …</c>), is fine, and so is passing it alone to an <c>out</c> parameter
/// of a function the code declares (<c>map(uv, near, neighbor)</c>) or of Slang's own
/// (<c>InterlockedAdd(n[i], 1, before)</c>), which fills it. A struct's fields aren't locals.</item>
/// <item>XS004: <c>mouse</c> passed to <c>anchor</c>/<c>anchored</c>. Anchors are
/// fractions of the quad; <c>mouse</c> is pixels, so the shape lands far off the
/// stage. <c>move(mouse)</c> is what was meant.</item>
/// <item>XS005, XS006: shape work, in SlangLint.Cost.cs.</item>
/// <item>XS007: a parameter or local named like a function it's in the way of
/// (<c>float length</c>, then <c>length(d)</c> in its scope). A value can't be called,
/// so Slang says "no call operation found for type" at the call; the warning goes on
/// the name, where the fix is.</item>
/// <item>XS008: a <c>deform</c> that bends (<c>place</c>, <c>wave</c>,
/// <c>twist</c>, <c>bulge</c>, <c>sway</c>, <c>curl</c>, <c>jitter</c>)
/// with no <c>[Grid(columns, rows)]</c> on it. The shader tool's preview draws its
/// own grid, so it looks right there, but on a level item it has four corners and
/// the bend comes out flat. Not on a stack with systems: they need the quad uncut.</item>
/// <item>XS009: a <c>[Grid]</c> on the <c>deform</c> of a stack with a graph (systems, or a <c>Frame()</c>). They work on
/// the item's quad as it is placed; a grid is cut on the GPU, so they get no box to work in. A frame list's own
/// <c>[Grid(c, r)] float3 Place(GridPoint p)</c> is geometry, and right.</item>
/// <item>XS010: an <c>if</c> that could leave early, in SlangEarlyReturn.cs.</item>
/// <item>XS012: an enum's cases sharing a line, in SlangEnumCases.cs.</item>
/// </list>
/// Read as text, a statement at a time: no flow analysis, so a value set in
/// only one branch of an <c>if</c> before it is read isn't caught.
/// </summary>
public static partial class SlangLint
{
    [GeneratedRegex(@"\b([A-Za-z_]\w*)\s+([A-Za-z_]\w*(?:\s*,\s*[A-Za-z_]\w*)*)\s*;")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"^\s*(?:(?:\.\s*\w+)|(?:\[[^\]]*\]))*\s*=(?!=)")]
    private static partial Regex AssignedAfter();

    [GeneratedRegex(@"\.\s*anchor(?:ed)?\s*\(")]
    private static partial Regex AnchorCall();

    [GeneratedRegex(@"(?<![\w.])mouse\b")]
    private static partial Regex Mouse();

    /// <param name="typeNames">Types a local can be declared with: Slang's and the library's.</param>
    /// <param name="shapeCosts">Each shape's cost from the library's tags (<see cref="SlangHints.Costs"/>); without it the cost rules don't run.</param>
    public static List<SlangProblem> Check(string source, IReadOnlySet<string> typeNames, IReadOnlyDictionary<string, float>? shapeCosts = null)
    {
        string code = Blank(source);
        var problems = new List<SlangProblem>();
        int[] depth = Depths(code);
        foreach (Match match in Declaration().Matches(code))
        {
            // Inside a function only: file-level uniforms and statics are set by the host, a struct's fields by whoever makes one.
            if (depth[match.Index] == 0 || !typeNames.Contains(match.Groups[1].Value) || InTypeBody(code, match.Index))
                continue;
            int end = ScopeEnd(code, match.Index + match.Length);
            foreach ((int at, string name) in Names(match))
            {
                Match use = Regex.Match(code[(match.Index + match.Length)..end], $@"(?<![\w.]){Regex.Escape(name)}\b");
                if (!use.Success)
                    continue;
                int after = match.Index + match.Length + use.Index + use.Length;
                if (AssignedAfter().IsMatch(code[after..Math.Min(code.Length, after + 200)])
                    || OutArgument(code, match.Index + match.Length + use.Index, after))
                    continue;

                (int line, int column) = Place(code, at);
                problems.Add(new SlangProblem(
                    line, column,
                    $"XS003 · {name} is used before it has a value; give it one here ({match.Groups[1].Value} {name} = …)",
                    SlangSeverity.Warning, Rule: SlangRule.Unset));
            }
        }

        problems.AddRange(MouseAnchors(code));
        problems.AddRange(SlangWholeDivision.Check(code));
        problems.AddRange(HiddenFunctions(code, typeNames));
        problems.AddRange(GridlessBends(code));
        problems.AddRange(GriddedGraph(code));
        if (shapeCosts is { Count: > 0 }) problems.AddRange(ShapeCosts(code, shapeCosts));
        problems.AddRange(SlangMeshSplit.Check(source, shapeCosts));
        problems.AddRange(SlangEarlyReturn.Check(source));
        problems.AddRange(SlangEnumCases.Check(source));
        problems.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
        return problems;
    }

    /// <summary>A name followed by an optional generic list and a '(': where a function's header might start.</summary>
    [GeneratedRegex(@"\b([A-Za-z_]\w*)\s*(?:<[^<>(){};]*>)?\s*\(")]
    private static partial Regex NameThenParen();

    /// <summary>A local given a type and a name: <c>float l =</c>, <c>let d =</c>, <c>float2 a, b;</c>.</summary>
    [GeneratedRegex(@"\b([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*(?==(?!=)|;|,)")]
    private static partial Regex LocalName();

    private static readonly HashSet<string> NotFunctions = ["if", "for", "while", "switch", "return", "else"];

    /// <summary>Each function the code declares: its parameter list (inside the brackets) and its body (inside the braces).</summary>
    private static List<(int ParamsFrom, int ParamsTo, int BodyFrom, int BodyTo)> Functions(string code)
    {
        var functions = new List<(int, int, int, int)>();
        foreach (Match header in NameThenParen().Matches(code))
        {
            if (NotFunctions.Contains(header.Groups[1].Value) || !Regex.IsMatch(code[..header.Index], @"[\w>]\s+$"))
                continue;
            int open = header.Index + header.Length - 1, depth = 0, close = open;
            for (; close < code.Length; close++)
            {
                if (code[close] == '(')
                    depth++;
                else if (code[close] == ')' && --depth == 0)
                    break;
            }

            int brace = close + 1;
            while (brace < code.Length && char.IsWhiteSpace(code[brace]))
                brace++;
            if (brace < code.Length && code[brace] == '{')
                functions.Add((open + 1, close, brace + 1, ScopeEnd(code, brace + 1)));
        }

        return functions;
    }

    /// <summary>XS007: each parameter or local whose name is called as a function where it's in scope.</summary>
    private static IEnumerable<SlangProblem> HiddenFunctions(string code, IReadOnlySet<string> typeNames)
    {
        var functions = Functions(code);
        var names = new List<(int At, string Name, int From, int To)>();
        foreach ((int paramsFrom, int paramsTo, int bodyFrom, int bodyTo) in functions)
        {
            string list = code[paramsFrom..paramsTo];
            int depth = 0, start = 0;
            for (int i = 0; i <= list.Length; i++)
            {
                if (i < list.Length && list[i] is '(' or '<' or '[')
                    depth++;
                else if (i < list.Length && list[i] is ')' or '>' or ']')
                    depth--;
                else if (i == list.Length || (list[i] == ',' && depth == 0))
                {
                    string head = list[start..i].Split('=')[0];
                    Match name = Regex.Match(head, @"([A-Za-z_]\w*)\s*$");
                    if (name.Success && !typeNames.Contains(name.Groups[1].Value))
                        names.Add((paramsFrom + start + name.Groups[1].Index, name.Groups[1].Value, bodyFrom, bodyTo));
                    start = i + 1;
                }
            }
        }

        foreach (Match local in LocalName().Matches(code))
        {
            string type = local.Groups[1].Value;
            if (!(typeNames.Contains(type) || type is "let" or "var") || !functions.Exists(f => f.BodyFrom <= local.Index && local.Index < f.BodyTo))
                continue;
            int from = local.Index + local.Length;
            names.Add((local.Groups[2].Index, local.Groups[2].Value, from, ScopeEnd(code, from)));
        }

        foreach ((int at, string name, int from, int to) in names)
        {
            foreach (Match call in Regex.Matches(code[from..to], $@"(?<![\w.]){Regex.Escape(name)}\s*\("))
            {
                // A declaration of a function by that name (a type before it) isn't a call.
                Match before = Regex.Match(code[..(from + call.Index)], @"([\w>]+)\s+$");
                if (before.Success && (typeNames.Contains(before.Groups[1].Value) || before.Groups[1].Value.EndsWith('>')))
                    continue;
                (int line, int column) = Place(code, at);
                int callLine = Place(code, from + call.Index).Line;
                yield return new SlangProblem(line, column,
                    $"XS007 · {name} here hides the {name}() function, so the call on line {callLine} can't reach it; give this another name",
                    SlangSeverity.Warning, Rule: SlangRule.HiddenFunction);
                break;
            }
        }
    }

    [GeneratedRegex(@"\bItemVertex\s+(deform)\s*\(")]
    private static partial Regex DeformHeader();

    [GeneratedRegex(@"\[\s*Grid\s*\(")]
    private static partial Regex GridAttribute();

    /// <summary>A [Grid] on the item's own <c>deform</c>, other attributes between them or not.</summary>
    [GeneratedRegex(@"\[\s*Grid\s*\([^\]]*\]\s*(?:\[[^\]]*\]\s*)*(?:public\s+)?ItemVertex\s+deform\s*\(")]
    private static partial Regex GriddedDeform();

    /// <summary>Calls that need corners inside the quad: surfaces placed on it, and the moves that bend rather than squash, tilt or shift.</summary>
    [GeneratedRegex(@"\.\s*(?:place|placed|wave|waved|twist|twisted|bulge|bulged|sway|swayed|curl|curled|jitter|jittered)\s*\(")]
    private static partial Regex Bend();

    /// <summary>XS008: a deform that bends, with no [Grid] to give it corners to bend on a level item.</summary>
    private static IEnumerable<SlangProblem> GridlessBends(string code)
    {
        Match header = DeformHeader().Match(code);
        if (!header.Success || GridAttribute().IsMatch(code) || GraphEntry().IsMatch(code) || !Bend().IsMatch(code))
            yield break;

        (int line, int column) = Place(code, header.Groups[1].Index);
        yield return new SlangProblem(
            line, column,
            "XS008 · this deform bends, but a level item has only four corners; put [Grid(96, 54)] on it (columns, rows) so it has corners inside",
            SlangSeverity.Warning, Rule: SlangRule.GridlessBend);
    }

    /// <summary>A stack with a graph: a system, <c>present(…);</c>, or a frame list's <c>void Frame()</c>.</summary>
    [GeneratedRegex(@"^[ \t]*(?:\[[^\]\n]*\]\s*)*system\s+\w+|^[ \t]*present\s*\(|^[ \t]*(?:public\s+)?void\s+Frame\s*\(\s*\)", RegexOptions.Multiline)]
    private static partial Regex GraphEntry();

    /// <summary>XS009: a [Grid] on the deform of a stack with a graph, whose nodes need the item's quad uncut.</summary>
    private static IEnumerable<SlangProblem> GriddedGraph(string code)
    {
        Match grid = GriddedDeform().Match(code);
        if (!grid.Success || !GraphEntry().IsMatch(code))
            yield break;

        (int line, int column) = Place(code, grid.Index);
        yield return new SlangProblem(
            line, column,
            "XS009 · this stack has systems, which need the item's quad uncut; take the [Grid] off deform and bend in a [Grid(c, r)] function that takes a GridPoint",
            SlangSeverity.Warning, Rule: SlangRule.GriddedGraph);
    }

    /// <summary>XS004: each <c>anchor(…)</c> or <c>anchored(…)</c> whose argument uses <c>mouse</c>.</summary>
    private static IEnumerable<SlangProblem> MouseAnchors(string code)
    {
        foreach (Match call in AnchorCall().Matches(code))
        {
            int start = call.Index + call.Length, open = 1, i = start;
            for (; i < code.Length && open > 0; i++)
            {
                if (code[i] == '(')
                    open++;
                else if (code[i] == ')')
                    open--;
            }

            Match mouse = Mouse().Match(code[start..Math.Max(start, i - 1)]);
            if (!mouse.Success)
                continue;

            string method = code.Substring(call.Index, call.Length).Contains("anchored") ? "moved" : "move";
            (int line, int column) = Place(code, start + mouse.Index);
            yield return new SlangProblem(
                line, column,
                $"XS004 · anchor takes a fraction of the quad, but mouse is in pixels; use {method}(mouse)",
                SlangSeverity.Warning, Rule: SlangRule.MouseAnchor);
        }
    }

    /// <summary>
    /// Whether the name between <paramref name="start"/> and <paramref name="end"/> is a whole argument
    /// of a call to a function the code declares, at a parameter declared <c>out</c>.
    /// </summary>
    private static bool OutArgument(string code, int start, int end)
    {
        int depth = 0, index = 0, open = -1;
        for (int i = start - 1; i >= 0 && open < 0; i--)
        {
            char c = code[i];
            if (c is ')' or ']' or '}')
                depth++;
            else if (c is '(' or '[' or '{' && depth > 0)
                depth--;
            else if (c == '(')
                open = i;
            else if (c is '{' or ';')
                return false;
            else if (c == ',' && depth == 0)
                index++;
        }

        // The argument must be the name alone: nothing but space between it and the commas or brackets round it.
        int before = start - 1;
        while (before > open && char.IsWhiteSpace(code[before]))
            before--;
        int next = end;
        while (next < code.Length && char.IsWhiteSpace(code[next]))
            next++;
        if (open < 0 || (code[before] != ',' && before != open) || next >= code.Length || code[next] is not (',' or ')'))
            return false;

        Match callee = Regex.Match(code[..open], @"([A-Za-z_]\w*)\s*$");
        if (!callee.Success)
            return false;
        if (IntrinsicOuts.TryGetValue(callee.Groups[1].Value, out int[]? outs))
            return outs.Contains(index);
        Match declared = Regex.Match(code, $@"\b[A-Za-z_]\w*\s+{Regex.Escape(callee.Groups[1].Value)}\s*\(([^)]*)\)\s*\{{");
        if (!declared.Success)
            return false;
        string[] parameters = declared.Groups[1].Value.Split(',');
        return index < parameters.Length && Regex.IsMatch(parameters[index], @"^\s*out\b");
    }

    /// <summary>Slang's own functions that fill an argument (their <c>out</c> places): the atomics' old value, sincos, modf, frexp.</summary>
    private static readonly Dictionary<string, int[]> IntrinsicOuts = new()
    {
        ["InterlockedAdd"] = [2], ["InterlockedAnd"] = [2], ["InterlockedOr"] = [2], ["InterlockedXor"] = [2],
        ["InterlockedMin"] = [2], ["InterlockedMax"] = [2], ["InterlockedExchange"] = [2], ["InterlockedCompareExchange"] = [3],
        ["sincos"] = [1, 2], ["modf"] = [1], ["frexp"] = [1],
    };

    /// <summary>Whether a place sits right inside a struct's (or class's, interface's, extension's, XSlang component's) braces: a field, not a local.</summary>
    private static bool InTypeBody(string code, int index)
    {
        int open = 0;
        for (int i = index - 1; i >= 0; i--)
        {
            if (code[i] == '}')
                open++;
            else if (code[i] == '{' && open-- == 0)
                return Regex.IsMatch(code[..i], @"\b(?:struct|class|interface|extension|component)\b[^;{}()]*$");
        }

        return false;
    }

    private static IEnumerable<(int At, string Name)> Names(Match match)
    {
        Group names = match.Groups[2];
        foreach (Match name in Regex.Matches(names.Value, @"[A-Za-z_]\w*"))
            yield return (names.Index + name.Index, name.Value);
    }

    /// <summary>The source with comments and strings blanked to spaces, so places don't move.</summary>
    private static string Blank(string source)
    {
        string Spaces(Match m) => Regex.Replace(m.Value, @"[^\n]", " ");
        return Regex.Replace(source, @"/\*.*?\*/|//[^\n]*|""(?:[^""\\\n]|\\.)*""", Spaces, RegexOptions.Singleline);
    }

    /// <summary>How many braces are open at each character.</summary>
    private static int[] Depths(string code)
    {
        var depth = new int[code.Length + 1];
        int open = 0;
        for (int i = 0; i < code.Length; i++)
        {
            depth[i] = open;
            if (code[i] == '{')
                open++;
            else if (code[i] == '}')
                open = Math.Max(0, open - 1);
        }

        depth[code.Length] = open;
        return depth;
    }

    /// <summary>Where the block a declaration sits in closes.</summary>
    internal static int ScopeEnd(string code, int from)
    {
        int open = 0;
        for (int i = from; i < code.Length; i++)
        {
            if (code[i] == '{')
                open++;
            else if (code[i] == '}' && --open < 0)
                return i;
        }

        return code.Length;
    }

    internal static (int Line, int Column) Place(string code, int index)
    {
        int line = 1, start = 0;
        for (int i = 0; i < index; i++)
        {
            if (code[i] == '\n')
            {
                line++;
                start = i + 1;
            }
        }

        return (line, index - start + 1);
    }
}
