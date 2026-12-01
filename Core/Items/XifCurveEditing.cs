using System.Collections.Generic;

namespace Xanadu.Core.Items;

/// <summary>1-click GPU quadratic Bézier primitives (Docs/animator-for-dummies.md C3).</summary>
public enum XifCurvePreset
{
    /// <summary>Rounded rectangle / pill — great for torsos, heads, and limbs.</summary>
    Pill,

    /// <summary>Tapered capsule — instant forearm, shin, or sword blade.</summary>
    Capsule,

    /// <summary>Teardrop / tapered swoosh — instant hair tufts, flames, capes, eyes.</summary>
    Teardrop,

    /// <summary>Crescent / arc — instant visors, slashes, and smears.</summary>
    Crescent,
}

/// <summary>
/// Curve-specific authoring helpers for <see cref="XifShapeKind.Curve"/> polygons:
/// quick GPU-curved primitives, per-segment straight/curved toggling (collinear control
/// points render as exact straight edges in <c>ArtMesh</c>), and smooth corner tangent alignment.
/// </summary>
public static class XifCurveEditing
{
    private const float CollinearTolerance = 0.25f;

    /// <summary>Adds a <see cref="XifShapeKind.Curve"/> preset to <paramref name="item"/>; returns its polygon index.</summary>
    public static int AddPreset(Xif item, XifCurvePreset preset)
    {
        List<Vector2> points = preset switch
        {
            XifCurvePreset.Pill => PillPoints(),
            XifCurvePreset.Capsule => CapsulePoints(),
            XifCurvePreset.Teardrop => TeardropPoints(),
            XifCurvePreset.Crescent => CrescentPoints(),
            _ => PillPoints(),
        };
        List<XifPolygon> polygons = item.Need<XifGeometry>().Polygons;
        polygons.Add(new XifPolygon { Kind = XifShapeKind.Curve, Points = points });
        return polygons.Count - 1;
    }

    /// <summary>Whether the curve segment holding <paramref name="pointIndex"/> is straight (control on chord).</summary>
    public static bool IsSegmentStraight(XifPolygon polygon, int pointIndex)
    {
        if (!ValidCurve(polygon))
            return false;
        (int from, int ctrl, int to) = SegmentIndices(polygon.Points.Count, pointIndex);
        Vector2 a = polygon.Points[from], c = polygon.Points[ctrl], b = polygon.Points[to];
        float chord = (b - a).Length();
        if (chord < 1e-4f)
            return true;
        float dist = MathF.Abs(Cross(b - a, c - a)) / chord;
        return dist <= CollinearTolerance;
    }

    /// <summary>
    /// Toggles the curve segment holding <paramref name="pointIndex"/> between straight
    /// (control snapped to chord midpoint) and curved (control bowed outward by 25% of chord length).
    /// Returns true if the segment is now curved, false if now straight, or null if not a curve.
    /// </summary>
    public static bool? ToggleSegmentStraight(XifPolygon polygon, int pointIndex)
    {
        if (!ValidCurve(polygon))
            return null;
        List<Vector2> pts = polygon.Points;
        (int from, int ctrl, int to) = SegmentIndices(pts.Count, pointIndex);
        Vector2 a = pts[from], b = pts[to];
        Vector2 mid = (a + b) * 0.5f;

        if (!IsSegmentStraight(polygon, pointIndex))
        {
            pts[ctrl] = mid;
            return false;
        }

        Vector2 chord = b - a;
        float len = chord.Length();
        if (len < 1e-4f)
            return false;

        // Outward normal follows the on-curve winding sign.
        float area = SignedArea(pts);
        Vector2 normal = new Vector2(-chord.Y, chord.X) / len;
        if (area >= 0f)
            normal = -normal;
        pts[ctrl] = mid + normal * (len * 0.25f);
        return true;
    }

