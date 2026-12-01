using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>One shape as the GPU drew it: its first run's placement, and where the canvas it was drawn on sits from the preview's centre (a panel of <c>xanadu.steps</c>; zero for the whole).</summary>
public readonly record struct SitedShape(Similarity Run, Vector2 Canvas)
{
    /// <summary>The run placed on the preview, <paramref name="after"/> (what the chain does after its first run) between.</summary>
    public Similarity On(Similarity after) => new Similarity(Canvas, 0, 1).After(after.After(Run));
}

/// <summary>
/// Where the GPU put each shape of the code (Docs/shader-ide.md K1), so the IDE's handles sit on what was drawn
/// rather than on what the CPU can work out from literals. The IDE's compile marks each shape chain
/// (<see cref="SlangShapeChains"/>) at the end of its first run of placement steps with <c>.xanaduShapeSite(n)</c>,
/// n its place in <see cref="SlangShapeChains.Find"/> (<see cref="Sited"/>); with <see cref="Canvas"/> declared, a
/// generated pass runs the stack's shade on a canvas of that size at <see cref="Grid"/>² pixels, a thread each, every
/// marked shape drawn reporting its placement (<c>xanadu.shape</c>: <c>probingShapes</c>), and copies them into the
/// thread's region of the <c>[Reported]</c> <see cref="List"/>. Several pixels find a shape drawn in several panels
/// (<c>xanadu.steps</c>) or in a loop: each is an instance. One more thread runs at the pixel the uniform's z and w
/// name (the pointer), where each shape also reports its distance: what a press there would pick
/// (<see cref="Picked"/>). Anywhere else the marker gives its shape back untouched.
/// </summary>
public static partial class ShapeSites
{
    /// <summary>The uniform that asks for the pass: the canvas the shade is run on (width, height), and the pixel picked from (x, y from the top left).</summary>
    public const string Canvas = "xanaduShapeCanvas";

    /// <summary>What the pass reports: a region a thread, each a count, then two float4 a shape drawn (see <c>xanadu.shape</c>).</summary>
    public const string List = "xanaduShapeSites";

    /// <summary>Shapes a thread has room for (<c>shape.slang</c>'s PROBED_SHAPES), and the float4s of its region.</summary>
    public const int Most = 16, Region = 1 + Most * 2;

    /// <summary>Pixels a side the shade is run at; the pick's pixel runs after them.</summary>
    public const int Grid = 8;

    private const int Threads = Grid * Grid + 1;

    private const string Marker = "xanaduShapeSite", Pass = "xanaduShapeSites_run", Label = "shape sites (generated)";

    /// <summary><paramref name="text"/> with every shape chain marked as shape number n, each on the line it was.</summary>
    public static string Sited(string text, SlangHandleTags tags)
    {
        List<ShapeChain> chains = SlangShapeChains.Find(text, tags, _ => null);
        var ends = new List<(int At, int Site)>(chains.Count);
        for (int n = 0; n < chains.Count; n++)
        {
            ShapeChain chain = chains[n];
            int run = ShapePlacement.FirstRunEnd(chain);
            ends.Add((run == 0 ? chain.Close + 1 : chain.Steps[run - 1].Close + 1, n));
        }

        var sited = new StringBuilder(text);
        ends.Sort((a, b) => b.At.CompareTo(a.At));
        foreach ((int at, int site) in ends)
            sited.Insert(at, $".{Marker}({site})");
        return sited.ToString();
    }

