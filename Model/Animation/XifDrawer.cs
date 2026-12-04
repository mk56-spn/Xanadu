using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Core.Items;
using Xanadu.Core.Layering;
using Xanadu.Core.Rendering;
using Xanadu.Model.Levels;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// The one way a Xif is drawn, in play, in the editor and in the animator:
/// every node's geometry becomes triangles, drawn into an
/// <see cref="IRectCanvas"/> each frame, back to front by layer. A plain node
/// is drawn once, or once per copy of its instancer; a rig's parts ride their
/// bones (bent by them when skinned), its chains lie along their simulated
/// points and its cloths' art is laid over their sheets. A node with a common shader is
/// drawn in a run of its own with its params. See Docs/xif-modules.md.
/// </summary>
/// <remarks>
/// What a shader is handed (the seam the shader stack keeps): uv runs 0..1
/// across the geometry's box (y down), and uv.x's whole part is the copy's
/// number, its fraction the place across; <c>unit</c> (the frame's, from <see cref="CanvasMaterial.Unit"/>) is target pixels
/// per Xif unit and <c>xif_seed</c> the instancer's seed. The node's params
/// go in by name. Triangulations are kept per geometry until
/// <see cref="Forget"/>, so whoever edits geometry in place calls it.
/// </remarks>
public sealed partial class XifDrawer
{
    /// <summary>One drawer for everything that never edits what it draws (play, the level editor).</summary>
    public static XifDrawer Shared { get; } = new();

    /// <summary>Keeps a copy's place across from reaching 1, so its whole part stays the copy's number.</summary>
    private const float AcrossTop = 0.999f;

    private ConditionalWeakTable<XifGeometry, ArtMesh> _meshes = [];


    /// <summary>The runs of triangles this draw makes, sorted and drawn at its end.</summary>
    private readonly XifRuns _runs = new();
    private readonly List<XifInstance> _copies = [];
    private readonly XifRigGpu _gpu = new();

    /// <summary>Drops every triangulation and bent mesh kept, after geometry was edited in place.</summary>
    public void Forget()
    {
        _meshes = [];
        _centred = [];
        _dense = [];
        _cuts = [];
        _bent = [];
        _drawnMeshes.Clear();
        _gpu.Forget();
    }

    /// <summary>A geometry's triangles, kept while the geometry lives.</summary>
    public ArtMesh MeshOf(XifGeometry geometry) => _meshes.GetValue(geometry, static g => ArtMesh.Of(g));

    /// <summary>
    /// Draws one node on its own (not its children): its geometry placed by
    /// <paramref name="placement"/> (node space to target), once per copy of its
    /// instancer, shaded by its common shader. <paramref name="unit"/> is target
    /// pixels per node unit, for the shader.
    /// </summary>
    public void DrawNode(IRectCanvas canvas, Handle target, Xif node, Transform2D placement, float unit, XifTint tint)
    {
        if (node.Get<XifGeometry>() is not { } geometry)
            return;
        ArtMesh mesh = MeshOf(geometry);
        if (mesh.Triangles.Length == 0)
            return;

        XifInstancer? instancer = node.Get<XifInstancer>();
        _copies.Clear();
        if (instancer is not null)
            XifInstances.Place(instancer, _copies);
        else
            _copies.Add(new XifInstance(0, Vector2.Zero, 1f, 0f));

        _runs.Clear();
        int start = _runs.Count;
        foreach (XifInstance copy in _copies)
        {
            for (int k = 0; k < mesh.Triangles.Length; k++)
            {
                int index = mesh.Triangles[k];
                Vector2 point = mesh.Points[index];
                _runs.Push(placement * copy.Place(point), tint.Apply(mesh.Colors[index]), UvOf(point, mesh.Bounds, copy.Index), mesh.CurveAt(k));
            }
        }
        _runs.Add(_runs.Of(node, 0, 0, start, instancer?.Seed ?? 0u, unit, mesh.Bounds));
        _runs.Flush(canvas, target, _gpu);
    }

    /// <summary>
    /// Which parts a rig draw takes: all (the default), all but <see cref="Skip"/>,
    /// or <see cref="Only"/> one, with no chains or cloth.
    /// </summary>
    public readonly record struct PartFilter(int Only = -1, int Skip = -1, bool FlatSilhouette = false)
    {
        public PartFilter() : this(-1) { }
    }

