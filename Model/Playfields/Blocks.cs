using Xanadu.Core.Items;
using Xanadu.Model.Ecs.Components;

namespace Xanadu.Model.Playfields;

/// <summary>A block's shape: its cell, the body pushed out of it, and lines and rays through it.</summary>
public static class Blocks
{
    /// <summary>The shader that draws a block's look.</summary>
    public const string Shader = "Assets/Shaders/Game/block";

    /// <summary>The cell a look is made for, playfield units; a block's own size is set on it per draw.</summary>
    public const float LookCell = PlayfieldGrid.CellSize;

    /// <summary>What every block looks like, drawn by <see cref="Shader"/> on a quad with room for its glow; its size is set before each draw.</summary>
    public static Xif Look => _look ??= ItemLooks.Quad("block", Shader, LookCell * 0.9f, new()
    {
        ["block_half"] = [LookCell / 2f, LookCell / 2f],
        ["block_hue"] = [PlayfieldColors.BlockColor.R, PlayfieldColors.BlockColor.G, PlayfieldColors.BlockColor.B, 1f],
    });

    private static Xif? _look;

    /// <summary>The block's centre, playfield units.</summary>
    public static Vector2 Centre(in Block block) => block.Position + block.Size / 2f;

    /// <summary>
    /// Pushes the body's box, centred at <paramref name="body"/>, out of the block if it is in it: back out
    /// along the axis it came in on (the one it was clear on at <paramref name="before"/>), else the shallower.
    /// Returns the way it was pushed (zero when clear).
    /// </summary>
    public static Vector2 PushOut(in Block block, Vector2 body, Vector2 before)
    {
        Vector2 half = PlayRules.BodySize / 2f + block.Size / 2f;
        Vector2 gap = body - Centre(block);
        Vector2 over = half - new Vector2(MathF.Abs(gap.X), MathF.Abs(gap.Y));
        if (over.X <= 0f || over.Y <= 0f)
            return Vector2.Zero;

        Vector2 was = before - Centre(block);
        bool clearX = MathF.Abs(was.X) >= half.X, clearY = MathF.Abs(was.Y) >= half.Y;
        bool alongX = clearX != clearY ? clearX : over.X < over.Y;
        return alongX
            ? new Vector2((gap.X < 0f ? -1f : 1f) * over.X, 0f)
            : new Vector2(0f, (gap.Y < 0f ? -1f : 1f) * over.Y);
    }

    /// <summary>
    /// How far along a ray from <paramref name="from"/> going <paramref name="way"/> (unit length) it meets the
    /// block, or null if it never does within <paramref name="reach"/>; 0 when it starts inside.
    /// </summary>
    public static float? Along(in Block block, Vector2 from, Vector2 way, float reach)
    {
        Vector2 min = block.Position, max = block.Position + block.Size;
        float near = 0f, far = reach;
        for (int axis = 0; axis < 2; axis++)
        {
            float o = axis == 0 ? from.X : from.Y, d = axis == 0 ? way.X : way.Y;
            float lo = axis == 0 ? min.X : min.Y, hi = axis == 0 ? max.X : max.Y;
            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < lo || o > hi)
                    return null;
                continue;
            }

            float t1 = (lo - o) / d, t2 = (hi - o) / d;
            near = MathF.Max(near, MathF.Min(t1, t2));
            far = MathF.Min(far, MathF.Max(t1, t2));
            if (near > far)
                return null;
        }

        return near;
    }
}
