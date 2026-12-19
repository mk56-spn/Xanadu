using System.Numerics;

namespace Xanadu.Rendering.Text;

/// <summary>
/// A character's cell as a multi-channel distance field, the way msdfgen makes one: each of red, green and blue is the
/// distance to the nearest edge of that channel (<see cref="MsdfEdges"/>), carried on past the edge's ends, and the median
/// of the three is the glyph's, with its corners. Contours may overlap, as the variable fonts' do. The plain field goes in
/// alpha, says which texels are near an edge at all, and stands in where the median has the wrong side.
/// </summary>
internal static class MsdfGlyph
{
    private const int Width = ShaderFont.CellWidth, Height = ShaderFont.CellHeight, Spread = ShaderFont.Spread;

    /// <summary>Texels the channels reach either side of the edge (<c>TextInkReach</c> in engine/text.xs).</summary>
    private const float Reach = 4;

    /// <summary>How far from an edge the plain field's side is believed over the median's, in texels.</summary>
    private const float Sure = 0.5f;

    /// <summary>The cell's RGBA, from its coloured outline (pixels from the pen, y up) and its plain field (128 on the edge).</summary>
    public static byte[] Render(MsdfContour[] contours, ReadOnlySpan<byte> plain)
    {
        var field = new Vector3[Width * Height];
        Span<Nearest> near = stackalloc Nearest[contours.Length];
        for (int i = 0; i < field.Length; i++)
        {
            float wide = (plain[i] - 128) * Spread / 128f;
            field[i] = new Vector3(wide);
            if (contours.Length == 0 || MathF.Abs(wide) > Reach + 2)
                continue;

            var at = new Vector2(i % Width + 0.5f - Spread, ShaderFont.Baseline + Spread - (i / Width + 0.5f));
            Vector3 sharp = Distance(contours, near, at);
            if (MathF.Abs(wide) < Sure || Median(sharp) * wide > 0)
                field[i] = sharp;
        }

        bool[] clashes = Clashes(field);
        byte[] rgba = new byte[field.Length * 4];
        for (int i = 0; i < field.Length; i++)
        {
            Vector3 value = clashes[i] ? new Vector3(Median(field[i])) : field[i];
            rgba[i * 4] = Pack(value.X);
            rgba[i * 4 + 1] = Pack(value.Y);
            rgba[i * 4 + 2] = Pack(value.Z);
            rgba[i * 4 + 3] = plain[i];
        }
        return rgba;
    }

    private static byte Pack(float distance) => (byte)Math.Clamp(MathF.Round((distance / Reach + 1) * 127.5f), 0, 255);

    private static float Median(Vector3 v) => MathF.Max(MathF.Min(v.X, v.Y), MathF.Min(MathF.Max(v.X, v.Y), v.Z));

