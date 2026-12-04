using Xanadu.Core.Items;
using Xanadu.Slang;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// A drawer's rigs on the GPU: the <c>Assets/Shaders/Engine/rig</c> stack poses every rig drawn this frame (its bones
/// walked into rig space, its parts carried onto them) and draws the parts it is given, each from its art's
/// triangles kept on the GPU in the art's own space. The CPU hands over the clip's local poses and which parts draw
/// in what order; it never places a point.
/// </summary>
internal sealed class XifRigGpu
{
    private const string StackPath = "Assets/Shaders/Engine/rig";

    /// <summary>Instances past this in one frame start the lists again, so a canvas that never draws can't grow them.</summary>
    private const int MostInstances = 4096;

    /// <summary>Words a shaded span's shader takes from the GPU (shade.slang): its bone's angle and depth, and the rig's facing.</summary>
    private const int PlacedWords = 3;

    private static int _nextId;

    private readonly List<GpuRigBone> _bones = [];
    private readonly List<GpuRigPart> _parts = [];
    /// <summary>Joints and parts of every rig drawn this frame: the GPU works their poses out (sample.slang).</summary>
    private int _jointCount, _partCount;
    private readonly List<GpuRigInstance> _instances = [];
    private readonly List<GpuRigSpan> _spans = [];
    private readonly List<GpuRigSpan> _shaded = [], _masked = [];
    private readonly List<GpuRigPlace> _restBones = [];
    private readonly List<GpuRigPlace> _restParts = [];
    /// <summary>This frame's grid skins, each once, for the GPU to weigh when its stamp is new (weigh.slang).</summary>
    private readonly List<GpuSkinWeigh> _weighs = [];
    private readonly HashSet<RigGridKept> _weighed = [];
    private readonly XifRigCorners _corners = new();
    private readonly XifRigChains _chains = new();
    private readonly XifRigCloths _cloths = new();
    private readonly XifRigBridges _bridges = new();
    private readonly XifRigPoses _poses = new();
    private long _frame = -1;

    /// <summary>The rig's copies (triangles) handed out this frame: the next range starts here.</summary>
    private int _copies;

    /// <summary>Shaded triangles this drawer placed this frame, and corners every drawer placed (they share the list).</summary>
    private int _shadedTriangles, _maskedTriangles;
    private static int _placedCorners, _placedWords, _placedMasks;
    private static long _placedFrame = -1;

    /// <summary>The material the rig stack runs as, this drawer's own.</summary>
    public CanvasMaterial Material { get; } =
        new(StackPath, instance: $"rig#{System.Threading.Interlocked.Increment(ref _nextId)}");

    /// <summary>Drops every part's triangles kept, after art was edited in place.</summary>
    public void Forget()
    {
        _corners.Forget();
        _poses.Forget();
    }

    /// <summary>The rig instance being drawn: the one <see cref="Begin"/> added last.</summary>
    private int _instance;

    /// <summary>The art each part that others clip to was drawn with in this rig, by part.</summary>
    private readonly Dictionary<int, ArtMesh> _shown = [];

    /// <summary>Where the triangles of each bridged part drawn in this rig sit in <c>bridgeCorners</c>, by part.</summary>
    private readonly Dictionary<int, (int First, int Triangles)> _shownBridges = [];

