using Xanadu.Core.Items;
using Xanadu.Model.Ecs.Components;

namespace Xanadu.Model.Playfields;

/// <summary>A spike's shape: a triangle filling its cell, point up, and whether it touches the body.</summary>
public static class Spikes
{
    /// <summary>The shader that draws a spike's look.</summary>
    public const string Shader = "Assets/Shaders/Game/spike";

    /// <summary>How much of the triangle kills, round its middle: a little forgiving at the edges, as in Geometry Dash.</summary>
    private const float HitShare = 0.8f;

    /// <summary>What every spike looks like, drawn by <see cref="Shader"/>; its size is set before each draw.</summary>
    public static Xif Look => _look ??= ItemLooks.Quad("spike", Shader, Blocks.LookCell * 0.9f, new()
    {
        ["spike_half"] = [Blocks.LookCell / 2f, Blocks.LookCell / 2f],
        ["spike_hue"] = [PlayfieldColors.SawColor.R, PlayfieldColors.SawColor.G, PlayfieldColors.SawColor.B, 1f],
    });

    private static Xif? _look;

    /// <summary>The triangle's corners, playfield units: bottom left, the point, bottom right.</summary>
    public static (Vector2 Left, Vector2 Top, Vector2 Right) Corners(in Spike spike) => (
        spike.Position + new Vector2(0f, spike.Size.Y),
        spike.Position + new Vector2(spike.Size.X / 2f, 0f),
        spike.Position + spike.Size);

    /// <summary>Whether the spike's killing triangle (<see cref="HitShare"/> of it, round its middle) overlaps the body's box centred at <paramref name="body"/>.</summary>
    public static bool Cuts(in Spike spike, Vector2 body)
    {
        var (left, top, right) = Corners(spike);
        Vector2 middle = (left + top + right) / 3f;
        Span<Vector2> tri = [middle + (left - middle) * HitShare, middle + (top - middle) * HitShare, middle + (right - middle) * HitShare];
        Vector2 half = PlayRules.BodySize / 2f;
        Span<Vector2> box = [body - half, new(body.X + half.X, body.Y - half.Y), body + half, new(body.X - half.X, body.Y + half.Y)];

        // Separating axes: the box's two and the triangle's three edge normals.
        Span<Vector2> axes = [new(1f, 0f), new(0f, 1f), Normal(tri[0], tri[1]), Normal(tri[1], tri[2]), Normal(tri[2], tri[0])];
        foreach (Vector2 axis in axes)
        {
            (float aMin, float aMax) = Project(tri, axis);
            (float bMin, float bMax) = Project(box, axis);
            if (aMax < bMin || bMax < aMin)
                return false;
        }

        return true;
    }

    private static Vector2 Normal(Vector2 a, Vector2 b) => new(a.Y - b.Y, b.X - a.X);

    private static (float, float) Project(ReadOnlySpan<Vector2> points, Vector2 axis)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (Vector2 p in points)
        {
            float d = Vector2.Dot(p, axis);
            min = MathF.Min(min, d);
            max = MathF.Max(max, d);
        }

        return (min, max);
    }
}