    /// <summary>The three distances at <paramref name="p"/>, with overlapping contours joined (msdfgen's OverlappingContourCombiner).</summary>
    private static Vector3 Distance(MsdfContour[] contours, Span<Nearest> near, Vector2 p)
    {
        Nearest whole = Nearest.None, inner = Nearest.None, outer = Nearest.None;
        for (int i = 0; i < contours.Length; i++)
        {
            Nearest contour = Nearest.None;
            foreach (MsdfEdge edge in contours[i].Edges)
                contour.Add(edge, p);
            near[i] = contour;
            whole.Merge(contour);
            float own = Median(contour.Distances(p));
            if (contours[i].Winding > 0 && own >= 0)
                inner.Merge(contour);
            if (contours[i].Winding < 0 && own <= 0)
                outer.Merge(contour);
        }

        Vector3 all = whole.Distances(p);
        if (contours.Length == 1)
            return all;

        float innerMost = Median(inner.Distances(p)), outerMost = Median(outer.Distances(p));
        Vector3 best;
        int winding;
        if (innerMost >= 0 && MathF.Abs(innerMost) <= MathF.Abs(outerMost))
        {
            (best, winding) = (inner.Distances(p), 1);
            for (int i = 0; i < contours.Length; i++)
            {
                Vector3 own = near[i].Distances(p);
                if (contours[i].Winding > 0 && MathF.Abs(Median(own)) < MathF.Abs(outerMost) && Median(own) > Median(best))
                    best = own;
            }
        }
        else if (outerMost <= 0 && MathF.Abs(outerMost) < MathF.Abs(innerMost))
        {
            (best, winding) = (outer.Distances(p), -1);
            for (int i = 0; i < contours.Length; i++)
            {
                Vector3 own = near[i].Distances(p);
                if (contours[i].Winding < 0 && MathF.Abs(Median(own)) < MathF.Abs(innerMost) && Median(own) < Median(best))
                    best = own;
            }
        }
        else
            return all;

        for (int i = 0; i < contours.Length; i++)
        {
            Vector3 own = near[i].Distances(p);
            if (contours[i].Winding != winding && Median(own) * Median(best) >= 0 && MathF.Abs(Median(own)) < MathF.Abs(Median(best)))
                best = own;
        }
        return Median(best) == Median(all) ? all : best;
    }

    /// <summary>The texels whose channels swap with a neighbour's without an edge between them: filtering would draw a speck there.</summary>
    private static bool[] Clashes(Vector3[] field)
    {
        bool[] clashes = new bool[field.Length];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((dx, dy) != (0, 0) && nx >= 0 && ny >= 0 && nx < Width && ny < Height
                            && Clash(field[y * Width + x], field[ny * Width + nx], MathF.Abs(dx) + MathF.Abs(dy) + 0.001f))
                            clashes[y * Width + x] = true;
                    }
        return clashes;
    }

    private static bool Clash(Vector3 a, Vector3 b, float least)
    {
        int inA = Inside(a), inB = Inside(b);
        if (inA >= 2 != inB >= 2 || inA is 0 or 3 || inB is 0 or 3)
            return false;
        // Two channels change side, in turn; the third doesn't.
        bool x = a.X > 0 != b.X > 0, y = a.Y > 0 != b.Y > 0, z = a.Z > 0 != b.Z > 0;
        (int first, int second, int third) = x && y ? (0, 1, 2) : x && z ? (0, 2, 1) : y && z ? (1, 2, 0) : (-1, -1, -1);
        return first >= 0 && MathF.Abs(a[first] - b[first]) >= least && MathF.Abs(a[second] - b[second]) >= least
            && MathF.Abs(a[third]) >= MathF.Abs(b[third]);
    }

    private static int Inside(Vector3 v) => (v.X > 0 ? 1 : 0) + (v.Y > 0 ? 1 : 0) + (v.Z > 0 ? 1 : 0);

    /// <summary>Each channel's nearest edge to a point.</summary>
    private struct Nearest
    {
        private EdgeDistance _red, _green, _blue;

        public static Nearest None => new() { _red = EdgeDistance.Far, _green = EdgeDistance.Far, _blue = EdgeDistance.Far };

        public void Add(in MsdfEdge edge, Vector2 p)
        {
            EdgeDistance found = EdgeDistance.To(edge.Edge, p);
            if ((edge.Channels & MsdfChannels.Red) != 0 && found.Nearer(_red)) _red = found;
            if ((edge.Channels & MsdfChannels.Green) != 0 && found.Nearer(_green)) _green = found;
            if ((edge.Channels & MsdfChannels.Blue) != 0 && found.Nearer(_blue)) _blue = found;
        }

        public void Merge(in Nearest other)
        {
            if (other._red.Nearer(_red)) _red = other._red;
            if (other._green.Nearer(_green)) _green = other._green;
            if (other._blue.Nearer(_blue)) _blue = other._blue;
        }

        public readonly Vector3 Distances(Vector2 p) => new(_red.Carried(p), _green.Carried(p), _blue.Carried(p));
    }
}
