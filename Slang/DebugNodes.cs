using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A <c>print</c> or <c>check</c> call of a stack: the file label and line it stands on, its format, how many values it
/// gives, and whether it is a check.
/// </summary>
public sealed record DebugSite(string Label, int Line, string Format, int Values, bool Check);

/// <summary>A check that failed last frame: its site, how many threads failed it, and the first one's words filled in.</summary>
public sealed record FailedCheck(DebugSite Site, int Threads, string Text);

/// <summary>
/// <c>print("…", values…)</c> and <c>check(cond, "…", values…)</c> from the <c>debug</c> library. A shader has no strings, so the format never reaches the GPU: a print becomes
/// <c>debugPrint(ring, site, debugArg(v)…)</c> writing its site number and its values' bits into a <c>[Reported]</c>
/// ring, a check <c>debugCheck(checks, slot, cond, …)</c> counting the threads that fail it in its site's own slot, the
/// first of them leaving its values. The IDE reads the formats back from <see cref="Sites"/>, which numbers the calls
/// in the same order. A pass at the start of <c>graph()</c> empties both each frame (a stack without one gets one that
/// runs it). Only the IDE asks for it (<see cref="Ask"/>); anywhere else a call is <c>debugSkip()</c>, its values not
/// even evaluated. Lines stay put.
/// </summary>
public static partial class DebugNodes
{
    /// <summary>The ring the prints go to: <see cref="Head"/> words (the first counts the frame's prints), then records.</summary>
    public const string Ring = "xanaduPrints";

    /// <summary>One <see cref="Stride"/>-word slot per site: the failing threads' count, then the first one's record.</summary>
    public const string Checks = "xanaduChecks";

    /// <summary>The uniform the IDE appends to turn prints on.</summary>
    public const string On = "xanaduDebugOn";

    /// <summary>Must match <c>debug.slang</c>'s DEBUG_HEAD, DEBUG_STRIDE and DEBUG_PRINTS.</summary>
    public const int Head = 4, Stride = 18, Most = 256, MostValues = 4;

    private const string ClearPass = "xanaduPrintsClear";

    /// <summary><paramref name="source"/> with prints and checks turned on (the IDE's compile).</summary>
    public static string Ask(string source) => source + $"\nuniform float4 {On};\n";

    /// <summary>Every print and check call of <paramref name="source"/>, in the order <see cref="Lower"/> numbers them.</summary>
    public static List<DebugSite> Sites(string source)
    {
        var sites = new List<DebugSite>();
        if (!Imports(source))
            return sites;
        foreach (Call call in Calls(source, BuildText.Blank(source)))
            sites.Add(Place(source, call));
        return sites;
    }

    /// <summary>Rewrites every print and check call of <paramref name="source"/>: into the ring when asked, else away.</summary>
    public static string Lower(string source)
    {
        if (!Imports(source))
            return source;
        string code = BuildText.Blank(source);
        List<Call> calls = Calls(source, code);
        if (calls.Count == 0)
            return source;

        bool on = Asked().IsMatch(code);

        var lowered = new StringBuilder();
        int at = 0, site = 0;
        foreach (Call call in calls)
        {
            lowered.Append(source, at, call.Start - at);
            string original = source[call.Start..call.End];
            string replacement = on ? Lowered(site++, call) : "debugSkip()";
            lowered.Append(replacement).Append('\n', Math.Max(0, Newlines(original) - Newlines(replacement)));
            at = call.End;
        }
        lowered.Append(source, at, source.Length - at);
        if (!on)
            return lowered.ToString();

        string text = lowered.ToString();
        // An XSlang stack says it in XSlang: two outboxes and a system that clears them, run first (Checks.Reserved).
        if (XsStack.Holds(text))
            return text + $$"""

                #line 1 "debug (generated).xs"
                outbox uint {{Ring}}[{{Head + Most * Stride}}];
                outbox uint {{Checks}}[{{calls.Count * Stride}}];
                system {{ClearPass}} once writes {{Ring}}, {{Checks}}
                {{{Clear(calls.Count)}}}
                """;

        // The clear goes in after graph()'s brace, on its line, so no line moves; without a graph, it gets one.
        Match entry = Entry().Match(BuildText.Blank(text));
        int brace = entry.Success ? BuildText.Blank(text).IndexOf('{', entry.Index + entry.Length) : -1;
        string graph = brace < 0 ? $"void graph() {{ {ClearPass}(); }}\n" : "";
        if (brace >= 0)
            text = text[..(brace + 1)] + $" {ClearPass}();" + text[(brace + 1)..];
        return text + $$"""

            #line 1 "debug (generated)"
            [Reported] [Size({{Head + Most * Stride}})] List<uint> {{Ring}};
            [Reported] [Size({{calls.Count * Stride}})] List<uint> {{Checks}};
            [Pass(1, over: 1)]
            void {{ClearPass}}(uint i)
            {{{Clear(calls.Count)}}}

            """ + graph;
    }

