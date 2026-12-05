using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// What the IDE's pixel maps (<see cref="UndefinedChecks"/>, <see cref="ValueMap"/>, <see cref="CostMap"/>) share: a
/// file's function bodies, which of them are pixel functions (taking an <c>ItemInput</c>), and the edits that send what
/// such a function puts out (a <c>float3</c> or <c>float4</c> returned, a value stored to an image) through a painter
/// of the map's own. The painter is overloaded for <c>float</c> to <c>float4</c>; <see cref="Painters"/> writes it.
/// </summary>
internal static partial class PixelPaint
{
    /// <summary>A function body of a file: where its braces are, the head before it, and whether it is a pixel function.</summary>
    public sealed record Body(int Open, int Close, string Head)
    {
        public bool Pixel => Input().IsMatch(Head);

        public string Returns => Signature().Match(Head).Groups["returns"].Value;
    }

    /// <summary>
    /// Every function body of the file's own code (<paramref name="code"/>, blanked), a method's too. What other
    /// instruments appended under their own <c>#line</c> marks is left out. A brace opens one when a <c>)</c> comes just
    /// before it at a level holding no code (the top, a struct).
    /// </summary>
    public static List<Body> Bodies(string code)
    {
        int own = LineMark().Match(code) is { Success: true } mark ? mark.Index : code.Length;
        var bodies = new List<Body>();
        int headStart = 0;
        for (int i = 0; i < own; i++)
        {
            char c = code[i];
            if (c is ';' or '}')
                headStart = i + 1;
            else if (c == '{')
            {
                int before = i - 1;
                while (before >= 0 && char.IsWhiteSpace(code[before]))
                    before--;
                int close = BuildText.Matching(code, i);
                if (before >= 0 && code[before] == ')' && close > 0 && close < own)
                {
                    bodies.Add(new Body(i + 1, close, code[headStart..i]));
                    (i, headStart) = (close, close + 1);
                    continue;
                }

                headStart = i + 1;
            }
        }
        return bodies;
    }

    /// <summary>The edits that send what pixel function <paramref name="body"/> puts out through <paramref name="painter"/>.</summary>
    public static IEnumerable<(int At, int Length, string With)> Edits(string code, Body body, string painter)
    {
        string text = code[body.Open..body.Close];
        if (body.Returns is "float3" or "float4" or "colour")
        {
            foreach (Match returned in Return().Matches(text))
            {
                Group value = returned.Groups["value"];
                yield return (body.Open + value.Index, 0, $"{painter}(");
                yield return (body.Open + value.Index + value.Length, 0, ")");
            }
        }

        foreach (Match stored in Stored().Matches(text))
        {
            if (!ImageNamed(stored.Groups["image"].Value).IsMatch(code))
                continue;
            Group value = stored.Groups["value"];
            yield return (body.Open + value.Index, 0, $"{painter}(");
            yield return (body.Open + value.Index + value.Length, 0, ")");
        }
    }

    /// <summary>
    /// The painter's overloads, from what a pixel becomes: <paramref name="shown"/> (a <c>float4</c> expression of the
    /// pixel's own colour <c>xanaduC</c>) where <paramref name="here"/> holds, else the pixel greyed.
    /// </summary>
    public static string Painters(string painter, string here, string shown) => $$"""
        float4 {{painter}}(float4 xanaduC) { return {{here}} ? {{shown}} : float4(float3(xanaduC.r * 0.07 + xanaduC.g * 0.25 + xanaduC.b * 0.03), xanaduC.a); }
        float3 {{painter}}(float3 xanaduC) { return {{painter}}(float4(xanaduC, 1.0)).rgb; }
        float2 {{painter}}(float2 xanaduC) { return {{painter}}(float4(xanaduC, 0.0, 1.0)).rg; }
        float {{painter}}(float xanaduC) { return {{painter}}(float4(xanaduC, xanaduC, xanaduC, 1.0)).r; }

        """;