    /// <summary>
    /// Aligns the incoming and outgoing control handles around the on-curve vertex at
    /// (or before) <paramref name="pointIndex"/> so they are collinear across the vertex,
    /// preserving each handle's distance from the vertex.
    /// </summary>
    public static bool SmoothCorner(XifPolygon polygon, int pointIndex)
    {
        if (!ValidCurve(polygon))
            return false;
        List<Vector2> pts = polygon.Points;
        int count = pts.Count;
        int on = Math.Clamp(pointIndex, 0, count - 1) & ~1;
        int prevCtrl = (on - 1 + count) % count;
        int nextCtrl = (on + 1) % count;

        Vector2 vertex = pts[on];
        Vector2 inVec = pts[prevCtrl] - vertex;
        Vector2 outVec = pts[nextCtrl] - vertex;
        float inLen = inVec.Length();
        float outLen = outVec.Length();

        Vector2 tangent = pts[nextCtrl] - pts[prevCtrl];
        if (tangent.LengthSquared() < 1e-6f)
        {
            int prevOn = (on - 2 + count) % count;
            int nextOn = (on + 2) % count;
            tangent = pts[nextOn] - pts[prevOn];
        }
        if (tangent.LengthSquared() < 1e-6f)
            return false;

        Vector2 dir = tangent.Normalized();
        Vector2 newPrev = vertex - dir * MathF.Max(inLen, 4f);
        Vector2 newNext = vertex + dir * MathF.Max(outLen, 4f);
        if (pts[prevCtrl] == newPrev && pts[nextCtrl] == newNext)
            return false;

        pts[prevCtrl] = newPrev;
        pts[nextCtrl] = newNext;
        return true;
    }

    private static bool ValidCurve(XifPolygon polygon) =>
        polygon.Kind == XifShapeKind.Curve && polygon.Points.Count >= XifEditing.MinCurvePoints && polygon.Points.Count % 2 == 0;

    private static (int From, int Ctrl, int To) SegmentIndices(int count, int pointIndex)
    {
        int from = Math.Clamp(pointIndex, 0, count - 1) & ~1;
        return (from, from + 1, (from + 2) % count);
    }

    private static float SignedArea(List<Vector2> cage)
    {
        float area = 0f;
        for (int i = 0; i < cage.Count; i += 2)
            area += Cross(cage[i], cage[(i + 2) % cage.Count]);
        return area;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // --- Preset outlines (alternating on-curve, control; clockwise in Y-down screen space) ---

    private static List<Vector2> PillPoints() =>
    [
        // Top straight edge -> top-right corner -> right straight edge -> bottom-right corner ->
        // bottom straight edge -> bottom-left corner -> left straight edge -> top-left corner
        new(-10, -24), new(0, -24),
        new(10, -24),  new(18, -24),
        new(18, -16),  new(18, 0),
        new(18, 16),   new(18, 24),
        new(10, 24),   new(0, 24),
        new(-10, 24),  new(-18, 24),
        new(-18, 16),  new(-18, 0),
        new(-18, -16), new(-18, -24),
    ];

    private static List<Vector2> CapsulePoints() =>
    [
        // Wider top cap tapering smoothly to a narrower bottom cap
        new(0, -28),   new(16, -28),
        new(16, -14),  new(13, 4),
        new(9, 20),    new(9, 28),
        new(0, 28),    new(-9, 28),
        new(-9, 20),   new(-13, 4),
        new(-16, -14), new(-16, -28),
    ];

    private static List<Vector2> TeardropPoints() =>
    [
        // Sharp top tip sweeping into a full rounded bottom
        new(0, -28),   new(16, -6),
        new(16, 12),   new(16, 26),
        new(0, 26),    new(-16, 26),
        new(-16, 12),  new(-16, -6),
    ];

    private static List<Vector2> CrescentPoints() =>
    [
        // Outer convex arc from top tip to bottom tip, returning via inner concave arc
        new(-6, -26),  new(24, -18),
        new(20, 0),    new(24, 18),
        new(-6, 26),   new(8, 12),
        new(4, 0),     new(8, -12),
    ];
}