    /// <summary>
    /// <paramref name="source"/> with the report pass called at the end of <c>graph()</c> (a stack without one gets
    /// one): only when it asks (<see cref="Canvas"/>), has marked shapes and a shade to run.
    /// </summary>
    public static string Lower(string source)
    {
        string code = BuildText.Blank(source);
        if (!Asked().IsMatch(code) || !code.Contains($".{Marker}(", StringComparison.Ordinal)
            || ShadeSignature.Arguments(source, out _) is not { } arguments)
            return source;

        string generated = $$"""

            #line 1 "{{Label}}"
            import xanadu.shape;
            [Reported] [Size({{Threads * Region}})] List<float4> {{List}};
            [Pass({{Threads}}, over: {{Threads}})]
            void {{Pass}}(uint t)
            {
                float2 size = max({{Canvas}}.xy, float2(1.0));
                float2 pixel = t == {{Grid * Grid}} ? {{Canvas}}.zw : (float2(t % {{Grid}}, t / {{Grid}}) + 0.5) / {{Grid}}.0 * size;
                probingShapes = true;
                probedShapeCount = 0;
                ItemInput i = tracedInput(pixel, float2(0.0), float2(size.x, 0.0), float2(0.0, size.y));
                shade({{arguments}});
                probingShapes = false;
                uint at = t * {{Region}};
                {{List}}[at] = float4(float(probedShapeCount), 0.0, 0.0, 0.0);
                for (uint k = 0; k < probedShapeCount; k++)
                {
                    float4 offset = probedShapes[k * 2 + 1];
                    {{List}}[at + 1 + k * 2] = probedShapes[k * 2];
                    {{List}}[at + 2 + k * 2] = float4(offset.xy, pixel - size * 0.5 - offset.zw);
                }
            }

            """;
        Match entry = Entry().Match(code);
        if (!entry.Success)
            return source + generated + $"void graph() {{ {Pass}(); }}\n";
        int close = BuildText.Matching(code, code.IndexOf('{', entry.Index + entry.Length));
        if (close < 0)
            return source;
        // On the closing brace's line, so every line after keeps its number.
        return source[..close] + $" {Pass}();" + source[close..] + generated;
    }

    /// <summary>
    /// Each site's instances from a report (<see cref="List"/> as bytes), told apart by where they were drawn, in the
    /// order the pixels found them (row by row, so a split's last panel comes last).
    /// </summary>
    public static Dictionary<int, List<SitedShape>> Read(ReadOnlySpan<byte> report)
    {
        ReadOnlySpan<Vector4> all = MemoryMarshal.Cast<byte, Vector4>(report);
        var sites = new Dictionary<int, List<SitedShape>>();
        for (int at = 0; at + Region <= Math.Min(all.Length, Grid * Grid * Region); at += Region)
        {
            foreach ((int site, SitedShape shape, _) in Drawn(all, at))
            {
                if (!sites.TryGetValue(site, out List<SitedShape>? instances))
                    sites[site] = instances = [];
                if (!instances.Contains(shape))
                    instances.Add(shape);
            }
        }

        return sites;
    }

    /// <summary>
    /// What a press at the picked pixel takes from a report: the shape painted last among those it is inside, else the
    /// one whose edge is nearest, if within <paramref name="reach"/>; null for none.
    /// </summary>
    public static (int Site, SitedShape Shape)? Picked(ReadOnlySpan<byte> report, float reach)
    {
        ReadOnlySpan<Vector4> all = MemoryMarshal.Cast<byte, Vector4>(report);
        (int Site, SitedShape Shape, float Edge)? best = null;
        if (all.Length < Threads * Region)
            return null;
        foreach ((int site, SitedShape shape, float edge) in Drawn(all, Grid * Grid * Region))
        {
            // Painted later is on top: an inside one replaces anything; an outside one only a farther outside one.
            if (edge <= 0 || (edge < reach && (best is not { } had || (had.Edge > 0 && edge < had.Edge))))
                best = (site, shape, edge);
        }

        return best is { } picked ? (picked.Site, picked.Shape) : null;
    }

    /// <summary>The shapes one thread reported, in the order it drew them, with their distances from its pixel.</summary>
    private static List<(int Site, SitedShape Shape, float Edge)> Drawn(ReadOnlySpan<Vector4> all, int at)
    {
        var found = new List<(int, SitedShape, float)>();
        for (int k = 0; k < Math.Min((int)all[at].X, Most); k++)
        {
            Vector4 kind = all[at + 1 + k * 2], offset = all[at + 2 + k * 2];
            var shape = new SitedShape(new Similarity(new Vector2(offset.X, offset.Y), kind.Y, kind.Z),
                new Vector2(MathF.Round(offset.Z * 4) / 4, MathF.Round(offset.W * 4) / 4));
            found.Add(((int)kind.X, shape, kind.W));
        }

        return found;
    }

    [GeneratedRegex(@"\buniform\s+float4\s+xanaduShapeCanvas\s*;")]
    private static partial Regex Asked();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)")]
    private static partial Regex Entry();
}
