using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// Intra-frame transient image aliasing for a lowered <see cref="GraphPlan"/>: frame-lifetime item images with
/// strictly disjoint live intervals and identical format/size share one pooled GPU texture instead of allocating one
/// per declaration.
/// </summary>
public sealed class ImageAliasing(int[] aliasOf, int[] firstUse, bool[] clearOnFirstUse, int saved)
{
    public static readonly ImageAliasing Empty = new([], [], [], 0);

    /// <summary>Physical texture slot for each declared image (<c>AliasOf[k] == k</c> allocates its own texture).</summary>
    public int[] AliasOf { get; } = aliasOf;

    /// <summary>First node index in <see cref="GraphPlan.Nodes"/> that touches image <c>k</c>, or -1 if unused.</summary>
    public int[] FirstUse { get; } = firstUse;

    /// <summary>True when aliased image <c>k</c> must be cleared right before <see cref="FirstUse"/>[k].</summary>
    public bool[] ClearOnFirstUse { get; } = clearOnFirstUse;

    /// <summary>Number of frame-lifetime textures eliminated by aliasing.</summary>
    public int Saved { get; } = saved;

    public static ImageAliasing Compute(CompiledBuild build, IReadOnlyList<GraphNode> nodes)
    {
        IReadOnlyList<BuildImage> images = build.Shape.Images;
        int count = images.Count;
        if (count == 0)
            return Empty;

        int[] first = new int[count];
        int[] last = new int[count];
        bool[] picked = new bool[count];
        bool[] writeOnlyPixelsFirst = new bool[count];
        Array.Fill(first, -1);
        Array.Fill(last, -1);

        void Touch(int img, int n, bool isPicked, bool isWriteOnlyPixels)
        {
            if (img < 0 || img >= count)
                return;
            if (isPicked)
                picked[img] = true;
            if (first[img] < 0)
            {
                first[img] = n;
                writeOnlyPixelsFirst[img] = isWriteOnlyPixels;
            }
            else if (first[img] == n)
                writeOnlyPixelsFirst[img] &= isWriteOnlyPixels;
            if (n > last[img])
                last[img] = n;
        }

        for (int n = 0; n < nodes.Count; n++)
        {
            GraphNode node = nodes[n];
            if (node.IsItemMesh)
                continue;
            CompiledPass pass = build.Passes[node.Call.Pass];
            bool isPicked = node.Call.Picked;
            bool isPixels = node.Kind == NodeKind.Pixels && !isPicked;

            if (isPicked)
            {
                for (int p = 0; p < node.Call.PickedCount; p++)
                {
                    CompiledPass other = build.Passes[node.Call.PickedPass(p)];
                    foreach (int img in other.Images.Concat(other.Sampled))
                        Touch(img, n, isPicked: true, isWriteOnlyPixels: false);
                    if (other.OverImage >= 0)
                        Touch(other.OverImage, n, isPicked: true, isWriteOnlyPixels: false);
                    if (other.Drawn is { } d)
                        foreach (int img in d.Reads.Concat(d.Sampled))
                            Touch(img, n, isPicked: true, isWriteOnlyPixels: false);
                }
            }
            else
            {
                for (int i = 0; i < pass.Images.Length; i++)
                {
                    int img = pass.Images[i];
                    bool writeOnly = isPixels && i < pass.ImageAccess.Length && pass.ImageAccess[i] == GraphAccess.Write;
                    Touch(img, n, isPicked: false, writeOnly);
                }
                foreach (int img in pass.Sampled)
                    Touch(img, n, isPicked: false, isWriteOnlyPixels: false);
                if (pass.OverImage >= 0)
                    Touch(pass.OverImage, n, isPicked: false, isWriteOnlyPixels: isPixels && Array.IndexOf(pass.Images, pass.OverImage) is var idx && idx >= 0 && idx < pass.ImageAccess.Length && pass.ImageAccess[idx] == GraphAccess.Write);
                if (pass.Drawn is { } drawn)
                    foreach (int img in drawn.Reads.Concat(drawn.Sampled))
                        Touch(img, n, isPicked: false, isWriteOnlyPixels: false);
            }

            if (node.Kind == NodeKind.Draw && !node.Call.OntoFrame)
            {
                for (int t = 0; t < DrawOutput.Most && node.Call.Target(t) != StackBuild.Run.None; t++)
                    Touch((int)node.Call.Target(t), n, isPicked, isWriteOnlyPixels: false);
                if (node.Call.DepthTarget != StackBuild.Run.None)
                    Touch((int)node.Call.DepthTarget, n, isPicked, isWriteOnlyPixels: false);
            }
        }

        int[] aliasOf = new int[count];
        bool[] clearOnFirst = new bool[count];
        for (int k = 0; k < count; k++)
            aliasOf[k] = k;

        var buckets = new Dictionary<(string, ImageKind, ImageSize, int, int, bool), List<(int Slot, int Last)>>();
        int saved = 0;
        int[] order = [.. Enumerable.Range(0, count).OrderBy(k => first[k] < 0 ? int.MaxValue : first[k]).ThenBy(k => k)];
        foreach (int k in order)
        {
            BuildImage img = images[k];
            if (img.Life != ImageLife.Frame || img.Shared || img.View || build.MaterialImages[k] || first[k] < 0 || picked[k])
                continue;
            var key = (img.Format, img.Kind, img.Size, img.DepthOrLayers, img.Mips, img.Stencil);
            if (!buckets.TryGetValue(key, out List<(int Slot, int Last)>? list))
                buckets[key] = list = [];

            int reuse = -1;
            for (int b = 0; b < list.Count; b++)
                if (list[b].Last < first[k])
                {
                    reuse = b;
                    break;
                }

            if (reuse >= 0)
            {
                aliasOf[k] = list[reuse].Slot;
                list[reuse] = (list[reuse].Slot, last[k]);
                clearOnFirst[k] = !writeOnlyPixelsFirst[k] || img.Clear != 0f;
                saved++;
            }
            else
                list.Add((k, last[k]));
        }

        return new ImageAliasing(aliasOf, first, clearOnFirst, saved);
    }
}
