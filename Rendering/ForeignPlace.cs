using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// A foreign slot of a resident tree (one the canvas stack can't draw: a material, mounts, particles) placed on the
/// CPU, from its ancestors' nodes, as the GPU's <c>resolve</c> places the plain ones.
/// </summary>
internal static class ForeignPlace
{
    /// <summary>An item the GPU records can't draw: the CPU places it, its children and mounts as before.</summary>
    public static bool Is(CanvasItem item) =>
        item.Material is not null || item.Runs.Count > 0 || item.Children.Count > 0 || item.Mounts is { Count: > 0 } ||
        item.Particles is not null || item.ParticleMesh || item.Copies is { Count: > 0 };

    /// <summary>A foreign row's place, fade and cut in the mount's space, worked out on the CPU from its ancestors' rows; false when nothing of it shows.</summary>
    public static bool Resolve(HostResidentTree tree, int slot, out Transform2D world, out float alpha, out Rect2? clip)
    {
        ResidentRows rows = tree.Rows;
        world = rows.Places[slot].Transform;
        alpha = rows.Fades[slot];
        clip = null;
        Span<int> chain = stackalloc int[64];
        int depth = 0;
        for (uint p = rows.Parents[slot]; p != ResidentRows.NoParent && depth < chain.Length; p = rows.Parents[(int)p])
            chain[depth++] = (int)p;

        Transform2D above = Transform2D.Identity;
        float fade = 1f;
        for (int k = depth - 1; k >= 0; k--)
        {
            int row = chain[k];
            above *= rows.Places[row].Transform;
            fade *= rows.Fades[row];
            if ((rows.Tags[row] & ResidentRows.Clips) == 0)
                continue;

            Vector4 c = rows.Cuts[row];
            Rect2 own = above * new Rect2(c.X, c.Y, c.Z - c.X, c.W - c.Y);
            clip = clip is { } outer ? outer.Intersection(own) : own;
        }

        world = above * world;
        alpha *= fade;
        return alpha > 0f;
    }
}