    /// <summary>Adds one rig drawn this frame, posed as <paramref name="play"/> says and placed by <paramref name="placement"/>; the parts that follow are its.</summary>
    public void Begin(RigPackage package, RigPlay play, Transform2D placement, XifTint tint)
    {
        _shown.Clear();
        _shownBridges.Clear();
        long frame = CanvasServer.Current.Frame;
        if (frame != _frame || _instances.Count >= MostInstances)
        {
            _frame = frame;
            _bones.Clear();
            _parts.Clear();
            (_jointCount, _partCount) = (0, 0);
            _instances.Clear();
            _spans.Clear();
            _shaded.Clear();
            _masked.Clear();
            (_shadedTriangles, _maskedTriangles) = (0, 0);
            _restBones.Clear();
            _restParts.Clear();
            _weighs.Clear();
            _weighed.Clear();
            _chains.Clear();
            _cloths.Clear();
            _bridges.Clear();
            _poses.Clear();
            _copies = 0;
        }

        int firstJoint = _jointCount, firstPart = _partCount;
        _jointCount += package.Skeleton.Bones.Count;
        _partCount += package.Attachments.Count;
        List<RigBone> skeleton = package.Skeleton.Bones;
        for (int b = 0; b < skeleton.Count; b++)
        {
            _bones.Add(new GpuRigBone(skeleton[b].Parent, skeleton.FindIndex(candidate => candidate.Parent == b), skeleton[b].Tip));
            _restBones.Add(GpuRigPlace.Identity);
        }
        for (int p = 0; p < package.Attachments.Count; p++)
        {
            RigAttachment part = package.Attachments[p];
            _parts.Add(new GpuRigPart(RigRig.FindBone(package, part.BoneId), package.AttachmentParents[p]));
            _restParts.Add(GpuRigPlace.Identity);
        }

        (uint firstOp, uint ops) = _poses.Add(package, play);
        _instances.Add(new GpuRigInstance
        {
            FirstOp = firstOp, Ops = ops,
            FacingLeft = FirstBone(package, "shoulderL", "armL"), FacingRight = FirstBone(package, "shoulderR", "armR"),
            FirstJoint = (uint)firstJoint, FirstPart = (uint)firstPart,
            BoneCount = (uint)skeleton.Count, PartCount = (uint)package.Attachments.Count,
            PlaceX = placement.X, PlaceY = placement.Y, PlaceAt = placement.Origin,
            Modulate = XifRigCorners.Of(tint.Modulate), Flash = new Vector4(tint.Flash.R, tint.Flash.G, tint.Flash.B, tint.FlashAmount),
        });
        _instance = _instances.Count - 1;
    }

    /// <summary>The rig being drawn at rest, in rig space, for its bent parts to bend from.</summary>
    public void Rest(Transform2D[] bones, Transform2D[] parts)
    {
        GpuRigInstance inst = _instances[_instance];
        for (int b = 0; b < bones.Length && b < inst.BoneCount; b++)
            _restBones[(int)inst.FirstJoint + b] = GpuRigPlace.Of(bones[b]);
        for (int p = 0; p < parts.Length && p < inst.PartCount; p++)
            _restParts[(int)inst.FirstPart + p] = GpuRigPlace.Of(parts[p]);
    }

    /// <summary>
    /// Part <paramref name="part"/> of the rig being drawn as a bent mesh: its <paramref name="triangles"/> over skin
    /// points resting at <paramref name="restPoints"/> (rig space), coloured <paramref name="colours"/>, each following
    /// <paramref name="bones"/> (the part's own bone first) by its <paramref name="weights"/>. Kept while the weights live.
    /// </summary>
    public RigGpuPart? Skin(int part, IReadOnlyList<int> bones, float[][] weights, Vector2[] restPoints, Vector2[] local,
        int[] triangles, Color[] colours, Color modulate)
    {
        if (triangles.Length < 3)
            return null;
        RigKept kept = _corners.Skin(bones, weights, restPoints, local, triangles, colours);
        return new RigGpuPart(_instance, part, kept.First, kept.Triangles, modulate, -1, 0, 0);
    }

    /// <summary>
    /// Part <paramref name="part"/> of the rig being drawn as a bent grid, kept for <paramref name="owner"/> and weighed
    /// on the GPU at this rig's rest, again whenever <paramref name="rest"/> is not the rest it was weighed for.
    /// </summary>
    public RigGpuPart? Grid(int part, object owner, object rest, RigGrid grid, Color modulate)
    {
        if (grid.Triangles.Length < 3)
            return null;
        RigGridKept kept = _corners.Grid(owner, rest, grid);
        if (_weighed.Add(kept))
            _weighs.Add(kept.Weigh(_instance));
        return new RigGpuPart(_instance, part, kept.Corners.First, kept.Corners.Triangles, modulate, -1, 0, 0);
    }

    /// <summary>The weights the GPU last reported for the grid kept for <paramref name="owner"/>; null before it has.</summary>
    public float[][]? Weights(object owner) => _corners.GridOf(owner)?.Weights(Material.Reports);

