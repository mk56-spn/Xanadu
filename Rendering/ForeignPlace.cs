using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// A foreign slot of a resident tree (one the canvas stack can't draw: a material, mounts, particles) placed on the
/// CPU from its ancestors' mirrored columns and their boxes and places as the GPU's layout last read back
/// (<see cref="ResidentLaid"/>), as the GPU's <c>place</c> system places the plain ones
/// (Assets/Shaders/Engine/canvas/place.slang): the two must compose alike. Until its layout comes back, it shows nothing.
/// </summary>
internal static class ForeignPlace
{
    /// <summary>An item the GPU records can't draw: the CPU places it, its children and mounts as before.</summary>
    public static bool Is(CanvasItem item) => item.Material is not null || Other(item);

    /// <summary>Foreign only for its material: a row the Spine draws with its material's look when it has one.</summary>
    public static bool OnlyMaterial(CanvasItem item) => item.Material is not null && !Other(item);

    private static bool Other(CanvasItem item) =>
        item.Runs.Count > 0 || item.Children.Count > 0 || item.Mounts is { Count: > 0 } ||
        item.Particles is not null || item.ParticleMesh || item.Copies is { Count: > 0 };

    /// <summary>A foreign row's place, fade and cut in the mount's space, worked out on the CPU from its ancestors' rows; false when nothing of it shows.</summary>
    public static bool Resolve(HostResidentTree tree, int slot, out Transform2D world, out float alpha, out Rect2? clip)
    {
        ResidentRows rows = tree.Rows;
        clip = null;
        Span<int> chain = stackalloc int[64];
        int depth = 0;
        for (uint p = rows.Parents[slot]; p != ResidentRows.NoParent && depth < chain.Length; p = rows.Parents[(int)p])
            chain[depth++] = (int)p;

        Transform2D above = Transform2D.Identity;
        float fade = 1f;
        world = Transform2D.Identity;
        alpha = 0f;
        for (int k = depth - 1; k >= 0; k--)
        {
            int row = chain[k];
            if (!tree.TryLaid(row, out Vector4 c, out Vector2 at))
                return false;
            above *= Local(rows, row, c, at, out float own);
            fade *= own;
            if (rows.Get(ResidentColumns.Clips, row, 0u) == 0)
                continue;

            Rect2 cut = above * new Rect2(c.X, c.Y, c.Z - c.X, c.W - c.Y);
            clip = clip is { } outer ? outer.Intersection(cut) : cut;
        }

        if (!tree.TryLaid(slot, out Vector4 box, out Vector2 position))
            return false;
        world = above * Local(rows, slot, box, position, out float self);
        alpha = fade * self;
        return alpha > 0f;
    }

    /// <summary>A row in its parent's space, from its laid box and place and its components: slid, posed as its group, turned, then its tweens about its box's centre.</summary>
    private static Transform2D Local(ResidentRows rows, int row, Vector4 box, Vector2 position, out float fade)
    {
        Transform2D group = rows.Get(ResidentColumns.GroupPoses, row, ResidentPlace.Identity).Transform;
        float turn = rows.Get(ResidentColumns.Turns, row, 0f);
        ResidentTween tween = rows.Get(ResidentColumns.TweenPoses, row, ResidentTween.Identity);

        var pose = new Core.Tweens.TweenPose(
            new Vector2(tween.OffsetScale.X, tween.OffsetScale.Y), tween.TurnFade.X, new Vector2(tween.OffsetScale.Z, tween.OffsetScale.W));
        Vector2 pivot = new Vector2(box.X + box.Z, box.Y + box.W) / 2;
        fade = rows.Get(ResidentColumns.Opacities, row, 1f) * tween.TurnFade.Y;
        return new Transform2D(0, position) * group * new Transform2D(turn, Vector2.Zero) * pose.Around(pivot);
    }
}
