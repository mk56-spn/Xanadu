using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// A closed outline drawn pen-style for the starter character's art: straight
/// runs and quadratic bends, built into one curve shape (<see cref="XifShapeKind.Curve"/>),
/// whose straight runs keep their control on the chord.
/// </summary>
internal sealed class StarterPath
{
    private readonly List<Vector2> _cage = [];

    private StarterPath(Vector2 start) => _cage.Add(start);

    public static StarterPath At(float x, float y) => new(new Vector2(x, y));

    /// <summary>A straight run to the point.</summary>
    public StarterPath To(float x, float y)
    {
        Vector2 from = _cage[^1];
        var to = new Vector2(x, y);
        _cage.Add((from + to) * 0.5f);
        _cage.Add(to);
        return this;
    }

    /// <summary>A bend to the point, pulled towards the control.</summary>
    public StarterPath Bend(float cx, float cy, float x, float y)
    {
        _cage.Add(new Vector2(cx, cy));
        _cage.Add(new Vector2(x, y));
        return this;
    }

    /// <summary>Closes the outline back to its start with a straight run.</summary>
    public XifPolygon Shape(Color fill) => Close(null, fill);

    /// <summary>Closes the outline back to its start with a bend pulled towards the control.</summary>
    public XifPolygon Shape(float cx, float cy, Color fill) => Close(new Vector2(cx, cy), fill);

    private XifPolygon Close(Vector2? control, Color fill)
    {
        var points = new List<Vector2>(_cage);
        // A path that ends back on its start closes with its last run: drop the
        // repeated point so that run's control becomes the closing one.
        if (points.Count > 3 && Vector2.DistanceSquared(points[^1], points[0]) < 1e-6f)
            points.RemoveAt(points.Count - 1);
        else
            points.Add(control ?? (points[^1] + points[0]) * 0.5f);
        return new XifPolygon { Points = points, Kind = XifShapeKind.Curve, Fill = fill };
    }

    /// <summary>An ellipse as eight bends.</summary>
    public static XifPolygon Ellipse(float cx, float cy, float rx, float ry, Color fill)
    {
        const int segments = 8;
        float reach = 1f / MathF.Cos(MathF.PI / segments);
        var points = new List<Vector2>(segments * 2);
        for (int i = 0; i < segments; i++)
        {
            float on = i * MathF.Tau / segments;
            float mid = on + MathF.PI / segments;
            points.Add(new Vector2(cx + rx * MathF.Cos(on), cy + ry * MathF.Sin(on)));
            points.Add(new Vector2(cx + rx * reach * MathF.Cos(mid), cy + ry * reach * MathF.Sin(mid)));
        }
        return new XifPolygon { Points = points, Kind = XifShapeKind.Curve, Fill = fill };
    }

    /// <summary>
    /// A pointed lock of hair or cloth: a base of <paramref name="width"/> at
    /// <paramref name="root"/>, running to <paramref name="tip"/> with both sides
    /// bowed by <paramref name="curl"/> (a share of the length, positive to the
    /// lock's right).
    /// </summary>
    public static XifPolygon Spike(Vector2 root, Vector2 tip, float width, float curl, Color fill)
    {
        Vector2 along = tip - root;
        float length = along.Length();
        Vector2 dir = along / MathF.Max(length, 1e-4f);
        var side = new Vector2(-dir.Y, dir.X);
        Vector2 a = root + side * (width * 0.5f);
        Vector2 b = root - side * (width * 0.5f);
        Vector2 bow = side * (curl * length);
        Vector2 midA = root + along * 0.5f + side * (width * 0.32f) + bow;
        Vector2 midB = root + along * 0.5f - side * (width * 0.32f) + bow;
        Vector2 back = root - dir * (width * 0.35f);
        return At(a.X, a.Y)
            .Bend(midA.X, midA.Y, tip.X, tip.Y)
            .Bend(midB.X, midB.Y, b.X, b.Y)
            .Shape(back.X, back.Y, fill);
    }

    /// <summary>The same shape mirrored across x = 0, wound the same way round.</summary>
    public static XifPolygon Mirror(XifPolygon shape)
    {
        var points = new List<Vector2>(shape.Points.Count);
        foreach (Vector2 p in shape.Points)
            points.Add(new Vector2(-p.X, p.Y));
        return new XifPolygon { Points = points, Kind = shape.Kind, Fill = shape.Fill };
    }

    /// <summary>The same shape moved by <paramref name="by"/>.</summary>
    public static XifPolygon Moved(XifPolygon shape, Vector2 by)
    {
        var points = new List<Vector2>(shape.Points.Count);
        foreach (Vector2 p in shape.Points)
            points.Add(p + by);
        return new XifPolygon { Points = points, Kind = shape.Kind, Fill = shape.Fill };
    }

    /// <summary>
    /// The outline grown by <paramref name="width"/> all round, in <paramref name="ink"/>:
    /// the line art drawn under a shape. Each cage point moves out along its
    /// corner's bisector, mitred up to a limit so points stay sharp but bounded.
    /// </summary>
    public static XifPolygon Ink(XifPolygon shape, float width, Color ink)
    {
        List<Vector2> cage = shape.Points;
        int n = cage.Count;
        float area = 0f;
        for (int i = 0; i < n; i++)
            area += Cross(cage[i], cage[(i + 1) % n]);
        float outward = area > 0f ? 1f : -1f;

        var grown = new List<Vector2>(n);
        for (int i = 0; i < n; i++)
        {
            Vector2 prev = cage[(i - 1 + n) % n], here = cage[i], next = cage[(i + 1) % n];
            Vector2 inDir = Normal(here - prev), outDir = Normal(next - here);
            Vector2 nIn = new Vector2(inDir.Y, -inDir.X) * outward;
            Vector2 nOut = new Vector2(outDir.Y, -outDir.X) * outward;
            Vector2 bisector = nIn + nOut;
            float len = bisector.Length();
            if (len < 1e-4f)
            {
                grown.Add(here + nIn * width);
                continue;
            }
            bisector /= len;
            float cos = MathF.Max(Vector2.Dot(bisector, nIn), 0.45f);
            grown.Add(here + bisector * (width / cos));
        }
        return new XifPolygon { Points = grown, Kind = shape.Kind, Fill = ink };
    }

    private static Vector2 Normal(Vector2 v)
    {
        float len = v.Length();
        return len < 1e-5f ? Vector2.UnitX : v / len;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