    /// <summary>
    /// Segment <paramref name="segment"/> of chain <paramref name="chain"/> in the rig being drawn, swung by
    /// <paramref name="simulation"/>: <paramref name="art"/> stretched onto the segment, or bent along the whole chain
    /// for a sheet (<paramref name="artAt"/> + <paramref name="artSize"/> spanning it root to tip).
    /// </summary>
    public RigGpuPart? Chain(RigPackage package, RigChainSimulation simulation, int chain, int segment, ArtMesh art,
        Vector2 artAt, Vector2 artSize)
    {
        if (art.Triangles.Length < 3)
            return null;
        RigKept kept = _corners.Of(art);
        int run = _chains.Run(package, simulation, chain, _instance, artAt, artSize);
        return new RigGpuPart(_instance, 0, kept.First, kept.Triangles, Colors.White, -1, 0, 0, run, segment,
            Bone: RigRig.FindBone(package, package.Chains[chain].BoneId));
    }

    /// <summary>Cloth <paramref name="cloth"/> of the rig being drawn, simulated by <paramref name="simulation"/>, drawn as <paramref name="cut"/>.</summary>
    public RigGpuPart? Cloth(RigPackage package, RigClothSimulation simulation, int cloth, RigClothArt.Cut cut)
    {
        int run = _cloths.Run(package, simulation, cloth, _instance, Material.Reports);
        if (cut.Triangles.Length < 3)
            return null;
        RigKept kept = _corners.Cut(cut);
        return new RigGpuPart(_instance, 0, kept.First, kept.Triangles, Colors.White, -1, 0, 0, run, 0, GpuRigSpan.LookCloth);
    }

    /// <summary>
    /// Draws cloth <paramref name="cloth"/>'s grid onto <paramref name="target"/> as it was drawn this frame: lines
    /// <paramref name="line"/> pixels wide between neighbours, and a dot on each point, coloured and sized by <paramref name="dot"/>.
    /// </summary>
    public void ClothGuide(IRectCanvas canvas, Handle target, RigClothSimulation simulation, int cloth, Color colour, float line,
        Func<int, (Color Colour, float Size)> dot)
    {
        if (_cloths.Drawn(simulation, cloth) is not var (run, instance, columns, rows))
            return;
        RigKept piece = _corners.Of(XifRigChains.Line), round = _corners.Of(XifRigChains.Dot);
        var guide = new List<RigGpuPart>(columns * rows * 3);
        for (int p = 0; p < columns * rows; p++)
        {
            if (p % columns + 1 < columns)
                guide.Add(new RigGpuPart(instance, 0, piece.First, piece.Triangles, colour, -1, 0, 0, run, p, GpuRigSpan.LookClothAcross, line));
            if (p / columns + 1 < rows)
                guide.Add(new RigGpuPart(instance, 0, piece.First, piece.Triangles, colour, -1, 0, 0, run, p, GpuRigSpan.LookClothDown, line));
        }
        for (int p = 0; p < columns * rows; p++)
        {
            (Color c, float size) = dot(p);
            guide.Add(new RigGpuPart(instance, 0, round.First, round.Triangles, c, -1, 0, 0, run, p, GpuRigSpan.LookClothDot, size));
        }
        Draw(canvas, target, CollectionsMarshal.AsSpan(guide));
    }

    /// <summary>Chain <paramref name="chain"/> swung this frame with nothing of it drawn.</summary>
    public void Swing(RigPackage package, RigChainSimulation simulation, int chain) =>
        _chains.Run(package, simulation, chain, _instance, Vector2.Zero, Vector2.One);

    /// <summary>
    /// Draws chain <paramref name="chain"/>'s guide onto <paramref name="target"/> as it was drawn this frame: a line
    /// <paramref name="line"/> pixels wide through its points and a dot <paramref name="dot"/> across on each but the first.
    /// </summary>
    public void Guide(IRectCanvas canvas, Handle target, RigChainSimulation simulation, int chain, Color colour, float line, float dot)
    {
        if (_chains.Drawn(simulation, chain) is not var (run, instance, points))
            return;
        RigKept piece = _corners.Of(XifRigChains.Line), round = _corners.Of(XifRigChains.Dot);
        var guide = new List<RigGpuPart>(2 * points);
        for (int s = 0; s + 1 < points; s++)
            guide.Add(new RigGpuPart(instance, 0, piece.First, piece.Triangles, colour, -1, 0, 0, run, s, GpuRigSpan.LookLine, line));
        for (int p = 1; p < points; p++)
            guide.Add(new RigGpuPart(instance, 0, round.First, round.Triangles, colour, -1, 0, 0, run, p, GpuRigSpan.LookDot, dot));
        Draw(canvas, target, CollectionsMarshal.AsSpan(guide));
    }