    /// <summary>
    /// Draws a rig as posed: every part on its bone (its pose picks the art, the
    /// layer and how see-through, or hides it), every chain along
    /// <paramref name="chains"/>' points and every cloth through
    /// <paramref name="cloths"/>', back to front by layer. <paramref name="placement"/>
    /// maps rig space to the target. The rig stack poses the parts on the GPU; <paramref name="bones"/> and
    /// <paramref name="attachments"/> (rig space, worked out here when not given) are for what is still drawn here.
    /// </summary>
    public void DrawRig(
        IRectCanvas canvas,
        Handle target,
        RigPackage package,
        RigPose pose,
        Transform2D[]? bones,
        Transform2D[]? attachments,
        RigChainSimulation? chains,
        RigClothSimulation? cloths,
        Transform2D placement,
        float unit,
        XifTint tint,
        PartFilter parts = default,
        float time = 0f)
    {
        _runs.Clear();
        _drawnMeshes.Clear();
        _gpu.Begin(package, pose, placement, tint);
        var world = new RigWorld(package, pose, bones, attachments);
        CollectParts(package, pose, world, placement, unit, tint, parts, time);
        if (parts.Only >= 0)
        {
            // One part alone, as an editor holding it draws it over everything else.
            _runs.Flush(canvas, target, _gpu, parts.FlatSilhouette);
            return;
        }
        if (chains is not null)
            CollectChains(package, pose, world, chains, placement, unit, tint, time);
        if (cloths is not null)
            CollectCloths(package, pose, world, cloths, placement, unit, tint, time);
        _runs.Flush(canvas, target, _gpu, parts.FlatSilhouette);
    }

    private void CollectParts(RigPackage package, RigPose pose, RigWorld world, Transform2D placement, float unit, XifTint tint,
        PartFilter filter, float time)
    {
        Transform2D[]? restBones = null;
        Transform2D[]? restAttachments = null;
        HashSet<int>? maskTargets = XifDrawerBridge.FindMaskTargets(package);
        Dictionary<int, XifDrawerBridge.MaskShape>? masks = maskTargets is not null ? [] : null;
        for (int i = 0; i < package.Attachments.Count; i++)
        {
            if (i == filter.Skip || (filter.Only >= 0 && i != filter.Only))
                continue;
            RigAttachment part = package.Attachments[i];
            if (part.Particles is not null)
                continue;
            RigAttachmentState state = i < pose.AttachmentStates.Length ? pose.AttachmentStates[i] : default;
            if (i >= pose.AttachmentStates.Length && part.Hidden)
                continue;
            float alpha = state.Alpha;
            if (alpha <= 0f)
                continue;

            int art = state.Art >= 0 && state.Art < part.ArtCount ? state.Art : 0;
            int at = i;
            XifGeometry geometry = part.Art(art);
            ArtMesh mesh = MeshOf(geometry);
            Transform2D toScreen = default;
            if (OnGpu(part))
            {
                if (mesh.Triangles.Length == 0)
                    continue;
                if (masks is not null && maskTargets!.Contains(i))
                    masks[i] = new XifDrawerBridge.MaskShape(geometry, () => placement * world.Attachments[at]);
            }
            else if (!XifDrawerBridge.TryResolvePart(package, i, part, geometry, world.Bones, world.Attachments[i], placement, MeshOf,
                    maskTargets, masks, out geometry, out mesh, out toScreen))
                continue;

            var partTint = tint with { Modulate = tint.Modulate * part.SelfModulate * new Color(1f, 1f, 1f, alpha) };
            int layer = DrawOrder.ClampLayer(state.LayerOf(part));
            int start = _runs.Count;
            if (maskTargets?.Contains(i) == true)
                _gpu.Shows(i, mesh);
            Color own = part.SelfModulate * new Color(1f, 1f, 1f, alpha);
            if (part.Mesh is null && OnGpu(part) && _gpu.Part(package, i, part, mesh, own) is { } onGpu)
            {
                _runs.Add(new XifRun(layer, AnimatorDrawOrder.Attachment(i), start, 0, "", 0u, unit) { Gpu = onGpu });
                continue;
            }
            if (part.Mesh is { } skin)
            {
                if (restBones is null || restAttachments is null)
                {
                    RigPose rest = RigClothLayout.RestPose(package);
                    restBones = RigRig.WorldBones(package, rest);
                    restAttachments = RigRig.WorldAttachments(package, rest, restBones);
                    _gpu.Rest(restBones, restAttachments);
                }
                if (Weighed(package, part, skin, geometry, mesh, restBones, restAttachments[i]) is { } weighed)
                {
                    (Transform2D[] restB, Transform2D restA) = (restBones, restAttachments[i]);
                    var later = new Lazy<(Vector2[], int[])>(() =>
                        (Bent(weighed, package, pose, world.Bones, world.Attachments[at], restB, restA, placement), weighed.Triangles));
                    _drawnMeshes[i] = later;
                    if (OnGpu(part) && _gpu.Skin(i, weighed.Influences, weighed.Weights!, weighed.RestPoints, weighed.Triangles, weighed.Colors, own) is { } bentOnGpu)
                    {
                        _runs.Add(new XifRun(layer, AnimatorDrawOrder.Attachment(i), start, 0, "", 0u, unit) { Gpu = bentOnGpu });
                        continue;
                    }
                    (Vector2[] drawn, _) = later.Value;
                    foreach (int index in weighed.Triangles)
                        _runs.Push(drawn[index], partTint.Apply(weighed.Colors[index]), UvOf(weighed.Local[index], mesh.Bounds, 0));
                }
            }
            else if (!XifDrawerBridge.TryPushClipped(package, i, part, geometry, mesh.Bounds, toScreen, partTint, masks, _runs.Points, _runs.Colors, _runs.Uvs, _runs.Tags))
            {
                for (int k = 0; k < mesh.Triangles.Length; k++)
                {
                    int index = mesh.Triangles[k];
                    _runs.Push(toScreen * mesh.Points[index], partTint.Apply(mesh.Colors[index]), UvOf(mesh.Points[index], mesh.Bounds, 0), mesh.CurveAt(k));
                }
            }
            if (_runs.Count > start)
            {
                XifRigContext context = XifRigContext.OfAttachment(package, pose, world.Bones, world.Attachments, i, time: time);
                _runs.Add(_runs.Of(part.Node, layer, AnimatorDrawOrder.Attachment(i), start, 0u, unit, mesh.Bounds, context));
            }
        }
    }

