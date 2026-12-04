using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The pixel inspector: one file of a stack with every value its pixel functions work out reported at one pixel, as
/// <c>print</c> calls (<see cref="DebugNodes"/>) the IDE reads back onto their lines. In each function taking an
/// <c>ItemInput</c> (a shade, a <c>[Pixels]</c> or <c>[Draw]</c> function), every line that declares or assigns a
/// local of a type a print takes (float, int, uint, bool, alone or as a vector) gets, after it on the same line, a print
/// of that local guarded by <c>xanaduInspecting(i.local)</c>, true only at the pixel <see cref="Uniform"/> names; a
/// <c>return</c> of such a type is printed before it goes. No line moves, so every value lands back on its own line.
/// The prints' formats start <see cref="Mark"/>, so the IDE tells them from the stack's own.
/// </summary>
public static partial class PixelInspect
{
    /// <summary>The uniform the IDE sets each frame: the pixel's place on the item (x, y), z above 0.5 while inspecting, and w how near a pixel must be to answer.</summary>
    public const string Uniform = "xanaduInspect";

    /// <summary>What every inspector print's format starts with.</summary>
    public const string Mark = "◆ ";

    private const string Hit = "xanaduInspecting";

    /// <summary>
    /// <paramref name="text"/> (one file of a stack) with its pixel functions reporting at the inspected pixel; the
    /// text unchanged when it has none. The lines it reports on (from 0) come back in <paramref name="lines"/>.
    /// </summary>
    public static string Instrument(string text, out List<int> lines)
    {
        lines = [];
        string code = BuildText.Blank(text);
        string[] source = text.Split('\n'), blank = code.Split('\n');
        foreach (OutlineEntry function in SlangOutline.Find(text))
        {
            if (Header(blank, function) is not var (input, returns, body))
                continue;
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match parameter in Parameter().Matches(string.Join(' ', blank[function.FirstLine..body])))
                types[parameter.Groups["name"].Value] = parameter.Groups["type"].Value;
            for (int line = body; line <= function.LastLine && line < source.Length; line++)
            {
                if (Report(blank, line, input, returns, types) is not { } report)
                    continue;
                (int start, int end, Func<string, string> printed) = report;
                source[line] = source[line][..start] + printed(source[line][start..end]) + source[line][end..];
                lines.Add(line);
            }
        }

