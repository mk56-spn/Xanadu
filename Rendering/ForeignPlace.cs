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

    /// <summary>A foreign slot's place, fade and cut in the mount's space, worked out on the CPU from its ancestors' nodes; false when nothing of it shows.</summary>
    public static bool Resolve(HostResidentTree tree, int slot, out Transform2D world, out float alpha, out Rect2? clip)
    {
        world = tree.NodeAt(slot).Local;
        alpha = tree.NodeAt(slot).Opacity;
        clip = null;
        Span<int> chain = stackalloc int[64];
        int depth = 0;
        for (int p = tree.NodeAt(slot).Parent; p >= 0 && depth < chain.Length; p = tree.NodeAt(p).Parent)
            chain[depth++] = p;

        Transform2D above = Transform2D.Identity;
        float fade = 1f;
        for (int k = depth - 1; k >= 0; k--)
        {
            ResidentNode node = tree.NodeAt(chain[k]);
            above *= node.Local;
            fade *= node.Opacity;
            if (!node.Clips)
                continue;

            Rect2 own = above * node.Clip;
            clip = clip is { } outer ? outer.Intersection(own) : own;
        }

        world = above * world;
        alpha *= fade;
        return alpha > 0f;
    }
}