    private void CollectChains(RigPackage package, RigPose pose, RigWorld world, RigChainSimulation simulation,
        Transform2D placement, float unit, XifTint tint, float time)
    {
        for (int c = 0; c < package.Chains.Count; c++)
        {
            RigChain chain = package.Chains[c];
            if (chain.Node.Get<XifGeometry>() is not { } geometry)
                continue;
            ArtMesh art = MeshOf(geometry);
            if (art.Triangles.Length == 0)
                continue;

            IReadOnlyList<Vector2> points = simulation.Points(c);
            int segments = Math.Max(0, points.Count - 1);
            if (segments == 0)
                continue;
            int layer = DrawOrder.ClampLayer(RigChainArt.LayerOf(package, chain));
            int start = _runs.Count;

            if (chain.Sheet)
            {
                (Vector2[] strip, Vector2[] uvs, int[] triangles) = RigChainArt.Sheet(points, chain.Width);
                if (triangles.Length == 0)
                    continue;
                ArtMesh dense = DenseOf(geometry, Math.Max(1, chain.Segments));
                Vector2 size = dense.Bounds.Size.Max(Vector2.One);
                foreach (int index in dense.Triangles)
                {
                    Vector2 uv = (dense.Points[index] - dense.Bounds.Position) / size;
                    _runs.Push(placement * RigChainArt.OnSheet(strip, uvs, uv), tint.Apply(dense.Colors[index]), uv);
                }
                XifRigContext context = XifRigContext.OfBone(package, pose, world.Bones, chain.BoneId, time);
                _runs.Add(_runs.Of(chain.Node, layer, AnimatorDrawOrder.Chain(c, 0), start, 0u, unit, context: context));
                continue;
            }

            XifRigContext pieceContext = XifRigContext.OfBone(package, pose, world.Bones, chain.BoneId, time);
            ArtMesh centred = CentredOf(geometry);
            for (int s = 0; s < segments; s++)
            {
                int piece = _runs.Count;
                Transform2D at = placement * RigChainArt.Segment(points[s], points[s + 1], s, segments, chain.Width, centred.Bounds.Size);
                foreach (int index in centred.Triangles)
                    _runs.Push(at * centred.Points[index], tint.Apply(centred.Colors[index]), UvOf(centred.Points[index], centred.Bounds, s));
                _runs.Add(_runs.Of(chain.Node, layer, AnimatorDrawOrder.Chain(c, s), piece, 0u, unit, context: pieceContext));
            }
        }
    }

