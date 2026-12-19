using System.Collections.Generic;
using System.Numerics;
using FreeTypeSharp;

namespace Xanadu.Rendering.Text;

/// <summary>A piece of a glyph's outline from <see cref="A"/> to <see cref="C"/>, bent towards <see cref="B"/>; a line's lies halfway along it.</summary>
internal readonly record struct GlyphEdge(Vector2 A, Vector2 B, Vector2 C)
{
    public static GlyphEdge Line(Vector2 a, Vector2 c) => new(a, (a + c) * 0.5f, c);

    public Vector2 StartDirection => B != A ? B - A : C - A;

    public Vector2 EndDirection => C != B ? C - B : C - A;

    /// <summary>The edge's part between <paramref name="from"/> and <paramref name="to"/> (0..1 along it).</summary>
    public GlyphEdge Part(float from, float to)
    {
        Vector2 start = At(from), end = At(to);
        return new GlyphEdge(start, start + Vector2.Lerp(B - A, C - B, from) * (to - from), end);
    }

    private Vector2 At(float t) => Vector2.Lerp(Vector2.Lerp(A, B, t), Vector2.Lerp(B, C, t), t);
}

/// <summary>Reads a glyph FreeType has loaded as closed contours of edges, in pixels from the pen, y up.</summary>
internal static unsafe class GlyphOutline
{
    private const int OnCurve = 1, Cubic = 2;

    /// <summary>Quadratics a cubic is cut into.</summary>
    private const int CubicParts = 4;

    public static List<GlyphEdge[]> Read(in FT_Outline_ outline)
    {
        var contours = new List<GlyphEdge[]>(outline.n_contours);
        var edges = new List<GlyphEdge>();
        int first = 0;
        for (int c = 0; c < outline.n_contours; c++)
        {
            int last = outline.contours[c];
            edges.Clear();
            if (last - first >= 1)
                ReadContour(outline, first, last - first + 1, edges);
            if (edges.Count > 0)
                contours.Add([.. edges]);
            first = last + 1;
        }
        return contours;
    }

    /// <summary>
    /// Where a glyph wants a whole pixel across: the side of its tallest upright stem, or without one its ink's left, in
    /// pixels from the pen.
    /// </summary>
    public static float Stem(List<GlyphEdge[]> contours, float least)
    {
        var sides = new SortedDictionary<int, float>();
        float left = float.PositiveInfinity;
        foreach (GlyphEdge[] contour in contours)
            foreach (GlyphEdge edge in contour)
            {
                left = MathF.Min(left, edge.A.X);
                Vector2 way = Vector2.Abs(edge.C - edge.A);
                if (way.X > way.Y * 0.02f)
                    continue;
                int side = (int)MathF.Round(edge.A.X * 4);
                sides[side] = sides.GetValueOrDefault(side) + way.Y;
            }
        (float at, float tallest) = (float.IsFinite(left) ? left : 0, least);
        foreach ((int side, float tall) in sides)
            if (tall > tallest)
                (at, tallest) = (side / 4f, tall);
        return at;
    }

    private static void ReadContour(in FT_Outline_ outline, int first, int count, List<GlyphEdge> edges)
    {
        FT_Vector_* points = outline.points + first;
        byte* tags = outline.tags + first;
        Vector2 point(int i) => new(points[i % count].x / 64f, points[i % count].y / 64f);
        int tag(int i) => tags[i % count] & (OnCurve | Cubic);

        // Start on the curve: at a point of it, or halfway between two controls where there is none.
        int start = 0;
        while (start < count && tag(start) != OnCurve)
            start++;
        bool none = start == count;
        if (none)
            start = 0;
        Vector2 from = none ? (point(count - 1) + point(0)) * 0.5f : point(start);
        int i = none ? 0 : 1, end = none ? count : count + 1;
        while (i < end)
        {
            Vector2 p = point(start + i);
            switch (tag(start + i))
            {
                case OnCurve:
                    add(GlyphEdge.Line(from, p));
                    i++;
                    break;
                case Cubic:
                    Vector2 second = point(start + i + 1), to = point(start + i + 2);
                    AddCubic(from, p, second, to, add);
                    from = to;
                    i += 3;
                    break;
                default:
                    Vector2 next = point(start + i + 1);
                    bool on = tag(start + i + 1) == OnCurve;
                    add(new GlyphEdge(from, p, on ? next : (p + next) * 0.5f));
                    i += on ? 2 : 1;
                    break;
            }
        }

        void add(GlyphEdge edge)
        {
            if (edge.A != edge.C)
                edges.Add(edge);
            from = edge.C;
        }
    }

    private static void AddCubic(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Action<GlyphEdge> add)
    {
        Vector2 from = a, slope = 3 * (b - a);
        for (int k = 1; k <= CubicParts; k++)
        {
            float t = k / (float)CubicParts, u = 1 - t;
            Vector2 to = u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
            Vector2 toSlope = 3 * u * u * (b - a) + 6 * u * t * (c - b) + 3 * t * t * (d - c);
            // The quadratic nearest the part: its control is the mean of the two the cubic's ends ask for.
            add(new GlyphEdge(from, (from + to) * 0.5f + (slope - toSlope) / (4 * CubicParts), to));
            (from, slope) = (to, toSlope);
        }
    }
}