    /// <summary>A <c>float3</c> expression of <paramref name="t"/> (0..1) on viridis: dark blue, teal, green, yellow.</summary>
    public static string Viridis(string t) => Ramp(t,
        "0.2777, 0.0054, 0.3341", "0.1051, 1.4046, 1.3846", "-0.3309, 0.2148, 0.0951", "-4.6342, -5.7991, -19.3324",
        "6.2283, 14.1799, 56.6906", "4.7764, -13.7451, -65.3530", "-5.4355, 4.6459, 26.3124");

    /// <summary>A <c>float3</c> expression of <paramref name="t"/> (0..1) on inferno: black, purple, red, orange, pale yellow.</summary>
    public static string Inferno(string t) => Ramp(t,
        "0.0002, 0.0017, -0.0195", "0.1065, 0.5640, 3.9327", "11.6025, -3.9729, -15.9424", "-41.7040, 17.4364, 44.3541",
        "77.1629, -33.4024, -81.8073", "-71.3194, 32.6261, 73.2095", "25.1311, -12.2427, -23.0703");

    /// <summary>A polynomial colour ramp in Horner form, saturated.</summary>
    private static string Ramp(string t, params string[] terms)
    {
        string polynomial = $"float3({terms[^1]})";
        for (int k = terms.Length - 2; k >= 0; k--)
            polynomial = $"float3({terms[k]}) + ({t}) * ({polynomial})";
        return $"saturate({polynomial})";
    }

    /// <summary><paramref name="text"/> with <paramref name="edits"/> made, from the last back so each place still holds.</summary>
    public static StringBuilder Apply(string text, IEnumerable<(int At, int Length, string With)> edits)
    {
        var edited = new StringBuilder(text);
        foreach ((int at, int length, string with) in edits.OrderByDescending(edit => edit.At))
            edited.Remove(at, length).Insert(at, with);
        return edited;
    }

    /// <summary>The line (from 1) <paramref name="at"/> stands on.</summary>
    public static int Line(string code, int at)
    {
        int line = 1;
        for (int i = 0; i < at; i++)
            if (code[i] == '\n')
                line++;
        return line;
    }

    /// <summary>Where line <paramref name="line"/> (from 1) of <paramref name="code"/> starts, or -1 past the end.</summary>
    public static int LineStart(string code, int line)
    {
        int at = 0;
        for (int k = 1; k < line; k++)
        {
            at = code.IndexOf('\n', at) + 1;
            if (at == 0)
                return -1;
        }
        return at;
    }

    /// <summary><paramref name="code"/> with what its strings hold blanked, so no call inside one is found.</summary>
    public static string Unquoted(string code)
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

    /// <summary>A label safe in a Slang name: what a map names its own functions after, so every file can carry one.</summary>
    public static string Named(string prefix, string label) => prefix + Regex.Replace(label, "[^A-Za-z0-9]", "_");

    private static Regex ImageNamed(string name) => new($@"\bImage\s*(?:<[^<>;]*>)?\s+{Regex.Escape(name)}\b");

    [GeneratedRegex(@"\bItemInput\b")]
    private static partial Regex Input();

    [GeneratedRegex(@"(?:^|[\s\]])(?<returns>[A-Za-z_]\w*)\s+[A-Za-z_]\w*\s*\(")]
    private static partial Regex Signature();

    [GeneratedRegex(@"\breturn\s+(?<value>[^;{}]*[^;{}\s])\s*;")]
    private static partial Regex Return();

    [GeneratedRegex(@"(?<![\w.\]])(?<image>[A-Za-z_]\w*)\s*\[[^\[\]=;]*\]\s*=(?!=)\s*(?<value>[^;{}]*[^;{}\s])\s*;")]
    private static partial Regex Stored();

    [GeneratedRegex(@"^#line\b", RegexOptions.Multiline)]
    private static partial Regex LineMark();
}
