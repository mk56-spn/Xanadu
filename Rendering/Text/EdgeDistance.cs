using System.Numerics;

namespace Xanadu.Rendering.Text;

/// <summary>
/// How far a point is from an edge, positive on its ink's side. <paramref name="Slant"/> breaks the tie between two edges
/// whose shared end is nearest (the one met more squarely wins), and <paramref name="Along"/> says where on the edge the
/// nearest point is, past 0..1 beyond its ends.
/// </summary>
internal readonly record struct EdgeDistance(float Distance, float Slant, float Along, GlyphEdge Edge)
{
    public static EdgeDistance Far => new(-1e9f, 1, 0.5f, default);

    public bool Nearer(in EdgeDistance other)
    {
        float own = MathF.Abs(Distance), their = MathF.Abs(other.Distance);
        return own < their || (own == their && Slant < other.Slant);
    }

    /// <summary>The distance with the edge carried straight on past its ends.</summary>
    public float Carried(Vector2 p)
    {
        if (Along is >= 0 and <= 1)
            return Distance;
        bool before = Along < 0;
        Vector2 way = Vector2.Normalize(before ? Edge.StartDirection : Edge.EndDirection), from = p - (before ? Edge.A : Edge.C);
        float past = Vector2.Dot(from, way), across = MsdfEdges.Cross(way, from);
        return (before ? past < 0 : past > 0) && MathF.Abs(across) <= MathF.Abs(Distance) ? across : Distance;
    }

    public static EdgeDistance To(in GlyphEdge edge, Vector2 p)
    {
        Vector2 toA = edge.A - p, toC = edge.C - p, start = edge.StartDirection, end = edge.EndDirection;
        float best = Signed(start, toA), along = -Vector2.Dot(toA, start) / start.LengthSquared();
        float last = Signed(end, toC);
        if (MathF.Abs(last) < MathF.Abs(best))
            (best, along) = (last, 1 - Vector2.Dot(toC, end) / end.LengthSquared());

        // The curve is toA + 2t·ab + t²·bend; nearest where its slope is square to the way to it.
        Vector2 ab = edge.B - edge.A, bend = edge.C - edge.B - ab;
        Span<float> roots = stackalloc float[3];
        int count = Roots(bend.LengthSquared(), 3 * Vector2.Dot(ab, bend), 2 * ab.LengthSquared() + Vector2.Dot(toA, bend), Vector2.Dot(toA, ab), roots);
        for (int i = 0; i < count; i++)
        {
            float t = roots[i];
            if (t is <= 0 or >= 1)
                continue;
            float distance = Signed(ab + t * bend, toA + 2 * t * ab + t * t * bend);
            if (MathF.Abs(distance) <= MathF.Abs(best))
                (best, along) = (distance, t);
        }

        if (along is >= 0 and <= 1)
            return new EdgeDistance(best, 0, along, edge);
        (Vector2 way, Vector2 to) = along < 0.5f ? (start, toA) : (end, toC);
        return new EdgeDistance(best, MathF.Abs(Vector2.Dot(Vector2.Normalize(way), Vector2.Normalize(to))), along, edge);
    }

    private static float Signed(Vector2 way, Vector2 to) => MsdfEdges.Cross(way, to) > 0 ? -to.Length() : to.Length();

    /// <summary>The real roots of at³ + bt² + ct + d.</summary>
    private static int Roots(double a, double b, double c, double d, Span<float> roots)
    {
        if (Math.Abs(a) < 1e-9 || Math.Abs(b / a) > 1e6)
            return Quadratic(b, c, d, roots);
        (b, c, d) = (b / a, c / a, d / a);
        double q = (b * b - 3 * c) / 9, r = (b * (2 * b * b - 9 * c) + 27 * d) / 54, third = b / 3;
        if (r * r < q * q * q)
        {
            double angle = Math.Acos(Math.Clamp(r / Math.Sqrt(q * q * q), -1, 1)), size = -2 * Math.Sqrt(q);
            for (int i = 0; i < 3; i++)
                roots[i] = (float)(size * Math.Cos((angle + (i - 1) * Math.Tau) / 3) - third);
            return 3;
        }
        double u = (r < 0 ? 1 : -1) * Math.Cbrt(Math.Abs(r) + Math.Sqrt(r * r - q * q * q)), v = u == 0 ? 0 : q / u;
        roots[0] = (float)(u + v - third);
        if (Math.Abs(u - v) > 1e-12 * Math.Abs(u + v))
            return 1;
        roots[1] = (float)(-0.5 * (u + v) - third);
        return 2;
    }

    private static int Quadratic(double a, double b, double c, Span<float> roots)
    {
        if (Math.Abs(a) < 1e-9 || Math.Abs(b / a) > 1e9)
        {
            if (b == 0)
                return 0;
            roots[0] = (float)(-c / b);
            return 1;
        }
        double under = b * b - 4 * a * c;
        if (under < 0)
            return 0;
        under = Math.Sqrt(under);
        roots[0] = (float)((-b + under) / (2 * a));
        roots[1] = (float)((-b - under) / (2 * a));
        return 2;
    }
}
