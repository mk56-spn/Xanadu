using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The variable value map: one file of a stack with the variable a line sets (a declaration or an assignment, in any
/// function) shown for every pixel. After the line's statement, on the same line, the value is held for the thread and
/// added to the frame's range (<see cref="FrameRanges"/>, slot <see cref="Slot"/>); each pixel function's output
/// (<see cref="PixelPaint"/>) then becomes that value against last frame's range: a scalar on a ramp from low (dark
/// blue) to high (yellow), a vector as its components in red, green and blue. A pixel where the line never ran is
/// greyed, and one where it gave NaN or infinity is <see cref="UndefinedChecks.Paint"/>. A value of no number type is
/// left unshown. All of it on the GPU; no line of the file moves.
/// </summary>
public static partial class ValueMap
{
    /// <summary>The frame range the map keeps its values in.</summary>
    public const int Slot = 0;

    private const string Prefix = "xanaduValue";

    /// <summary>
    /// <paramref name="text"/> (the file the stack labels <paramref name="label"/>) with what line <paramref name="line"/>
    /// (from 1) sets shown on every pixel; <paramref name="name"/> is the variable, null (and the text unchanged) when
    /// the line sets none in a function, or the file has no pixel function to show it.
    /// </summary>
    public static string Instrument(string text, string label, int line, out string? name)
    {
        string code = PixelPaint.Unquoted(BuildText.Blank(text));
        List<PixelPaint.Body> bodies = PixelPaint.Bodies(code);
        string named = PixelPaint.Named(Prefix, label);
        List<(int At, int Length, string With)> edits = Hold(code, bodies, line, named + "_set", out name);
        if (name is null || !bodies.Any(body => body.Pixel))
        {
            name = null;
            return text;
        }

        foreach (PixelPaint.Body body in bodies.Where(body => body.Pixel))
            edits.AddRange(PixelPaint.Edits(code, body, named + "_paint"));

        return PixelPaint.Apply(text, edits).Append($"\n#line 1 \"value (generated)\"\n").Append(Generated(named)).ToString();
    }

    /// <summary>
    /// A frame-list file with what line <paramref name="line"/> (from 1) sets given to <paramref name="set"/> right after it, on the same
    /// line; unchanged, with no <paramref name="name"/>, when the line sets nothing in a function. The Spine paints what was held itself
    /// (<see cref="Spine.SpineInstrumentation"/>).
    /// </summary>
    public static string Held(string text, int line, string set, out string? name)
    {
        string code = PixelPaint.Unquoted(BuildText.Blank(text));
        return PixelPaint.Apply(text, Hold(code, PixelPaint.Bodies(code), line, set, out name)).ToString();
    }

    /// <summary>The edits that give what a line sets to the function <paramref name="set"/>; none when it sets nothing in a function.</summary>
    private static List<(int At, int Length, string With)> Hold(string code, List<PixelPaint.Body> bodies, int line, string set, out string? name)
    {
        name = null;
        var edits = new List<(int At, int Length, string With)>();
        int start = PixelPaint.LineStart(code, line);
        if (start < 0)
            return edits;
        int end = code.IndexOf('\n', start) is var newline and >= 0 ? newline : code.Length;
        if (!bodies.Any(body => body.Open <= start && end <= body.Close))
            return edits;
        string row = code[start..end];
        Match found = Declared().Match(row) is { Success: true } declared && !Keyword().IsMatch(declared.Groups["type"].Value)
            ? declared
            : Assigned().Match(row);
        if (!found.Success)
            return edits;

        name = found.Groups["name"].Value;
        string held = $" {set}({name});";
        int stop = start + found.Groups["end"].Index + 1;
        // The body of an `if` or a loop without braces: the hold goes inside braces with it.
        if (found.Groups["statement"].Success && Previous(code, start) is var before && (before.EndsWith(')') || before.EndsWith("else")))
        {
            edits.Add((start + found.Groups["statement"].Index, 0, "{ "));
            edits.Add((stop, 0, held + " }"));
        }
        else
            edits.Add((stop, 0, held));
        return edits;
    }

    /// <summary>The hold's overloads, one per number type and width, and the painter that shows what was held.</summary>
    private static string Generated(string named)
    {
        var text = new StringBuilder($$"""
            static bool {{named}}_here = false;
            static float4 {{named}}_held = float4(0.0);
            static uint {{named}}_width = 0;
            void {{named}}_hold(float4 xanaduV, uint xanaduWidth)
            {
                {{named}}_held = xanaduV;
                {{named}}_width = xanaduWidth;
                {{named}}_here = true;
                for (uint xanaduK = 0; xanaduK < xanaduWidth; xanaduK++)
                    xanaduRangeAdd({{Slot}}u, xanaduV[xanaduK]);
            }
            __generic<T> void {{named}}_set(T xanaduV) {}

            """);
        foreach (string scalar in (string[])["float", "half", "int", "uint", "bool"])
        {
            for (int width = 1; width <= 4; width++)
            {
                string type = width == 1 ? scalar : $"{scalar}{width}";
                string widened = width == 1 ? "float(xanaduV)" : $"float{width}(xanaduV)";
                string padded = width == 4 ? widened : $"float4({widened}{string.Concat(Enumerable.Repeat(", 0.0", 4 - width))})";
                text.Append($"void {named}_set({type} xanaduV) {{ {named}_hold({padded}, {width}u); }}\n");
            }
        }

        string shown = $"{named}_shown()";
        return text.Append($$"""
            float4 {{named}}_shown()
            {
                float4 xanaduV = {{named}}_held;
                uint xanaduWidth = {{named}}_width;
                for (uint xanaduK = 0; xanaduK < xanaduWidth; xanaduK++)
                    if (isnan(xanaduV[xanaduK]) || isinf(xanaduV[xanaduK]))
                        return float4({{UndefinedChecks.Paint}}, 1.0);
                float2 xanaduSpan = xanaduRange({{Slot}}u);
                float4 xanaduT = saturate((xanaduV - xanaduSpan.x) / max(xanaduSpan.y - xanaduSpan.x, 1e-20));
                if (xanaduWidth == 1)
                    return float4({{PixelPaint.Viridis("xanaduT.x")}}, 1.0);
                return float4(xanaduT.x, xanaduT.y, xanaduWidth > 2 ? xanaduT.z : 0.0, 1.0);
            }

            """).Append(PixelPaint.Painters(named + "_paint", named + "_here", shown)).ToString();
    }

    /// <summary>The last line before the one at <paramref name="start"/> with code on it, trimmed.</summary>
    private static string Previous(string code, int start)
    {
        string[] lines = code[..start].Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
            if (lines[i].Trim() is { Length: > 0 } text)
                return text;
        return "";
    }

    [GeneratedRegex(@"^\s*(?:const\s+)?(?<type>[A-Za-z_][\w.]*(?:<[^;=<>]*>)?)\s+(?<name>[A-Za-z_]\w*)\s*=(?!=)[^;{}]*(?<end>;)\s*$")]
    private static partial Regex Declared();

    [GeneratedRegex(@"^\s*(?<statement>(?<name>[A-Za-z_]\w*)(?:\s*\.\s*[A-Za-z_]\w*|\[[^\]]*\])*\s*(?:[-+*/%&|^]|<<|>>)?=(?!=)[^;{}]*(?<end>;))\s*$")]
    private static partial Regex Assigned();

    [GeneratedRegex(@"^(?:return|else|if|for|while|switch|case|do)$")]
    private static partial Regex Keyword();
}
