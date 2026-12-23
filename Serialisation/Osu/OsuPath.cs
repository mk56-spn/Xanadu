using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Serialisation.Osu;

/// <summary>A place on osu!'s playfield of 512x384 units.</summary>
internal readonly record struct OsuPoint(double X, double Y)
{
    public static OsuPoint operator +(OsuPoint a, OsuPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static OsuPoint operator -(OsuPoint a, OsuPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static OsuPoint operator *(OsuPoint a, double by) => new(a.X * by, a.Y * by);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public double To(OsuPoint other) => (other - this).Length;
}

/// <summary>A slider's line, worked out from its control points as straight pieces.</summary>
internal static class OsuPath
{
    private const int ArcSteps = 512, BezierSteps = 256, CatmullSteps = 64;

    /// <summary>
    /// The line of a slider of <paramref name="kind"/> (<c>L</c>, <c>P</c>, <c>B</c> or <c>C</c>), exactly <paramref name="length"/> long: cut
    /// there, or its last piece made longer. A length of 0 leaves it as it is.
    /// </summary>
    public static List<OsuPoint> Trace(char kind, IReadOnlyList<OsuPoint> points, double length)
    {
        List<OsuPoint> line = (kind, points.Count) switch
        {
            ('P', 3) => Arc(points[0], points[1], points[2]) ?? Beziers(points, false),
            ('C', _) => Catmull(points),
            _ => Beziers(points, kind == 'L'),
        };
        return length > 0 ? Cut(line, length) : line;
    }

    /// <summary>
    /// The fewest of a line's points that stay within <paramref name="most"/> of it (Douglas-Peucker), so its corners stay corners. A line that
    /// would need more than <paramref name="pieces"/> pieces is followed less closely.
    /// </summary>
    public static List<OsuPoint> Simple(List<OsuPoint> line, double most, int pieces)
    {
        List<OsuPoint> found = Simple(line, most);
        for (; found.Count - 1 > pieces; most *= 2)
            found = Simple(line, most * 2);
        return found;
    }

    private static List<OsuPoint> Simple(List<OsuPoint> line, double most)
    {
        var keep = new bool[line.Count];
        keep[0] = keep[^1] = true;
        var left = new Stack<(int, int)>([(0, line.Count - 1)]);
        while (left.TryPop(out (int From, int To) part))
        {
            OsuPoint a = line[part.From], along = line[part.To] - a;
            double whole = Math.Max(along.X * along.X + along.Y * along.Y, 1e-12), far = 0;
            int at = 0;
            for (int n = part.From + 1; n < part.To; n++)
            {
                OsuPoint way = line[n] - a;
                double off = way.To(along * Math.Clamp((way.X * along.X + way.Y * along.Y) / whole, 0, 1));
                if (off > far)
                    (far, at) = (off, n);
            }

            if (far <= most)
                continue;
            keep[at] = true;
            left.Push((part.From, at));
            left.Push((at, part.To));
        }

        return [.. line.Where((_, n) => keep[n])];
    }

    /// <summary>The circle's arc from <paramref name="a"/> through <paramref name="b"/> to <paramref name="c"/>; null when they are in a line.</summary>
    private static List<OsuPoint>? Arc(OsuPoint a, OsuPoint b, OsuPoint c)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (Math.Abs(d) < 1e-3)
            return null;
        double sa = a.X * a.X + a.Y * a.Y, sb = b.X * b.X + b.Y * b.Y, sc = c.X * c.X + c.Y * c.Y;
        var middle = new OsuPoint((sa * (b.Y - c.Y) + sb * (c.Y - a.Y) + sc * (a.Y - b.Y)) / d, (sa * (c.X - b.X) + sb * (a.X - c.X) + sc * (b.X - a.X)) / d);
        double start = Turn(a), sweep = Round(Turn(c) - start);
        if (Round(Turn(b) - start) > sweep)
            sweep -= 2 * Math.PI;
        double r = a.To(middle);
        return [.. Enumerable.Range(0, ArcSteps + 1).Select(n => start + sweep * n / ArcSteps).Select(turn => middle + new OsuPoint(Math.Cos(turn), Math.Sin(turn)) * r)];

        double Turn(OsuPoint p) => Math.Atan2(p.Y - middle.Y, p.X - middle.X);
        static double Round(double turn) => turn - Math.Floor(turn / (2 * Math.PI)) * 2 * Math.PI;
    }

    /// <summary>Beziers, a new one at every doubled point; or straight lines from point to point.</summary>
    private static List<OsuPoint> Beziers(IReadOnlyList<OsuPoint> points, bool straight)
    {
        List<OsuPoint> line = [points[0]], part = [];
        for (int i = 0; i < points.Count; i++)
        {
            part.Add(points[i]);
            if (i < points.Count - 1 && points[i] != points[i + 1] && !(straight && part.Count == 2))
                continue;
            if (part.Count > 1)
                Bezier(part, line);
            part = straight ? [points[i]] : [];
        }

        return line;
    }

    private static void Bezier(List<OsuPoint> points, List<OsuPoint> into)
    {
        int steps = points.Count == 2 ? 1 : BezierSteps;
        var q = new OsuPoint[points.Count];
        for (int n = 0; n <= steps; n++)
        {
            points.CopyTo(q);
            for (int left = q.Length - 1; left > 0; left--)
                for (int k = 0; k < left; k++)
                    q[k] += (q[k + 1] - q[k]) * ((double)n / steps);
            into.Add(q[0]);
        }
    }

    private static List<OsuPoint> Catmull(IReadOnlyList<OsuPoint> points)
    {
        List<OsuPoint> line = [points[0]];
        for (int i = 0; i + 1 < points.Count; i++)
        {
            OsuPoint a = points[Math.Max(i - 1, 0)], b = points[i], c = points[i + 1], d = points[Math.Min(i + 2, points.Count - 1)];
            for (int n = 0; n <= CatmullSteps; n++)
            {
                double t = (double)n / CatmullSteps;
                line.Add((b * 2 + (c - a) * t + (a * 2 - b * 5 + c * 4 - d) * (t * t) + (b * 3 - a - c * 3 + d) * (t * t * t)) * 0.5);
            }
        }

        return line;
    }

    private static List<OsuPoint> Cut(List<OsuPoint> line, double length)
    {
        List<OsuPoint> made = [line[0]];
        double walked = 0;
        foreach (OsuPoint p in line)
        {
            double step = p.To(made[^1]);
            if (step < 1e-9)
                continue;
            if (walked + step >= length)
            {
                made.Add(made[^1] + (p - made[^1]) * ((length - walked) / step));
                return made;
            }

            walked += step;
            made.Add(p);
        }

        if (made.Count > 1)
            made[^1] = made[^2] + (made[^1] - made[^2]) * (1 + (length - walked) / made[^2].To(made[^1]));
        return made;
    }
}
