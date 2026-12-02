using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>Small part factories the starter character's art shares: cel shade, trims and views.</summary>
internal static class StarterKit
{
    private const float Far = 150f;

    /// <summary>
    /// A cel shadow clipped to the part above: everything right of
    /// <paramref name="cut"/>, its edge bowed by <paramref name="bow"/> (positive
    /// bulges into the lit side), so the shade reads as a turning form.
    /// </summary>
    public static StarterTurnPart Shade(string id, float cut, Color colour, float bow = 0f, float top = -Far, float bottom = Far) =>
        new(id)
        {
            Masked = true,
            Ink = 0f,
            Art =
            [
                StarterPath.At(cut, top).To(Far, top).To(Far, bottom).To(cut, bottom)
                    .Shape(cut - bow * 2f, (top + bottom) * 0.5f, colour),
            ],
        };

    /// <summary>A band clipped to the part above, between two heights: a cuff, a hem, a trim.</summary>
    public static StarterTurnPart Band(string id, float y0, float y1, Color colour, float sag = 0f) =>
        new(id)
        {
            Masked = true,
            Ink = 0f,
            Art =
            [
                StarterPath.At(-Far, y0).Bend(0f, y0 + sag * 2f, Far, y0).To(Far, y1).Bend(0f, y1 + sag * 2f, -Far, y1).Shape(colour),
            ],
        };

    /// <summary>A thin line of ink along points, <paramref name="width"/> thick, tapering at both ends.</summary>
    public static XifPolygon Stroke(Color colour, float width, params Vector2[] points)
    {
        var left = new List<Vector2>();
        var right = new List<Vector2>();
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 dir = points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(i - 1, 0)];
            dir /= MathF.Max(dir.Length(), 1e-4f);
            var side = new Vector2(-dir.Y, dir.X);
            float taper = i == 0 || i == points.Length - 1 ? 0.15f : 1f;
            left.Add(points[i] + side * (width * 0.5f * taper));
            right.Add(points[i] - side * (width * 0.5f * taper));
        }
        right.Reverse();
        left.AddRange(right);
        var cage = new List<Vector2>(left.Count * 2);
        for (int i = 0; i < left.Count; i++)
        {
            cage.Add(left[i]);
            cage.Add((left[i] + left[(i + 1) % left.Count]) * 0.5f);
        }
        return new XifPolygon { Points = cage, Kind = XifShapeKind.Curve, Fill = colour };
    }

    /// <summary>
    /// Picks a turning part's view by how far it faces away from the viewer:
    /// its own art within <paramref name="front"/> radians, then three-quarter,
    /// then profile, then the back past <paramref name="back"/> (hidden when
    /// <paramref name="hideBack"/>). Turned to the left it takes the mirrored
    /// copies <see cref="TurnViews"/> lays out, so nothing under it is flipped.
    /// </summary>
    public static Func<float, TurnView> Views(float phi, float front, float side, float back, bool hideBack = false) =>
        theta =>
        {
            float a = StarterTurnPart.Wrap(phi + theta);
            float turn = MathF.Abs(a);
            int left = a < 0f ? 3 : 0;
            if (turn < front)
                return new TurnView(0, false);
            if (turn < side)
                return new TurnView(1 + left, false);
            if (turn < back)
                return new TurnView(2 + left, false);
            return new TurnView(3, false, !hideBack);
        };

    /// <summary>
    /// The views <see cref="Views"/> picks from, drawn facing screen right:
    /// three-quarter, profile and back, then the first two mirrored.
    /// </summary>
    public static List<List<XifPolygon>> TurnViews(List<XifPolygon> threeQuarter, List<XifPolygon> profile, List<XifPolygon> back) =>
        [threeQuarter, profile, back, threeQuarter.ConvertAll(StarterPath.Mirror), profile.ConvertAll(StarterPath.Mirror)];

    /// <summary>A copy of every shape with its colour swapped by <paramref name="swap"/>.</summary>
    public static List<XifPolygon> Recolour(IEnumerable<XifPolygon> shapes, Func<Color, Color> swap)
    {
        var copies = new List<XifPolygon>();
        foreach (XifPolygon shape in shapes)
        {
            XifPolygon copy = shape.Copy();
            copy.Fill = swap(shape.Fill);
            copies.Add(copy);
        }
        return copies;
    }
}
