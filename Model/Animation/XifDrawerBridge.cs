using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Items;
using Xanadu.Core.Rendering;

namespace Xanadu.Model.Animation;

/// <summary>
/// Evaluates <see cref="RigBridge"/> meshes and <see cref="XifClipMask"/> silhouettes
/// during <see cref="XifDrawer.DrawRig"/> without bloating the core drawer.
/// </summary>
internal static class XifDrawerBridge
{
    private const float AcrossTop = 0.999f;

    /// <summary>
    /// A part others clip to, as it was drawn: its silhouette is worked out on the CPU only when a part drawn here
    /// clips to it (the rig stack clips on the GPU, from the part's own triangles); a part bridged on the GPU is then
    /// bridged here too, for its shape.
    /// </summary>
    public sealed class MaskShape(Func<(XifGeometry? Geometry, Transform2D ToScreen)> shape)
    {
        private List<Vector2>? _silhouette;

        public List<Vector2> Silhouette()
        {
            if (_silhouette is null)
            {
                _silhouette = [];
                if (shape() is ({ } geometry, var toScreen))
                    XifClipMasking.ExtractSilhouette(geometry, toScreen, _silhouette);
            }
            return _silhouette;
        }
    }

    /// <summary>Returns the attachment indices that at least one enabled <see cref="XifClipMask"/> references, or null if none.</summary>
    public static HashSet<int>? FindMaskTargets(RigPackage package)
    {
        HashSet<int>? targets = null;
        for (int i = 0; i < package.Attachments.Count; i++)
        {
            if (package.Attachments[i].Node.Get<XifClipMask>() is not { Enabled: true } mask)
                continue;
            int target = ResolveMaskTarget(package, i, mask);
            if (target < 0)
                continue;
            targets ??= [];
            targets.Add(target);
        }
        return targets;
    }

    /// <summary>Resolves which attachment index <paramref name="mask"/> clips against, or -1.</summary>
    public static int ResolveMaskTarget(RigPackage package, int index, XifClipMask mask)
    {
        if (mask.MaskAttachmentId.Length > 0)
        {
            for (int i = 0; i < package.Attachments.Count; i++)
            {
                if (package.Attachments[i].Id == mask.MaskAttachmentId)
                    return i;
            }
            return -1;
        }
        return index < package.AttachmentParents.Count ? package.AttachmentParents[index] : -1;
    }

    /// <summary>
    /// Evaluates a part's <see cref="RigBridge"/> if present, records its silhouette if
    /// another part clips to it, and returns the effective geometry, mesh, and screen transform.
    /// </summary>
    public static bool TryResolvePart(
        RigPackage package,
        int index,
        RigAttachment part,
        XifGeometry source,
        Transform2D[] bones,
        Transform2D attachmentWorld,
        Transform2D placement,
        Func<XifGeometry, ArtMesh> meshOf,
        HashSet<int>? maskTargets,
        Dictionary<int, MaskShape>? masks,
        out XifGeometry geometry,
        out ArtMesh mesh,
        out Transform2D toScreen)
    {
        if (TryEvaluateBridge(package, part, source, bones, attachmentWorld, out XifGeometry bridged, out ArtMesh bridgedMesh))
        {
            geometry = bridged;
            mesh = bridgedMesh;
            toScreen = placement;
        }
        else
        {
            geometry = source;
            mesh = meshOf(geometry);
            toScreen = placement * attachmentWorld;
            if (mesh.Triangles.Length == 0)
                return false;
        }

        if (maskTargets is not null && maskTargets.Contains(index) && masks is not null)
        {
            Transform2D placed = toScreen;
            XifGeometry shaped = geometry;
            masks[index] = new MaskShape(() => (shaped, placed));
        }
        return true;
    }

    /// <summary>If <paramref name="part"/> has an enabled clip mask with a recorded silhouette, pushes its clipped triangles and returns true.</summary>
    public static bool TryPushClipped(
        RigPackage package,
        int index,
        RigAttachment part,
        XifGeometry geometry,
        Rect2 uvBounds,
        Transform2D toScreen,
        XifTint tint,
        Dictionary<int, MaskShape>? masks,
        List<Vector2> points,
        List<Color> colors,
        List<Vector2> uvs,
        List<byte> tags)
    {
        if (masks is null || part.Node.Get<XifClipMask>() is not { Enabled: true } clipMask)
            return false;
        int maskIdx = ResolveMaskTarget(package, index, clipMask);
        if (maskIdx < 0 || !masks.TryGetValue(maskIdx, out MaskShape? shape))
            return false;
        List<Vector2> maskTris = shape.Silhouette();
        PushClipped(geometry, uvBounds, toScreen, tint, maskTris, points, colors, uvs, tags);
        return true;
    }

    /// <summary>
    /// Evaluates a part's <see cref="RigBridge"/> if present, returning its rig-space
    /// geometry and mesh so the drawer can submit it with <paramref name="placement"/>.
    /// </summary>
    public static bool TryEvaluateBridge(
        RigPackage package,
        RigAttachment part,
        XifGeometry source,
        Transform2D[] bones,
        Transform2D attachmentWorld,
        out XifGeometry bridged,
        out ArtMesh mesh)
    {
        if (part.Node.Get<RigBridge>() is { } bridge &&
            bridge.Evaluate(package, bones, attachmentWorld, source) is { } evaluated)
        {
            ArtMesh built = ArtMesh.Of(evaluated);
            if (built.Triangles.Length > 0)
            {
                bridged = evaluated;
                mesh = built;
                return true;
            }
        }
        bridged = null!;
        mesh = null!;
        return false;
    }

    /// <summary>
    /// Clips a part's geometry against <paramref name="maskTriangles"/> and pushes
    /// the clipped vertices directly into the drawer's vertex buffers.
    /// </summary>
    public static void PushClipped(
        XifGeometry geometry,
        Rect2 uvBounds,
        Transform2D toScreen,
        XifTint tint,
        IReadOnlyList<Vector2> maskTriangles,
        List<Vector2> points,
        List<Color> colors,
        List<Vector2> uvs,
        List<byte> tags)
    {
        var srcPoints = new List<Vector2>();
        var srcColors = new List<Color>();
        var srcUvs = new List<Vector2>();
        var sampled = new List<Vector2>();

        foreach (XifPolygon polygon in geometry.Polygons)
        {
            sampled.Clear();
            XifClipMasking.ExtractSilhouette(new XifGeometry { Polygons = [polygon] }, Transform2D.Identity, sampled);
            Color fill = tint.Apply(polygon.Fill);
            for (int i = 0; i < sampled.Count; i++)
            {
                Vector2 local = sampled[i];
                srcPoints.Add(toScreen * local);
                srcColors.Add(fill);
                srcUvs.Add(UvOf(local, uvBounds));
            }
        }

        if (srcPoints.Count < 3)
            return;

        int before = points.Count;
        XifClipMasking.ClipTriangles(
            maskTriangles,
            CollectionsMarshal.AsSpan(srcPoints),
            CollectionsMarshal.AsSpan(srcColors),
            CollectionsMarshal.AsSpan(srcUvs),
            points,
            colors,
            uvs);
        int added = points.Count - before;
        for (int i = 0; i < added; i++)
            tags.Add(0);
    }

    private static Vector2 UvOf(Vector2 point, Rect2 bounds)
    {
        Vector2 size = new(MathF.Max(bounds.Size.X, 1e-3f), MathF.Max(bounds.Size.Y, 1e-3f));
        Vector2 uv = (point - bounds.Position) / size;
        return new Vector2(Math.Clamp(uv.X, 0f, AcrossTop), uv.Y);
    }
}