    /// <summary>Part <paramref name="part"/>, which others clip to, is drawn in this rig as <paramref name="mesh"/>.</summary>
    public void Shows(int part, ArtMesh mesh) => _shown[part] = mesh;

    /// <summary>
    /// Part <paramref name="index"/> of the rig being drawn, as <paramref name="mesh"/>, tinted by
    /// <paramref name="modulate"/>; clipped, as the CPU clips, to the part its mask names when that part was drawn.
    /// </summary>
    public RigGpuPart? Part(RigPackage package, int index, RigAttachment part, ArtMesh mesh, Color modulate)
    {
        if (mesh.Triangles.Length < 3)
            return null;
        RigKept kept = _corners.Of(mesh);
        return Clipped(package, index, part, new RigGpuPart(_instance, index, kept.First, kept.Triangles, modulate, -1, 0, 0));
    }

    /// <summary>
    /// Part <paramref name="index"/> of the rig being drawn, its shape built from the bones by <paramref name="bridge"/>
    /// on the GPU, tinted by <paramref name="modulate"/> and clipped as <see cref="Part(RigPackage, int, RigAttachment, ArtMesh, Color)"/>
    /// clips; null when it can't be bridged. Parts drawn later may clip to it.
    /// </summary>
    public RigGpuPart? Bridge(RigPackage package, int index, RigAttachment part, RigBridge bridge, XifGeometry source, Color modulate)
    {
        if (_bridges.Run(package, _instance, index, bridge, source) is not var (first, triangles, run))
            return null;
        _shownBridges[index] = (first, triangles);
        return Clipped(package, index, part, new RigGpuPart(_instance, index, first, triangles, modulate, -1, 0, 0, Segment: run,
            Look: GpuRigSpan.LookBridge));
    }

    /// <summary>
    /// <paramref name="drawn"/> shown only inside the part its clip mask names, when that part was drawn: its kept art
    /// (tested in its own space), or the triangles its bridge made this frame (in rig space).
    /// </summary>
    private RigGpuPart Clipped(RigPackage package, int index, RigAttachment part, RigGpuPart drawn)
    {
        int mask = part.Node.Get<XifClipMask>() is { Enabled: true } clip ? RigMaskTargets.ResolveMaskTarget(package, index, clip) : -1;
        if (mask < 0)
            return drawn;
        if (_shownBridges.TryGetValue(mask, out (int First, int Triangles) bridged))
            return drawn with { MaskPart = mask, MaskCorner = bridged.First, MaskTriangles = bridged.Triangles, MaskBridged = true };
        if (_shown.TryGetValue(mask, out ArtMesh? shape) && shape.Triangles.Length >= 3)
        {
            RigKept kept = _corners.Of(shape);
            return drawn with { MaskPart = mask, MaskCorner = kept.First, MaskTriangles = kept.Triangles };
        }
        return drawn;
    }

