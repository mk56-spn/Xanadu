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
            CollectChains(package, pose, chains, unit, time);
        if (cloths is not null)
            CollectCloths(package, pose, cloths, unit, time);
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
            int layer = DrawOrder.ClampLayer(state.LayerOf(part));
            int start = _runs.Count;
            XifRun GpuRun(RigGpuPart drawn) => GpuRunOf(part.Node, layer, AnimatorDrawOrder.Attachment(at), drawn, unit, mesh.Bounds, 0f,
                () => XifRigContext.OfAttachment(package, pose, null, null, at, time: time));
            if (OnGpu(part) && part.Node.Get<RigBridge>() is { } bridge &&
                _gpu.Bridge(package, i, part, bridge, geometry, part.SelfModulate * new Color(1f, 1f, 1f, alpha)) is { } bridged)
            {
                if (masks is not null && maskTargets!.Contains(i))
                {
                    masks[i] = new XifDrawerBridge.MaskShape(() =>
                        (XifDrawerBridge.TryEvaluateBridge(package, part, geometry, world.Bones, world.Attachments[at], out XifGeometry shape, out _)
                            ? shape : null, placement));
                }
                _runs.Add(GpuRun(bridged));
                continue;
            }
            if (OnGpu(part))
            {
                if (mesh.Triangles.Length == 0)
                    continue;
                if (masks is not null && maskTargets!.Contains(i))
                    masks[i] = new XifDrawerBridge.MaskShape(() => (geometry, placement * world.Attachments[at]));
            }
            else if (!XifDrawerBridge.TryResolvePart(package, i, part, geometry, world.Bones, world.Attachments[i], placement, MeshOf,
                    maskTargets, masks, out geometry, out mesh, out toScreen))
                continue;

            var partTint = tint with { Modulate = tint.Modulate * part.SelfModulate * new Color(1f, 1f, 1f, alpha) };
            if (maskTargets?.Contains(i) == true)
                _gpu.Shows(i, mesh);
            Color own = part.SelfModulate * new Color(1f, 1f, 1f, alpha);
            if (part.Mesh is null && OnGpu(part) && _gpu.Part(package, i, part, mesh, own) is { } onGpu)
            {
                _runs.Add(GpuRun(onGpu));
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
                    if (OnGpu(part) && _gpu.Skin(i, weighed.Influences, weighed.Weights!, weighed.RestPoints, weighed.Local, weighed.Triangles,
                            weighed.Colors, own) is { } bentOnGpu)
                    {
                        _runs.Add(GpuRun(bentOnGpu));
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

    /// <summary>
    /// Draws chain <paramref name="chain"/> of <paramref name="simulation"/> as a guide onto <paramref name="target"/>,
    /// where this drawer's last <see cref="DrawRig"/> this frame swung it: a line <paramref name="line"/> pixels wide
    /// and a dot <paramref name="dot"/> across on each point past the first.
    /// </summary>
    public void DrawChainGuide(IRectCanvas canvas, Handle target, RigChainSimulation simulation, int chain, Color colour,
        float line, float dot) => _gpu.Guide(canvas, target, simulation, chain, colour, line, dot);

    /// <summary>
    /// A run of something the rig stack draws: plain, or placed for its node's shader with its texture spots across
    /// <paramref name="box"/>, moved across by <paramref name="uvShift"/>, and its rig values from <paramref name="context"/>.
    /// </summary>
    private XifRun GpuRunOf(Xif node, int layer, int order, RigGpuPart drawn, float unit, Rect2 box, float uvShift,
        Func<XifRigContext> context) =>
        ShaderOf(node).Length == 0
            ? new XifRun(layer, order, _runs.Count, 0, "", 0u, unit) { Gpu = drawn }
            : _runs.Of(node, layer, order, _runs.Count, 0u, unit, box, context()) with { Gpu = drawn, UvShift = uvShift };

    private void CollectChains(RigPackage package, RigPose pose, RigChainSimulation simulation, float unit, float time)
    {
        for (int c = 0; c < package.Chains.Count; c++)
        {
            RigChain chain = package.Chains[c];
            if (chain.Node.Get<XifGeometry>() is not { } geometry || MeshOf(geometry).Triangles.Length == 0)
            {
                // Swung all the same, for its guide.
                _gpu.Swing(package, simulation, c);
                continue;
            }
            int layer = DrawOrder.ClampLayer(RigChainArt.LayerOf(package, chain));
            XifRigContext Context() => XifRigContext.OfBone(package, pose, chain.BoneId, time);
            int segments = Math.Max(1, chain.Segments);
            if (chain.Sheet)
            {
                ArtMesh dense = DenseOf(geometry, segments);
                if (_gpu.Chain(package, simulation, c, 0, dense, dense.Bounds.Position, dense.Bounds.Size) is { } sheet)
                    _runs.Add(GpuRunOf(chain.Node, layer, AnimatorDrawOrder.Chain(c, 0), sheet, unit, dense.Bounds, 0f, Context));
                continue;
            }

            ArtMesh centred = CentredOf(geometry);
            for (int s = 0; s < segments; s++)
            {
                if (_gpu.Chain(package, simulation, c, s, centred, Vector2.Zero, centred.Bounds.Size) is { } piece)
                    _runs.Add(GpuRunOf(chain.Node, layer, AnimatorDrawOrder.Chain(c, s), piece, unit, centred.Bounds, s, Context));
            }
        }
    }

    private void CollectCloths(RigPackage package, RigPose pose, RigClothSimulation simulation, float unit, float time)
    {
        for (int c = 0; c < package.Cloths.Count; c++)
        {
            RigCloth cloth = package.Cloths[c];
            if (cloth.Columns < 2 || cloth.Rows < 2)
                continue;
            // A cloth with no art still hangs, for its grid to show.
            RigClothArt.Cut cut = cloth.Node.Get<XifGeometry>() is { } geometry ? CutOf(geometry, cloth.Columns, cloth.Rows) : NoCut;
            if (_gpu.Cloth(package, simulation, c, cut) is { } drawn)
            {
                _runs.Add(GpuRunOf(cloth.Node, DrawOrder.ClampLayer(cloth.ZOrder), AnimatorDrawOrder.Cloth(c), drawn, unit,
                    cut.Bounds, 0f, () => XifRigContext.OfBone(package, pose, "", time)));
            }
        }
    }

    private static readonly RigClothArt.Cut NoCut = new([], [], [], [], [], default);

    /// <summary>
    /// Draws cloth <paramref name="cloth"/>'s grid onto <paramref name="target"/>, where this drawer's last
    /// <see cref="DrawRig"/> this frame left it: lines <paramref name="line"/> pixels wide, and a dot on each point.
    /// </summary>
    public void DrawClothGuide(IRectCanvas canvas, Handle target, RigClothSimulation simulation, int cloth, Color colour, float line,
        Func<int, (Color Colour, float Size)> dot) => _gpu.ClothGuide(canvas, target, simulation, cloth, colour, line, dot);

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
    /// Whether the rig stack draws a part: its art on its bone, bent by its skin or bridged, clipped or not. A shaded
    /// part is placed there too, for its shader to draw, unless it is clipped, which is still drawn here.
    /// </summary>
    private static bool OnGpu(RigAttachment part) => ShaderOf(part.Node).Length == 0 || part.Node.Get<XifClipMask>() is not { Enabled: true };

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
