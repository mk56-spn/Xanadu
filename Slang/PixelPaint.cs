using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// What the IDE's pixel maps (<see cref="UndefinedChecks"/>, <see cref="ValueMap"/>, <see cref="CostMap"/>) and the
/// pixel inspector share: a file's bodies (functions, systems that don't raster, a draw's fragment block), which of
/// them work per pixel (a function taking an <c>ItemInput</c>, <c>each pixel px</c>, <c>each fragment ItemInput f</c>),
/// and the edits that send what such a body puts out (a <c>float3</c> or <c>float4</c> returned, <c>px.value = …</c>,
/// <c>merge … into</c>, a value stored to an image) through a painter of the map's own. The painter is overloaded for
/// <c>float</c> to <c>float4</c>; <see cref="Painters"/> writes it.
/// </summary>
internal static partial class PixelPaint
{
    /// <summary>A body of a file: where its braces are, the head before it, and whether it works per pixel.</summary>
    public sealed record Body(int Open, int Close, string Head)
    {
        public bool Pixel => Input().IsMatch(Head) || Pixels is not null;

        public string Returns => Signature().Match(Head).Groups["returns"].Value;

        /// <summary>A pixel system's pixel (<c>px</c> of <c>each pixel px in shown</c>); null for any other body.</summary>
        public string? Pixels => System().Match(Head).Success && EachPixel().Match(Head) is { Success: true } each ? each.Groups["name"].Value : null;

        /// <summary>An XSlang pixel body: a pixel system or a draw's fragment block, not a function.</summary>
        public bool Xs => Pixels is not null || Fragment().IsMatch(Head);

        /// <summary>The <c>ItemInput</c> a pixel body is handed (<c>f</c> of <c>each fragment ItemInput f</c>); null for a pixel system or any other body.</summary>
        public string? Handed => Input().Match(Head) is { Success: true } input ? input.Groups["name"].Value : null;

        /// <summary>
        /// The item-local pixel (as <c>ItemInput.local</c>) where the body works: its input's, or a pixel system's
        /// <c>px.uv * px.canvas.size</c>; null for a body that doesn't work per pixel.
        /// </summary>
        public string? Local => Handed is { } input ? $"{input}.local" : Pixels is { } px ? $"({px}.uv * {px}.canvas.size)" : null;

        /// <summary>Where in <see cref="Head"/> its name stands: a function's, a system's, or a fragment block's <c>each</c>.</summary>
        public int NameAt => System().Match(Head) is { Success: true } system ? system.Groups["name"].Index
            : Fragment().Match(Head) is { Success: true } fragment ? fragment.Index
            : FunctionName().Match(Head) is { Success: true } function ? function.Index : 0;
    }

    /// <summary>
    /// Every body of the file's own code (<paramref name="code"/>, blanked), a method's too. What other instruments
    /// appended under their own <c>#line</c> marks is left out. A brace opens one when a <c>)</c> comes just before it at a
    /// level holding no code (the top, a struct), when it is a fragment block (<c>each fragment ItemInput f</c>), or when
    /// it is a system's that doesn't raster; a draw's system is gone into, for its functions and its fragment block.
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
                string head = code[headStart..i];
                bool system = System().IsMatch(head);
                if (system && close > 0 && Raster().IsMatch(code[i..close]))
                {
                    headStart = i + 1;
                    continue;
                }

                if ((system || Fragment().IsMatch(head) || (before >= 0 && code[before] == ')')) && close > 0 && close < own)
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

        foreach (Match sent in Sent(body).SelectMany(sends => sends.Matches(text)))
        {
            Group value = sent.Groups["value"];
            yield return (body.Open + value.Index, 0, $"{painter}(");
            yield return (body.Open + value.Index + value.Length, 0, ")");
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

    /// <summary>What an XSlang pixel body sends out: a pixel system's <c>px.value = …;</c>, a fragment block's <c>merge … into</c>.</summary>
    private static IEnumerable<Regex> Sent(Body body)
    {
        if (body.Pixels is { } px)
            yield return new Regex($@"(?<![\w.]){Regex.Escape(px)}\s*\.\s*value\s*=(?!=)\s*(?<value>[^;{{}}]*[^;{{}}\s])\s*;");
        if (Fragment().IsMatch(body.Head))
            yield return Merged();
    }

    private static Regex ImageNamed(string name) => new($@"\b(?:Image\s*(?:<[^<>;]*>)?|image\s+[A-Za-z_]\w*)\s+{Regex.Escape(name)}\b");

    [GeneratedRegex(@"\bItemInput\s+(?<name>[A-Za-z_]\w*)")]
    private static partial Regex Input();

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)*system\s+(?<name>[A-Za-z_]\w*)")]
    private static partial Regex System();

    [GeneratedRegex(@"\beach\s+pixel\s+(?<name>[A-Za-z_]\w*)")]
    private static partial Regex EachPixel();

    [GeneratedRegex(@"\beach\s+fragment\s+ItemInput\s+[A-Za-z_]\w*\s*$")]
    private static partial Regex Fragment();

    [GeneratedRegex(@"\braster\b")]
    private static partial Regex Raster();

    [GeneratedRegex(@"\bmerge\s+(?<value>[^;{}]*?[^;{}\s])\s+into\b")]
    private static partial Regex Merged();

    [GeneratedRegex(@"(?<=[A-Za-z_]\w*\s+)[A-Za-z_]\w*(?=\s*\()")]
    private static partial Regex FunctionName();

    [GeneratedRegex(@"(?:^|[\s\]])(?<returns>[A-Za-z_]\w*)\s+[A-Za-z_]\w*\s*\(")]
    private static partial Regex Signature();

    [GeneratedRegex(@"\breturn\s+(?<value>[^;{}]*[^;{}\s])\s*;")]
    private static partial Regex Return();

    [GeneratedRegex(@"(?<![\w.\]])(?<image>[A-Za-z_]\w*)\s*\[[^\[\]=;]*\]\s*=(?!=)\s*(?<value>[^;{}]*[^;{}\s])\s*;")]
    private static partial Regex Stored();

    [GeneratedRegex(@"^#line\b", RegexOptions.Multiline)]
    private static partial Regex LineMark();
}