        if (lines.Count == 0)
            return text;
        var instrumented = new StringBuilder(string.Join('\n', source));
        if (!DebugImport().IsMatch(code))
            instrumented.Append("\nimport debug;");
        return instrumented.Append($$"""

            uniform float4 {{Uniform}};
            bool {{Hit}}(float2 at) { return {{Uniform}}.z > 0.5 && all(abs(at - {{Uniform}}.xy) < {{Uniform}}.w); }
            """).ToString();
    }

    /// <summary>A pixel function's <c>ItemInput</c> parameter, what it returns, and the line its body starts on; null for any other function.</summary>
    private static (string Input, string Returns, int Body)? Header(string[] blank, OutlineEntry function)
    {
        int brace = function.FirstLine;
        while (brace <= function.LastLine && brace < blank.Length && !blank[brace].Contains('{'))
            brace++;
        if (brace > function.LastLine || brace >= blank.Length)
            return null;
        string head = string.Join(' ', blank[function.FirstLine..(brace + 1)]);
        Match signature = Signature().Match(head);
        Match input = Input().Match(head);
        if (!signature.Success || !input.Success)
            return null;
        // The body starts after the brace's own line, unless code follows the brace on it.
        return (input.Groups["name"].Value, signature.Groups["returns"].Value, blank[brace].Trim() == "{" ? brace + 1 : brace);
    }

    /// <summary>What a line reports: the part of it a print goes round, and how; null when it reports nothing.</summary>
    private static (int Start, int End, Func<string, string> Printed)? Report(string[] blank, int line, string input, string returns,
        Dictionary<string, string> types)
    {
        string text = blank[line];
        string guard = $"if ({Hit}({input}.local)) print(";
        if (Declaration().Match(text) is { Success: true } declared)
        {
            string name = declared.Groups["name"].Value;
            types[name] = declared.Groups["type"].Value;
            int end = declared.Groups["end"].Index + 1;
            return (end, end, _ => $" {guard}\"{Mark}{name} = {{}}\", {name});");
        }

        if (Assignment().Match(text) is { Success: true } assigned && types.ContainsKey(assigned.Groups["name"].Value))
        {
            string name = assigned.Groups["name"].Value;
            int start = assigned.Groups["statement"].Index, end = assigned.Groups["end"].Index + 1;
            // The body of an `if` or a loop without braces: the print goes inside braces with it.
            bool alone = Previous(blank, line) is var before && (before.EndsWith(')') || before.EndsWith("else"));
            return alone
                ? (start, end, statement => $"{{ {statement} {guard}\"{Mark}{name} = {{}}\", {name}); }}")
                : (end, end, _ => $" {guard}\"{Mark}{name} = {{}}\", {name});");
        }

        if (Printable().IsMatch(returns) && Return().Match(text) is { Success: true } returned)
        {
            string value = returned.Groups["value"].Value.Trim();
            int start = returned.Groups["statement"].Index, end = returned.Groups["end"].Index + 1;
            return (start, end, statement => $"{{ {guard}\"{Mark}return = {{}}\", {value}); {statement} }}");
        }

        return null;
    }

    /// <summary>The last line before <paramref name="line"/> with code on it, trimmed.</summary>
    private static string Previous(string[] blank, int line)
    {
        for (int i = line - 1; i >= 0; i--)
        {
            if (blank[i].Trim() is { Length: > 0 } code)
                return code;
        }

        return "";
    }

    /// <summary>A print takes these: float, int, uint and bool, alone or as vectors of 2 to 4.</summary>
    private const string Type = @"(?:float|int|uint|bool|half)[234]?";

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|static|inline)\s+)*(?<returns>[A-Za-z_]\w*)\s+[A-Za-z_]\w*\s*\(")]
    private static partial Regex Signature();

    [GeneratedRegex(@"\bItemInput\s+(?<name>[A-Za-z_]\w*)")]
    private static partial Regex Input();

    [GeneratedRegex($@"(?:^|[(,])\s*(?:in\s+|inout\s+)?(?<type>{Type})\s+(?<name>[A-Za-z_]\w*)\s*(?=[,)])")]
    private static partial Regex Parameter();

    [GeneratedRegex($@"^\s*(?:const\s+)?(?<type>{Type})\s+(?<name>[A-Za-z_]\w*)\s*=(?!=)[^;{{}}]*(?<end>;)\s*$")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"^\s*(?<statement>(?<name>[A-Za-z_]\w*)(?:\.[xyzwrgba]{1,4})?\s*[-+*/]?=(?!=)[^;{}]*(?<end>;))\s*$")]
    private static partial Regex Assignment();

    [GeneratedRegex(@"^\s*(?<statement>return\s+(?<value>[^;{}]+)(?<end>;))\s*$")]
    private static partial Regex Return();

    [GeneratedRegex($@"^{Type}$")]
    private static partial Regex Printable();

    [GeneratedRegex(@"^\s*import\s+debug\s*;", RegexOptions.Multiline)]
    private static partial Regex DebugImport();

    /// <summary>The inspector's prints of a frame, by the line (from 1) they stand on: each line's last value, and how many times it ran.</summary>
    public static Dictionary<int, (string Text, int Times)> ByLine(IEnumerable<(DebugSite Site, string Text)> printed, string label)
    {
        var lines = new Dictionary<int, (string Text, int Times)>();
        foreach ((DebugSite site, string text) in printed.Where(print => print.Site.Label == label && print.Site.Format.StartsWith(Mark, StringComparison.Ordinal)))
        {
            int times = lines.TryGetValue(site.Line, out var before) ? before.Times + 1 : 1;
            lines[site.Line] = (text[Mark.Length..], times);
        }

        return lines;
    }
}
