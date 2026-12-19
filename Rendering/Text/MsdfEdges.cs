using System.Collections.Generic;
using System.Numerics;

namespace Xanadu.Rendering.Text;

/// <summary>The channels of a multi-channel field an edge is drawn in.</summary>
[Flags]
internal enum MsdfChannels : byte
{
    Red = 1, Green = 2, Blue = 4,
    Yellow = Red | Green, Magenta = Red | Blue, Cyan = Green | Blue, White = Red | Green | Blue,
}

/// <summary>An outline's edge with its channels.</summary>
internal readonly record struct MsdfEdge(GlyphEdge Edge, MsdfChannels Channels);

/// <summary>A contour's edges and which way round it goes: 1 encloses ink, -1 a hole.</summary>
internal sealed record MsdfContour(MsdfEdge[] Edges, int Winding);

/// <summary>
/// Gives a glyph's edges their channels, as msdfgen's simple colouring does: the two edges meeting at a corner share one
/// channel only, so the median of the three keeps the corner a single field would round off.
/// </summary>
internal static class MsdfEdges
{
    /// <summary>The sine of the bend (about 8 degrees) past which two edges meet in a corner.</summary>
    private const float CornerSine = 0.1411f;

    private static readonly MsdfChannels[] Wheel = [MsdfChannels.Cyan, MsdfChannels.Magenta, MsdfChannels.Yellow];

    public static MsdfContour[] Colour(List<GlyphEdge[]> contours)
    {
        // Fonts differ in which way round ink goes; the outer contours outweigh their holes.
        float total = 0;
        foreach (GlyphEdge[] contour in contours)
            total += Area(contour);
        int way = total < 0 ? -1 : 1;

        var made = new MsdfContour[contours.Count];
        for (int i = 0; i < made.Length; i++)
        {
            GlyphEdge[] edges = contours[i];
            int winding = Area(edges) * way < 0 ? -1 : 1;
            if (way < 0)
                edges = Reversed(edges);
            made[i] = new MsdfContour(ColourContour(edges), winding);
        }
        return made;
    }

    private static MsdfEdge[] ColourContour(GlyphEdge[] edges)
    {
        var corners = new List<int>();
        for (int i = 0; i < edges.Length; i++)
            if (IsCorner(edges[(i + edges.Length - 1) % edges.Length].EndDirection, edges[i].StartDirection))
                corners.Add(i);

        var made = new MsdfEdge[edges.Length];
        if (corners.Count == 0)
        {
            for (int i = 0; i < edges.Length; i++)
                made[i] = new MsdfEdge(edges[i], MsdfChannels.White);
            return made;
        }

        if (corners.Count == 1)
        {
            // A teardrop: its one corner's two sides differ, with white between them.
            int from = corners[0];
            if (edges.Length < 3)
            {
                edges = Thirds(edges);
                made = new MsdfEdge[edges.Length];
                from *= 3;
            }
            for (int i = 0; i < edges.Length; i++)
            {
                MsdfChannels channels = (3 * i / edges.Length) switch { 0 => MsdfChannels.Magenta, 1 => MsdfChannels.White, _ => MsdfChannels.Yellow };
                made[(from + i) % edges.Length] = new MsdfEdge(edges[(from + i) % edges.Length], channels);
            }
            return made;
        }

        // Round the wheel corner by corner; the last run must differ from the first as well as from the one before it.
        int run = 0, colour = 0;
        for (int i = 0; i < edges.Length; i++)
        {
            int at = (corners[0] + i) % edges.Length;
            if (i > 0 && corners.Contains(at))
            {
                run++;
                colour = (colour + 1) % 3;
                if (run == corners.Count - 1 && colour == 0)
                    colour = 1;
            }
            made[at] = new MsdfEdge(edges[at], Wheel[colour]);
        }
        return made;
    }

    private static GlyphEdge[] Thirds(GlyphEdge[] edges)
    {
        var made = new GlyphEdge[edges.Length * 3];
        for (int i = 0; i < made.Length; i++)
            made[i] = edges[i / 3].Part(i % 3 / 3f, (i % 3 + 1) / 3f);
        return made;
    }

    private static GlyphEdge[] Reversed(GlyphEdge[] edges)
    {
        var made = new GlyphEdge[edges.Length];
        for (int i = 0; i < made.Length; i++)
        {
            GlyphEdge edge = edges[^(i + 1)];
            made[i] = new GlyphEdge(edge.C, edge.B, edge.A);
        }
        return made;
    }

    private static bool IsCorner(Vector2 into, Vector2 from)
    {
        (into, from) = (Vector2.Normalize(into), Vector2.Normalize(from));
        return Vector2.Dot(into, from) <= 0 || MathF.Abs(Cross(into, from)) > CornerSine;
    }

    private static float Area(GlyphEdge[] edges)
    {
        float area = 0;
        foreach (GlyphEdge edge in edges)
            area += Cross(edge.A, edge.B) + Cross(edge.B, edge.C);
        return area;
    }

    public static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
