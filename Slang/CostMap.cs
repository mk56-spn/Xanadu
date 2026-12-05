using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The per-pixel cost map: one file of a stack with each pixel function timed by the GPU's own clock
/// (<c>xanadu.cycles</c>), from its opening brace to what it puts out. The cycles are added to the frame's range
/// (<see cref="FrameRanges"/>, slot <see cref="Slot"/>) and the output (<see cref="PixelPaint"/>) becomes them on
/// inferno on a log scale, from last frame's cheapest pixel (black) to its dearest (pale yellow), so a few
/// outliers don't flatten the rest. The clock is the core's, so a pixel counts
/// its waits too: what a pixel costs where it runs, not an instruction count. No line of the file moves.
/// </summary>
public static partial class CostMap
{
    /// <summary>The frame range the map keeps its cycles in.</summary>
    public const int Slot = 1;

    private const string Prefix = "xanaduCost";

    /// <summary>
    /// <paramref name="text"/> (the file the stack labels <paramref name="label"/>) with its pixel functions timed and
    /// painted; <paramref name="heads"/> are the lines (from 1) their names stand on. Unchanged when it has none.
    /// </summary>
    public static string Instrument(string text, string label, out List<int> heads)
    {
        heads = [];
        string code = PixelPaint.Unquoted(BuildText.Blank(text));
        string named = PixelPaint.Named(Prefix, label);
        var edits = new List<(int At, int Length, string With)>();
        foreach (PixelPaint.Body body in PixelPaint.Bodies(code).Where(body => body.Pixel))
        {
            List<(int At, int Length, string With)> painted = [.. PixelPaint.Edits(code, body, named + "_paint")];
            if (painted.Count == 0)
                continue;
            // On the brace's line, so no line moves.
            edits.Add((body.Open, 0, $" {named}_began = cycleCount();"));
            edits.AddRange(painted);
            heads.Add(PixelPaint.Line(code, body.Open - 1 - body.Head.Length + Named().Match(body.Head).Index));
        }

        if (edits.Count == 0)
            return text;
        string shown = $"{named}_shown(xanaduC)";
        return PixelPaint.Apply(text, edits).Append($$"""

            #line 1 "cost (generated)"
            import xanadu.cycles;
            static uint {{named}}_began = 0;
            float4 {{named}}_shown(float4 c)
            {
                float xanaduSpent = float(cycleCount() - {{named}}_began);
                // A trace of the colour, too small to see, so the compiler keeps the work that made it.
                float xanaduKept = (c.r + c.g + c.b + c.a) * 1e-30;
                xanaduRangeAdd({{Slot}}u, xanaduSpent);
                float2 xanaduSpan = log2(max(xanaduRange({{Slot}}u), float2(1.0)));
                float xanaduT = (log2(max(xanaduSpent, 1.0)) - xanaduSpan.x) / max(xanaduSpan.y - xanaduSpan.x, 1e-6);
                return float4({{PixelPaint.Inferno("xanaduT")}} + xanaduKept, 1.0);
            }

            """).Append(PixelPaint.Painters(named + "_paint", "true", shown)).ToString();
    }

    /// <summary>A function's name, where its head names it.</summary>
    [GeneratedRegex(@"(?<=[A-Za-z_]\w*\s+)[A-Za-z_]\w*(?=\s*\()")]
    private static partial Regex Named();
}