    /// <summary>
    /// Places <paramref name="part"/>'s triangles for a common shader's copy graph to draw (shade.slang), its texture
    /// spots across <paramref name="box"/>, and clipped to its mask part: how its shader draws them
    /// (<see cref="PlacedDraw"/>), or null when the frame's room is spent. The rig draws on <paramref name="target"/>
    /// at least once a frame, for its passes to run.
    /// </summary>
    public PlacedDraw? Placed(IRectCanvas canvas, Handle target, RigGpuPart part, Rect2 box, float uvShift)
    {
        if (CanvasServer.Current.Frame != _placedFrame)
            (_placedFrame, _placedCorners, _placedWords, _placedMasks) = (CanvasServer.Current.Frame, 0, 0, 0);
        if (_placedCorners + part.Triangles * 3 > SlangCopies.PlacedCorners || _placedWords + PlacedWords > SlangCopies.PlacedWords ||
            _placedMasks + part.MaskTriangles * 3 > SlangCopies.PlacedMaskCorners)
            return null;
        (uint at, uint words, uint mask) = ((uint)_placedCorners, (uint)_placedWords, (uint)_placedMasks);
        _placedCorners += part.Triangles * 3;
        _placedWords += PlacedWords;
        _placedMasks += part.MaskTriangles * 3;
        GpuRigSpan span = SpanOf(part, _shadedTriangles) with
        {
            UvAt = box.Position, UvSize = box.Size, UvShift = uvShift, PlacedAt = at, WordsAt = words, MaskAt = mask,
        };
        _shaded.Add(span);
        if (part.MaskTriangles > 0)
        {
            _masked.Add(span with { CopyStart = (uint)_maskedTriangles });
            _maskedTriangles += part.MaskTriangles;
        }
        _shadedTriangles += part.Triangles;
        if (_copies == 0)
        {
            RigKept dot = _corners.Of(XifRigChains.Dot);
            Draw(canvas, target, [new RigGpuPart(_instance, 0, dot.First, 1, new Color(0f, 0f, 0f, 0f), -1, 0, 0)]);
        }
        else
            Send();
        return new PlacedDraw(at, (uint)part.Triangles,
            [
                new PlacedValue(XifRigValues.BoneAngleName, words, 1), new PlacedValue(XifRigValues.DepthName, words + 1, 1),
                new PlacedValue(XifRigValues.FacingName, words + 2, 1),
            ], mask, (uint)part.MaskTriangles);
    }

    private static int FirstBone(RigPackage package, string a, string b) =>
        RigRig.FindBone(package, a) is var found and >= 0 ? found : RigRig.FindBone(package, b);

    /// <summary>Draws <paramref name="parts"/> in order onto <paramref name="target"/>, one range of the rig's copies.</summary>
    public void Draw(IRectCanvas canvas, Handle target, ReadOnlySpan<RigGpuPart> parts)
    {
        if (parts.IsEmpty)
            return;
        int first = _copies, at = first;
        foreach (RigGpuPart part in parts)
        {
            _spans.Add(SpanOf(part, at));
            at += part.Triangles;
        }
        _copies = at;
        Send();
        Material.Set("copyCount", at);
        canvas.SelectMaterial(Material);
        canvas.DrawGraph(target, (uint)first, (uint)(at - first));
        canvas.SelectMaterial(null);
    }

    private static GpuRigSpan SpanOf(RigGpuPart part, int start) => new()
    {
        CopyStart = (uint)start, FirstCorner = (uint)part.FirstCorner, Part = (uint)part.Part,
        Instance = (uint)part.Instance, Modulate = XifRigCorners.Of(part.Modulate),
        MaskCorner = (uint)part.MaskCorner, MaskTriangles = (uint)part.MaskTriangles, MaskPart = (uint)Math.Max(part.MaskPart, 0),
        MaskBridged = part.MaskBridged ? 1u : 0u,
        Chain = part.Chain < 0 ? GpuRigSpan.NoChain : (uint)part.Chain, Segment = (uint)part.Segment,
        Look = part.Look, Size = part.Size, Bone = part.Bone,
    };

    private void Send()
    {
        HostLists lists = Material.Lists;
        XifRigCorners.Send(lists, "bones", _bones);
        XifRigCorners.Send(lists, "parts", _parts);
        XifRigCorners.Send(lists, "instances", _instances);
        XifRigCorners.Send(lists, "spans", _spans);
        XifRigCorners.Send(lists, "shadedSpans", _shaded);
        XifRigCorners.Send(lists, "maskedSpans", _masked);
        XifRigCorners.Send(lists, "restBones", _restBones);
        XifRigCorners.Send(lists, "restParts", _restParts);
        XifRigCorners.Send(lists, "skinWeighs", _weighs);
        lists.Size("boneWorld", Math.Max(1, _jointCount));
        lists.Size("partWorld", Math.Max(1, _partCount));
        _poses.Send(Material, _jointCount, _partCount);
        _corners.Send(lists);
        _chains.Send(Material);
        _cloths.Send(Material);
        _bridges.Send(Material);
        Material.Set("instanceCount", _instances.Count);
        Material.Set("weighCount", _weighs.Count);
        Material.Set("spanCount", _spans.Count);
        Material.Set("shadedSpanCount", _shaded.Count);
        Material.Set("shadedTriangles", _shadedTriangles);
        Material.Set("maskedSpanCount", _masked.Count);
        Material.Set("maskedTriangles", _maskedTriangles);
    }
}