    /// <summary>The clear's body: no prints yet this frame, and no check failed.</summary>
    private static string Clear(int sites) => $$"""

            {{Ring}}[0] = 0u;
            for (uint k = 0; k < {{sites}}u; k++)
                {{Checks}}[k * {{Stride}}u] = 0u;
        """;

    /// <summary>
    /// The frame's prints read from the ring's reported bytes, each as its site and its words with the values filled
    /// in; <paramref name="total"/> is how many the frame asked for, past <see cref="Most"/> too.
    /// </summary>
    public static List<(DebugSite Site, string Text)> Read(ReadOnlySpan<byte> ring, IReadOnlyList<DebugSite> sites, out int total)
    {
        var lines = new List<(DebugSite, string)>();
        ReadOnlySpan<uint> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(ring);
        total = words.Length > 0 ? (int)Math.Min(words[0], int.MaxValue) : 0;
        int kept = Math.Min(total, Most);
        for (int k = 0; k < kept; k++)
        {
            int at = Head + k * Stride;
            if (at + Stride > words.Length || words[at] >= sites.Count)
                break;
            DebugSite site = sites[(int)words[at]];
            lines.Add((site, Fill(site.Format, Values(site, words.Slice(at, Stride)))));
        }
        return lines;
    }

    /// <summary>The checks that failed in the frame the checks' reported bytes come from, in site order.</summary>
    public static List<FailedCheck> ReadChecks(ReadOnlySpan<byte> checks, IReadOnlyList<DebugSite> sites)
    {
        var failed = new List<FailedCheck>();
        ReadOnlySpan<uint> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(checks);
        for (int k = 0; k < sites.Count; k++)
        {
            int at = k * Stride;
            if (!sites[k].Check || at + Stride > words.Length || words[at] == 0)
                continue;
            failed.Add(new FailedCheck(sites[k], (int)Math.Min(words[at], int.MaxValue), Fill(sites[k].Format, Values(sites[k], words.Slice(at, Stride)))));
        }
        return failed;
    }

    /// <summary>A record's values as text: its descriptions in word 1, four words a value from word 2.</summary>
    private static List<string> Values(DebugSite site, ReadOnlySpan<uint> record)
    {
        var values = new List<string>(MostValues);
        for (int v = 0; v < site.Values; v++)
            values.Add(Value((record[1] >> (v * 8)) & 0xFF, record.Slice(2 + v * 4, 4)));
        return values;
    }

    /// <summary><paramref name="format"/> with each <c>{}</c> taking the next value; values left over follow, spaced.</summary>
    public static string Fill(string format, List<string> values)
    {
        var text = new StringBuilder();
        int next = 0;
        for (int i = 0; i < format.Length; i++)
        {
            if (format[i] == '{' && i + 1 < format.Length && format[i + 1] == '}')
            {
                text.Append(next < values.Count ? values[next++] : "{}");
                i++;
            }
            else
                text.Append(format[i]);
        }
        for (; next < values.Count; next++)
            text.Append(' ').Append(values[next]);
        return text.ToString();
    }

    private static string Value(uint desc, ReadOnlySpan<uint> bits)
    {
        int kind = (int)(desc & 3), parts = (int)((desc >> 2) & 3) + 1;
        var text = new StringBuilder(parts > 1 ? "(" : "");
        for (int c = 0; c < parts; c++)
        {
            if (c > 0)
                text.Append(", ");
            text.Append(kind switch
            {
                0 => BitConverter.UInt32BitsToSingle(bits[c]).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                1 => ((int)bits[c]).ToString(System.Globalization.CultureInfo.InvariantCulture),
                2 => bits[c].ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => bits[c] != 0 ? "true" : "false",
            });
        }
        return parts > 1 ? text.Append(')').ToString() : text.ToString();
    }

    private static string Lowered(int site, Call call)
    {
        var text = new StringBuilder(call.Condition is { } condition
            ? $"debugCheck({Checks}, {site * Stride}u, {condition}"
            : $"debugPrint({Ring}, {site}u");
        foreach (string value in call.Values)
            text.Append(", debugArg(").Append(value).Append(')');
        return text.Append(')').ToString();
    }