    private void CollectCloths(RigPackage package, RigPose pose, RigWorld world, RigClothSimulation simulation,
        Transform2D placement, float unit, XifTint tint, float time)
    {
        for (int c = 0; c < package.Cloths.Count; c++)
        {
            RigCloth cloth = package.Cloths[c];
            if (cloth.Node.Get<XifGeometry>() is not { } geometry)
                continue;
            IReadOnlyList<Vector2> points = simulation.Points(c);
            if (points.Count != cloth.Count || cloth.Columns < 2 || cloth.Rows < 2)
                continue;

            RigClothArt.Cut cut = CutOf(geometry, cloth.Columns, cloth.Rows);
            if (cut.Triangles.Length == 0)
                continue;
            int start = _runs.Count;
            foreach (int index in cut.Triangles)
            {
                Vector2 uv = cut.Uvs[index];
                _runs.Push(placement * RigClothArt.On(points, cloth.Columns, cut.Cells[index], cut.InCell[index]),
                    tint.Apply(cut.Colors[index]), new Vector2(Math.Clamp(uv.X, 0f, AcrossTop), uv.Y));
            }
            XifRigContext context = XifRigContext.OfBone(package, pose, world.Bones, "", time);
            _runs.Add(_runs.Of(cloth.Node, DrawOrder.ClampLayer(cloth.ZOrder), AnimatorDrawOrder.Cloth(c), start, 0u, unit, cut.Bounds, context));
        }
    }

    private ConditionalWeakTable<XifGeometry, Dictionary<(int, int), RigClothArt.Cut>> _cuts = [];

    /// <summary>A geometry cut along a cloth grid, kept per grid size while the geometry lives.</summary>
    private RigClothArt.Cut CutOf(XifGeometry geometry, int columns, int rows)
    {
        Dictionary<(int, int), RigClothArt.Cut> byGrid = _cuts.GetOrCreateValue(geometry);
        if (!byGrid.TryGetValue((columns, rows), out RigClothArt.Cut? cut))
            byGrid[(columns, rows)] = cut = RigClothArt.Of(MeshOf(geometry), columns, rows);
        return cut;
    }

    /// <summary>
    /// Whether the rig stack draws a part: its art on its bone or bent by its skin, clipped or not. Bridged and shaded
    /// parts are still drawn here.
    /// </summary>
    private static bool OnGpu(RigAttachment part) =>
        part.Node.Get<RigBridge>() is null && ShaderOf(part.Node).Length == 0;

    /// <summary>
    /// The common shader a node draws with, when it names one the game knows, with its
    /// known layers stacked over it (<see cref="ShaderLayersKey"/>); empty for plain.
    /// </summary>
    internal static string ShaderOf(Xif node)
    {
        if (node.Get<XifShader>() is not { } module)
            return "";

        XifShaderRef shader = module.Shader;
        bool based = shader.Scope == XifShaderScope.Common && CommonShaders.IsKnown(shader.Path);
        if (module.Layers.Count == 0)
            return based ? shader.Path : "";

        var stack = new List<string>(module.Layers.Count + 1);
        if (based)
            stack.Add(shader.Path);
        foreach (string layer in module.Layers)
        {
            if (CommonShaders.IsKnown(layer))
                stack.Add(layer);
        }
        return ShaderLayersKey.Of(stack);
    }

    private static Vector2 UvOf(Vector2 point, Rect2 bounds, int copy)
    {
        Vector2 size = new(MathF.Max(bounds.Size.X, 1e-3f), MathF.Max(bounds.Size.Y, 1e-3f));
        Vector2 uv = (point - bounds.Position) / size;
        return new Vector2(copy + Math.Clamp(uv.X, 0f, AcrossTop), uv.Y);
    }

    private ConditionalWeakTable<XifGeometry, ArtMesh> _centred = [];
    private ConditionalWeakTable<XifGeometry, Dictionary<int, ArtMesh>> _dense = [];

    private ArtMesh CentredOf(XifGeometry geometry) => _centred.GetValue(geometry, g => MeshOf(g).Centred());

    private ArtMesh DenseOf(XifGeometry geometry, int segments)
    {
        Dictionary<int, ArtMesh> bySegments = _dense.GetOrCreateValue(geometry);
        if (!bySegments.TryGetValue(segments, out ArtMesh? mesh))
            bySegments[segments] = mesh = ArtMesh.Dense(geometry, RigChainArt.SheetSteps * segments * 2);
        return mesh;
    }
}
