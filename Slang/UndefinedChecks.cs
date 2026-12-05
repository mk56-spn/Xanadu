using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The undefined-behaviour map: one file of a stack with every call of an intrinsic that is undefined for some inputs
/// (a <c>sqrt</c> of a negative, a <c>pow</c> of a negative base, a <c>clamp</c> whose min is above its max…) routed
/// through a generated wrapper of its own. The wrapper <c>check</c>s the inputs (<see cref="DebugNodes"/>), so a call
/// that goes wrong anywhere in the frame is a problem on its own line, counted in threads, with the first one's inputs;
/// it then does what the call did. The wrappers stand under a <c>#line</c> mark naming the call's line, so the checks
/// land there. In each pixel function (one taking an <c>ItemInput</c>), what goes out (a <c>float3</c> or
/// <c>float4</c> returned, a value stored to an image) is painted: <see cref="Paint"/> where a call went wrong in that
/// pixel, the rest greyed. All of it on the GPU; no line of the file moves.
/// </summary>
public static partial class UndefinedChecks
{
    /// <summary>What every wrapper's check words start with, so the IDE tells them from the stack's own checks.</summary>
    public const string Mark = "undefined: ";

    /// <summary>The colour a pixel takes where a call went wrong (magenta: no stack means it).</summary>
    public const string Paint = "float3(1.0, 0.0, 1.0)";

    private const string Prefix = "xanaduUndefined";

    /// <summary>An intrinsic undefined for some inputs: how many it takes, what must hold of one component of them ({0}, {1}, {2}), the words, and which inputs the words show.</summary>
    private sealed record Risk(int Takes, string Holds, string Words, int[] Shows, bool Whole = false, bool Integers = false);

    private static readonly Dictionary<string, Risk> Risks = new(StringComparer.Ordinal)
    {
        ["sqrt"] = new(1, "{0} >= 0.0", "sqrt of a negative, {}", [0]),
        ["rsqrt"] = new(1, "{0} > 0.0", "rsqrt of 0 or a negative, {}", [0]),
        ["log"] = new(1, "{0} > 0.0", "log of 0 or a negative, {}", [0]),
        ["log2"] = new(1, "{0} > 0.0", "log2 of 0 or a negative, {}", [0]),
        ["log10"] = new(1, "{0} > 0.0", "log10 of 0 or a negative, {}", [0]),
        ["pow"] = new(2, "{0} > 0.0 || ({0} == 0.0 && {1} > 0.0)", "pow of a negative base, or 0 to a power of 0 or less: {} ^ {}", [0, 1]),
        ["acos"] = new(1, "abs({0}) <= 1.0", "acos outside -1..1, {}", [0]),
        ["asin"] = new(1, "abs({0}) <= 1.0", "asin outside -1..1, {}", [0]),
        ["atan2"] = new(2, "{0} != 0.0 || {1} != 0.0", "atan2 of (0, 0)", []),
        ["fmod"] = new(2, "{1} != 0.0", "fmod by 0, {} % {}", [0, 1]),
        ["smoothstep"] = new(3, "{0} < {1}", "smoothstep with edge0 {} not below edge1 {}", [0, 1]),
        ["clamp"] = new(3, "{1} <= {2}", "clamp with min {} above max {}", [1, 2], Integers: true),
        ["normalize"] = new(1, "any({0} != 0.0)", "normalize of a zero-length vector", [], Whole: true),
    };

    /// <summary>
    /// <paramref name="text"/> (the file the stack labels <paramref name="label"/>) with its risky calls checked and
    /// its pixels painted; the text unchanged when it calls none, or has a <c>check</c> or <c>print</c> of its own.
    /// <paramref name="sites"/> is how many calls it checks. What it adds is named for the file, so every file of a
    /// stack can be checked at once.
    /// </summary>
    public static string Instrument(string text, string label, out int sites)
    {
        string code = PixelPaint.Unquoted(BuildText.Blank(text));
        sites = 0;
        if (OwnDebugNames().IsMatch(code))
            return text;
        string named = PixelPaint.Named(Prefix, label);
        (string hit, string painted) = (named + "_here", named + "_paint");
        var edits = new List<(int At, int Length, string With)>();
        var wrappers = new StringBuilder();
        foreach (PixelPaint.Body body in PixelPaint.Bodies(code))
        {
            foreach (Match call in Called().Matches(code[body.Open..body.Close]))
            {
                string name = call.Groups["name"].Value;
                int at = body.Open + call.Index;
                edits.Add((at, name.Length, $"{named}_{sites}"));
                wrappers.Append($"\n#line {PixelPaint.Line(code, at)} \"{label}\"\n").Append(Wrappers($"{named}_{sites++}", hit, name, Risks[name])).Append('\n');
            }

            if (body.Pixel)
                edits.AddRange(PixelPaint.Edits(code, body, painted));
        }

        if (edits.Count == 0)
            return text;
        StringBuilder instrumented = PixelPaint.Apply(text, edits);
        if (!DebugImport().IsMatch(code))
            instrumented.Append("\nimport debug;");
        return instrumented.Append(wrappers).Append($"\n#line 1 \"undefined (generated)\"\nstatic bool {hit} = false;\n")
            .Append(PixelPaint.Painters(painted, hit, $"float4({Paint}, 1.0)")).ToString();
    }

    /// <summary>A site's wrappers, one per type the call could take, on one line so every check stands on the call's.</summary>
    private static string Wrappers(string wrapper, string hit, string name, Risk risk)
    {
        var text = new StringBuilder();
        IEnumerable<string> scalars = risk.Integers ? ["float", "int", "uint"] : ["float"];
        foreach (string scalar in scalars)
        {
            for (int width = risk.Whole ? 2 : 1; width <= 4; width++)
            {
                string type = width == 1 ? scalar : $"{scalar}{width}";
                string zero = scalar == "float" ? "0.0" : "0";
                string inputs = string.Join(", ", Enumerable.Range(0, risk.Takes).Select(k => $"{type} a{k}"));
                string passed = string.Join(", ", Enumerable.Range(0, risk.Takes).Select(k => $"a{k}"));
                string holds = risk.Whole
                    ? Fill(risk.Holds, k => $"a{k}")
                    : string.Join(" && ", Enumerable.Range(0, width).Select(c => "(" + Fill(risk.Holds, k => width == 1 ? $"a{k}" : $"a{k}.{"xyzw"[c]}") + ")"));
                string shown = string.Concat(risk.Shows.Select(k => $", a{k}"));
                text.Append($"{type} {wrapper}({inputs}) {{ bool ok = {holds.Replace("0.0", zero)}; check(ok, \"{Mark}{risk.Words}\"{shown}); ")
                    .Append($"if (!ok) {hit} = true; return {name}({passed}); }} ");
            }
        }
        return text.ToString();
    }

    private static string Fill(string holds, Func<int, string> input) =>
        Regex.Replace(holds, @"\{(\d)\}", slot => input(slot.Groups[1].Value[0] - '0'));

    [GeneratedRegex(@"(?<![\w.])(?<name>sqrt|rsqrt|log|log2|log10|pow|acos|asin|atan2|fmod|smoothstep|clamp|normalize)(?=\s*\()")]
    private static partial Regex Called();

    /// <summary>A function of the file's own named <c>check</c> or <c>print</c>, which the debug library's would take over.</summary>
    [GeneratedRegex(@"\b[A-Za-z_]\w*\s+(?:check|print)\s*\(")]
    private static partial Regex OwnDebugNames();

    [GeneratedRegex(@"^\s*import\s+debug\s*;", RegexOptions.Multiline)]
    private static partial Regex DebugImport();
}
