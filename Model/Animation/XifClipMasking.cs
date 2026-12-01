using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Core.Rendering;

namespace Xanadu.Model.Animation;

/// <summary>
/// Clips child attachment triangles against a parent attachment's 2D silhouette
/// ("color inside the lines") while preserving vertex colors and UVs via linear interpolation.
/// </summary>
public static class XifClipMasking
{
    private const int CurveSteps = 6;
    private const float Epsilon = 1e-5f;

    private readonly record struct ClipVertex(Vector2 Pos, Color Color, Vector2 Uv);

    /// <summary>
    /// Extracts screen-space triangles representing the filled silhouette of
    /// <paramref name="geometry"/> transformed by <paramref name="toScreen"/>,
    /// sampling quadratic Bézier curves smoothly so clip masks wrap curved edges.
    /// </summary>
    public static void ExtractSilhouette(XifGeometry geometry, Transform2D toScreen, List<Vector2> outTriangles)
    {
        foreach (XifPolygon polygon in geometry.Polygons)
        {
            Vector2[] outline = polygon.Kind == XifShapeKind.Curve
                ? SampleCurveOutline(polygon.Points)
                : [.. polygon.Points];
            if (outline.Length < 3)
                continue;

            int[] indices = Triangulate.Polygon(outline);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector2 a = toScreen * outline[indices[i]];
                Vector2 b = toScreen * outline[indices[i + 1]];
                Vector2 c = toScreen * outline[indices[i + 2]];
                float area = Cross(b - a, c - a);
                if (MathF.Abs(area) < Epsilon)
                    continue;
                // Store consistently CCW (positive cross product in screen coords).
                if (area > 0f)
                {
                    outTriangles.Add(a);
                    outTriangles.Add(b);
                    outTriangles.Add(c);
                }
                else
                {
                    outTriangles.Add(a);
                    outTriangles.Add(c);
                    outTriangles.Add(b);
                }
            }
        }
    }

    /// <summary>
    /// Clips a set of screen-space triangles against <paramref name="maskTriangles"/>
    /// (triples of CCW vertices) and appends the clipped triangles with interpolated
    /// colors and UVs to the output lists.
    /// </summary>
    public static void ClipTriangles(
        IReadOnlyList<Vector2> maskTriangles,
        ReadOnlySpan<Vector2> srcPoints,
        ReadOnlySpan<Color> srcColors,
        ReadOnlySpan<Vector2> srcUvs,
        List<Vector2> outPoints,
        List<Color> outColors,
        List<Vector2> outUvs)
    {
        if (maskTriangles.Count < 3 || srcPoints.Length < 3)
            return;

        var polyA = new List<ClipVertex>(8);
        var polyB = new List<ClipVertex>(8);

        for (int s = 0; s + 2 < srcPoints.Length; s += 3)
        {
            Vector2 s0 = srcPoints[s], s1 = srcPoints[s + 1], s2 = srcPoints[s + 2];
            BoundsOf(s0, s1, s2, out float sMinX, out float sMinY, out float sMaxX, out float sMaxY);

            for (int m = 0; m + 2 < maskTriangles.Count; m += 3)
            {
                Vector2 m0 = maskTriangles[m], m1 = maskTriangles[m + 1], m2 = maskTriangles[m + 2];
                BoundsOf(m0, m1, m2, out float mMinX, out float mMinY, out float mMaxX, out float mMaxY);
                if (sMaxX < mMinX || sMinX > mMaxX || sMaxY < mMinY || sMinY > mMaxY)
                    continue;

                polyA.Clear();
                polyA.Add(new ClipVertex(s0, srcColors[s], srcUvs[s]));
                polyA.Add(new ClipVertex(s1, srcColors[s + 1], srcUvs[s + 1]));
                polyA.Add(new ClipVertex(s2, srcColors[s + 2], srcUvs[s + 2]));

                ClipEdge(polyA, polyB, m0, m1);
                if (polyB.Count < 3) continue;
                ClipEdge(polyB, polyA, m1, m2);
                if (polyA.Count < 3) continue;
                ClipEdge(polyA, polyB, m2, m0);
                if (polyB.Count < 3) continue;

                ClipVertex pivot = polyB[0];
                for (int k = 1; k + 1 < polyB.Count; k++)
                {
                    ClipVertex v1 = polyB[k];
                    ClipVertex v2 = polyB[k + 1];
                    if (MathF.Abs(Cross(v1.Pos - pivot.Pos, v2.Pos - pivot.Pos)) < Epsilon)
                        continue;
                    outPoints.Add(pivot.Pos);
                    outColors.Add(pivot.Color);
                    outUvs.Add(pivot.Uv);
                    outPoints.Add(v1.Pos);
                    outColors.Add(v1.Color);
                    outUvs.Add(v1.Uv);
                    outPoints.Add(v2.Pos);
                    outColors.Add(v2.Color);
                    outUvs.Add(v2.Uv);
                }
            }
        }
    }

    private static void ClipEdge(List<ClipVertex> input, List<ClipVertex> output, Vector2 edgeA, Vector2 edgeB)
    {
        output.Clear();
        if (input.Count == 0)
            return;

        Vector2 edge = edgeB - edgeA;
        ClipVertex prev = input[^1];
        float prevSide = Cross(edge, prev.Pos - edgeA);
        bool prevIn = prevSide >= -Epsilon;

        for (int i = 0; i < input.Count; i++)
        {
            ClipVertex curr = input[i];
            float currSide = Cross(edge, curr.Pos - edgeA);
            bool currIn = currSide >= -Epsilon;

            if (currIn)
            {
                if (!prevIn)
                    output.Add(Intersect(prev, curr, prevSide, currSide));
                output.Add(curr);
            }
            else if (prevIn)
            {
                output.Add(Intersect(prev, curr, prevSide, currSide));
            }

            prev = curr;
            prevSide = currSide;
            prevIn = currIn;
        }
    }

    private static ClipVertex Intersect(ClipVertex a, ClipVertex b, float sideA, float sideB)
    {
        float denom = sideA - sideB;
        float t = MathF.Abs(denom) > 1e-8f ? Math.Clamp(sideA / denom, 0f, 1f) : 0.5f;
        return new ClipVertex(
            a.Pos.Lerp(b.Pos, t),
            a.Color.Lerp(b.Color, t),
            a.Uv.Lerp(b.Uv, t));
    }

    private static Vector2[] SampleCurveOutline(List<Vector2> cage)
    {
        if (cage.Count < 4 || cage.Count % 2 != 0)
            return [];

        int segments = cage.Count / 2;
        var sampled = new List<Vector2>(segments * CurveSteps);
        for (int i = 0; i < cage.Count; i += 2)
        {
            Vector2 p0 = cage[i];
            Vector2 c = cage[i + 1];
            Vector2 p1 = cage[(i + 2) % cage.Count];
            sampled.Add(p0);
            for (int step = 1; step < CurveSteps; step++)
            {
                float t = step / (float)CurveSteps;
                float u = 1f - t;
                sampled.Add(u * u * p0 + 2f * u * t * c + t * t * p1);
            }
        }
        return [.. sampled];
    }

    private static void BoundsOf(Vector2 a, Vector2 b, Vector2 c, out float minX, out float minY, out float maxX, out float maxY)
    {
        minX = MathF.Min(a.X, MathF.Min(b.X, c.X));
        minY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
        maxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
        maxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