    private sealed record Call(int Start, int End, string? Condition, string Format, List<string> Values);

    /// <summary>Each <c>print(</c> call: where it starts and ends, its format literal and its values' text.</summary>
    private static List<Call> Calls(string source, string code)
    {
        var calls = new List<Call>();
        foreach (Match match in Printed().Matches(Unquoted(code)))
        {
            int open = match.Index + match.Length - 1;
            int close = Closing(code, open);
            if (close < 0)
                continue;
            List<string> parts = Split(source, code, open + 1, close);
            bool check = match.Groups["verb"].Value == "check";
            string? condition = check && parts.Count > 0 ? parts[0] : null;
            int words = check ? 1 : 0;
            if (parts.Count <= words || Literal().Match(parts[words].Trim()) is not { Success: true } literal)
                throw new InvalidOperationException(check
                    ? "check: a check takes what must hold, then its words in quotes, \"like {} this\", then up to four values."
                    : "print: the first thing a print takes is its words in quotes, \"like {} this\", then up to four values.");
            List<string> values = parts[(words + 1)..];
            if (values.Count > MostValues)
                throw new InvalidOperationException($"{match.Groups["verb"].Value}: at most {MostValues} values a call, this one gives {values.Count}.");
            calls.Add(new Call(match.Index, close + 1, condition, literal.Groups[1].Value, values));
        }
        return calls;
    }

    /// <summary><paramref name="code"/> with what its strings hold blanked, quotes kept, so no word inside one is found.</summary>
    private static string Unquoted(string code)
    {
        var text = new StringBuilder(code);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '"')
                continue;
            for (i++; i < text.Length && text[i] != '"' && text[i] != '\n'; i++)
                text[i] = ' ';
        }
        return text.ToString();
    }

    /// <summary>The bracket closing the parenthesis at <paramref name="open"/>, outside strings, or -1.</summary>
    private static int Closing(string code, int open)
    {
        int depth = 0;
        for (int i = open; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '"')
            {
                for (i++; i < code.Length && code[i] != '"'; i++)
                    if (code[i] == '\\')
                        i++;
            }
            else if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']' && --depth == 0)
                return i;
        }
        return -1;
    }

    /// <summary>The comma-separated arguments between <paramref name="from"/> and <paramref name="to"/>, at depth 0 and outside strings.</summary>
    private static List<string> Split(string source, string code, int from, int to)
    {
        var parts = new List<string>();
        int depth = 0, start = from;
        bool inString = false;
        for (int i = from; i < to; i++)
        {
            char c = code[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') inString = true;
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                parts.Add(source[start..i]);
                start = i + 1;
            }
        }
        if (source[start..to].Trim().Length > 0 || parts.Count > 0)
            parts.Add(source[start..to]);
        return parts;
    }

    /// <summary>The file label and line a call stands on, from the last <c>#line</c> mark before it.</summary>
    private static DebugSite Place(string source, Call call)
    {
        string label = "";
        int line = 1, from = 0;
        foreach (Match mark in LineMark().Matches(source))
        {
            if (mark.Index > call.Start)
                break;
            (label, line, from) = (mark.Groups["label"].Value, int.Parse(mark.Groups["line"].Value), mark.Index + mark.Length + 1);
        }
        for (int i = from; i < call.Start; i++)
            if (source[i] == '\n')
                line++;
        return new DebugSite(label, line, call.Format, call.Values.Count, call.Condition is not null);
    }

    private static int Newlines(string text) => text.Count(c => c == '\n');

    private static bool Imports(string source) => DebugImport().IsMatch(source);

    [GeneratedRegex(@"^\s*import\s+debug\s*;", RegexOptions.Multiline)]
    private static partial Regex DebugImport();

    [GeneratedRegex(@"(?<![\w.])(?<verb>print|check)\s*\(")]
    private static partial Regex Printed();

    [GeneratedRegex("""^"((?:[^"\\]|\\.)*)"$""")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\buniform\s+float4\s+xanaduDebugOn\s*;")]
    private static partial Regex Asked();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)")]
    private static partial Regex Entry();

    [GeneratedRegex("""^#line\s+(?<line>\d+)\s+"(?<label>[^"]*)"[^\n]*$""", RegexOptions.Multiline)]
    private static partial Regex LineMark();
}
