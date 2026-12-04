using Xanadu.Core.Items;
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

    private static int _nextId;

    private readonly List<GpuRigBone> _bones = [];
    private readonly List<GpuRigPart> _parts = [];
    private readonly List<GpuRigJoint> _joints = [];
    private readonly List<GpuRigJoint> _partPoses = [];
    private readonly List<GpuRigInstance> _instances = [];
    private readonly List<GpuRigSpan> _spans = [];
    private readonly List<GpuRigCorner> _corners = [];
    private readonly List<GpuRigPlace> _restBones = [];
    private readonly List<GpuRigPlace> _restParts = [];
    private readonly List<GpuRigSkinPoint> _skinPoints = [];
    private readonly List<GpuRigInfluence> _influences = [];
    private readonly XifRigChains _chains = new();
    private ConditionalWeakTable<ArtMesh, Kept> _kept = [];
    private ConditionalWeakTable<float[][], Kept> _skins = [];
    private bool _cornersChanged;
    private long _frame = -1;

    /// <summary>The rig's copies (triangles) handed out this frame: the next range starts here.</summary>
    private int _copies;

    /// <summary>The material the rig stack runs as, this drawer's own.</summary>
    public CanvasMaterial Material { get; } =
        new(StackPath, instance: $"rig#{System.Threading.Interlocked.Increment(ref _nextId)}");

    /// <summary>Drops every part's triangles kept, after art was edited in place.</summary>
    public void Forget()
    {
        _kept = [];
        _skins = [];
        _corners.Clear();
        _skinPoints.Clear();
        _influences.Clear();
        _cornersChanged = true;
    }

    /// <summary>The rig instance being drawn: the one <see cref="Begin"/> added last.</summary>
    private int _instance;

    /// <summary>The art each part that others clip to was drawn with in this rig, by part.</summary>
    private readonly Dictionary<int, ArtMesh> _shown = [];

    /// <summary>Adds one rig drawn this frame, posed by <paramref name="pose"/> and placed by <paramref name="placement"/>; the parts that follow are its.</summary>
    public void Begin(RigPackage package, RigPose pose, Transform2D placement, XifTint tint)
    {
        _shown.Clear();
        long frame = CanvasServer.Current.Frame;
        if (frame != _frame || _instances.Count >= MostInstances)
        {
            _frame = frame;
            _bones.Clear();
            _parts.Clear();
            _joints.Clear();
            _partPoses.Clear();
            _instances.Clear();
            _spans.Clear();
            _restBones.Clear();
            _restParts.Clear();
            _chains.Clear();
            _copies = 0;
        }

        int firstJoint = _joints.Count, firstPart = _partPoses.Count;
        List<RigBone> skeleton = package.Skeleton.Bones;
        for (int b = 0; b < skeleton.Count; b++)
        {
            _bones.Add(new GpuRigBone(skeleton[b].Parent, skeleton.FindIndex(candidate => candidate.Parent == b)));
            _joints.Add(GpuRigJoint.Of(b < pose.Bones.Length ? pose.Bones[b] : RigTransform.Identity));
            _restBones.Add(GpuRigPlace.Identity);
        }
        for (int p = 0; p < package.Attachments.Count; p++)
        {
            RigAttachment part = package.Attachments[p];
            _parts.Add(new GpuRigPart(RigRig.FindBone(package, part.BoneId), package.AttachmentParents[p]));
            _partPoses.Add(GpuRigJoint.Of(p < pose.Attachments.Length ? pose.Attachments[p] : RigTransform.From(part.Transform)));
            _restParts.Add(GpuRigPlace.Identity);
        }

        _instances.Add(new GpuRigInstance
        {
            FirstJoint = (uint)firstJoint, FirstPart = (uint)firstPart,
            BoneCount = (uint)skeleton.Count, PartCount = (uint)package.Attachments.Count,
            PlaceX = placement.X, PlaceY = placement.Y, PlaceAt = placement.Origin,
            Modulate = Of(tint.Modulate), Flash = new Vector4(tint.Flash.R, tint.Flash.G, tint.Flash.B, tint.FlashAmount),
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
    public RigGpuPart? Skin(int part, IReadOnlyList<int> bones, float[][] weights, Vector2[] restPoints, int[] triangles,
        Color[] colours, Color modulate)
    {
        if (triangles.Length < 3)
            return null;
        if (!_skins.TryGetValue(weights, out Kept? kept))
        {
            int firstPoint = _skinPoints.Count;
            for (int p = 0; p < restPoints.Length; p++)
            {
                int first = _influences.Count;
                for (int b = 0; b < bones.Count && b < weights[p].Length; b++)
                {
                    if (weights[p][b] > 0f)
                        _influences.Add(new GpuRigInfluence((uint)bones[b], b == 0 ? 1u : 0u, weights[p][b], 0f));
                }
                _skinPoints.Add(new GpuRigSkinPoint(restPoints[p], (uint)first, (uint)(_influences.Count - first)));
            }
            kept = new Kept(_corners.Count, triangles.Length / 3);
            for (int k = 0; k < kept.Triangles * 3; k++)
            {
                Color c = colours[triangles[k]];
                _corners.Add(new GpuRigCorner
                {
                    Colour = new Vector4(c.R, c.G, c.B, c.A), Skin = (uint)(firstPoint + triangles[k]),
                });
            }
            _skins.Add(weights, kept);
            _cornersChanged = true;
        }
        return new RigGpuPart(_instance, part, kept.First, kept.Triangles, modulate, -1, 0, 0);
    }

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
        Kept kept = KeptOf(art);
        int run = _chains.Run(package, simulation, chain, _instance, artAt, artSize);
        return new RigGpuPart(_instance, 0, kept.First, kept.Triangles, Colors.White, -1, 0, 0, run, segment);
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
        Kept piece = KeptOf(XifRigChains.Line), round = KeptOf(XifRigChains.Dot);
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
        int mask = part.Node.Get<XifClipMask>() is { Enabled: true } clip ? XifDrawerBridge.ResolveMaskTarget(package, index, clip) : -1;
        ArtMesh? shape = mask >= 0 && _shown.TryGetValue(mask, out ArtMesh? found) ? found : null;
        return Part(_instance, index, mesh, modulate, shape, shape is null ? -1 : mask);
    }

    /// <summary>
    /// Part <paramref name="part"/> of <paramref name="instance"/> drawn as <paramref name="mesh"/>, tinted by
    /// <paramref name="modulate"/>, and shown only inside part <paramref name="maskPart"/>'s <paramref name="mask"/>
    /// when given; null when it has no triangles.
    /// </summary>
    private RigGpuPart? Part(int instance, int part, ArtMesh mesh, Color modulate, ArtMesh? mask, int maskPart)
    {
        if (mesh.Triangles.Length < 3)
            return null;
        Kept kept = KeptOf(mesh);
        Kept? clip = mask is not null && maskPart >= 0 && mask.Triangles.Length >= 3 ? KeptOf(mask) : null;
        return new RigGpuPart(instance, part, kept.First, kept.Triangles, modulate, maskPart, clip?.First ?? 0, clip?.Triangles ?? 0);
    }

    /// <summary>Where a mesh's triangles sit in the corners kept on the GPU, added the first time it is asked for.</summary>
    private Kept KeptOf(ArtMesh mesh)
    {
        if (!_kept.TryGetValue(mesh, out Kept? kept))
        {
            kept = new Kept(_corners.Count, mesh.Triangles.Length / 3);
            for (int k = 0; k < kept.Triangles * 3; k++)
            {
                int index = mesh.Triangles[k];
                Color c = mesh.Colors[index];
                _corners.Add(new GpuRigCorner
                {
                    Point = mesh.Points[index], Colour = new Vector4(c.R, c.G, c.B, c.A), Curve = mesh.CurveAt(k),
                    Skin = GpuRigCorner.NoSkin,
                });
            }
            _kept.Add(mesh, kept);
            _cornersChanged = true;
        }
        return kept;
    }

    /// <summary>Draws <paramref name="parts"/> in order onto <paramref name="target"/>, one range of the rig's copies.</summary>
    public void Draw(IRectCanvas canvas, Handle target, ReadOnlySpan<RigGpuPart> parts)
    {
        if (parts.IsEmpty)
            return;
        int first = _copies, at = first;
        foreach (RigGpuPart part in parts)
        {
            _spans.Add(new GpuRigSpan
            {
                CopyStart = (uint)at, FirstCorner = (uint)part.FirstCorner, Part = (uint)part.Part,
                Instance = (uint)part.Instance, Modulate = Of(part.Modulate),
                MaskCorner = (uint)part.MaskCorner, MaskTriangles = (uint)part.MaskTriangles, MaskPart = (uint)Math.Max(part.MaskPart, 0),
                Chain = part.Chain < 0 ? GpuRigSpan.NoChain : (uint)part.Chain, Segment = (uint)part.Segment,
                Look = part.Look, Size = part.Size,
            });
            at += part.Triangles;
        }
        _copies = at;
        Send();
        Material.Set("copyCount", at);
        canvas.SelectMaterial(Material);
        canvas.DrawGraph(target, (uint)first, (uint)(at - first));
        canvas.SelectMaterial(null);
    }

    private void Send()
    {
        HostLists lists = Material.Lists;
        Send(lists, "bones", _bones);
        Send(lists, "parts", _parts);
        Send(lists, "joints", _joints);
        Send(lists, "partPoses", _partPoses);
        Send(lists, "instances", _instances);
        Send(lists, "spans", _spans);
        Send(lists, "restBones", _restBones);
        Send(lists, "restParts", _restParts);
        lists.Size("boneWorld", Math.Max(1, _joints.Count));
        lists.Size("partWorld", Math.Max(1, _partPoses.Count));
        if (_cornersChanged)
        {
            Send(lists, "corners", _corners);
            Send(lists, "skinPoints", _skinPoints);
            Send(lists, "influences", _influences);
            _cornersChanged = false;
        }
        _chains.Send(Material);
        Material.Set("instanceCount", _instances.Count);
        Material.Set("spanCount", _spans.Count);
    }

    private static void Send<T>(HostLists lists, string name, List<T> items) where T : unmanaged
    {
        lists.Size(name, Math.Max(1, items.Count));
        lists.Set<T>(name, CollectionsMarshal.AsSpan(items));
    }

    private static Vector4 Of(Color c) => new(c.R, c.G, c.B, c.A);

    /// <summary>Where a mesh's triangles sit in <see cref="_corners"/>.</summary>
    private sealed record Kept(int First, int Triangles);
}

/// <summary>
/// One part a rig draws on the GPU: which, from which kept triangles, tinted how, and clipped to which part's
/// triangles; or a chain's art, on segment <see cref="Segment"/> of chain run <see cref="Chain"/>.
/// </summary>
internal readonly record struct RigGpuPart(int Instance, int Part, int FirstCorner, int Triangles, Color Modulate,
    int MaskPart, int MaskCorner, int MaskTriangles, int Chain = -1, int Segment = 0, uint Look = 0, float Size = 0f);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigBone(int Parent, int Child);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigPart(int Bone, int Parent);

/// <summary><c>RigJoint</c>: a <see cref="RigTransform"/> as six floats.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigJoint(float X, float Y, float Rotation, float ScaleX, float ScaleY, float Depth)
{
    public static GpuRigJoint Of(RigTransform t) =>
        new(t.Translation.X, t.Translation.Y, t.Rotation, t.Scale.X, t.Scale.Y, t.Depth);
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuRigInstance
{
    public uint FirstJoint, FirstPart, BoneCount, PartCount;
    public Vector2 PlaceX, PlaceY, PlaceAt, Pad;
    public Vector4 Modulate, Flash;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuRigSpan
{
    public uint CopyStart, FirstCorner, Part, Instance;
    public Vector4 Modulate;
    public const uint NoChain = uint.MaxValue, LookLine = 1, LookDot = 2;

    public uint MaskCorner, MaskTriangles, MaskPart, Pad;
    public uint Chain, Segment, Look;
    public float Size;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuRigCorner
{
    public const uint NoSkin = uint.MaxValue;

    public Vector2 Point, Pad;
    public Vector4 Colour;
    public uint Curve, Skin, Pad1, Pad2;
}

/// <summary><c>RigPlace</c>: a <see cref="Transform2D"/>'s columns.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigPlace(Vector2 X, Vector2 Y, Vector2 At)
{
    public static GpuRigPlace Identity => new(Vector2.UnitX, Vector2.UnitY, Vector2.Zero);

    public static GpuRigPlace Of(Transform2D t) => new(t.X, t.Y, t.Origin);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigSkinPoint(Vector2 Rest, uint First, uint Count);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigInfluence(uint Bone, uint Attachment, float Weight, float Pad);
