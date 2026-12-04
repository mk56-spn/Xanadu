using System.Runtime.InteropServices;

namespace Xanadu.Model.Animation;

// The rig stack's GPU types as the host sends them (Assets/Shaders/Engine/rig), laid out as the shaders read them.

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuRigBone(int Parent, int Child, Vector2 Tip);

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
    public Vector2 PlaceX, PlaceY, PlaceAt;
    public uint FirstOp, Ops;
    public Vector4 Modulate, Flash;
    public int FacingLeft, FacingRight;
    private readonly uint _pad0, _pad1;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuRigSpan
{
    public uint CopyStart, FirstCorner, Part, Instance;
    public Vector4 Modulate;
    public const uint NoChain = uint.MaxValue, LookLine = 1, LookDot = 2, LookCloth = 3, LookClothAcross = 4, LookClothDown = 5,
        LookClothDot = 6, LookBridge = 7;

    public uint MaskCorner, MaskTriangles, MaskPart, MaskBridged;
    public uint Chain, Segment, Look;
    public float Size;
    public Vector2 UvAt, UvSize;
    public float UvShift;
    public uint PlacedAt, WordsAt;
    public int Bone;
    public uint MaskAt, Pad0, Pad1, Pad2;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuRigCorner
{
    public const uint NoSkin = uint.MaxValue;

    public Vector2 Point, Art;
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
internal readonly record struct GpuRigInfluence(uint Bone, uint Attachment, float Weight, uint Weighed);

/// <summary><c>SkinWeigh</c> (weigh.slang): a grid skin to weigh at an instance's rest, when its stamp is new.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuSkinWeigh
{
    public uint FirstPoint, Columns, Rows, FirstCell;
    public uint FirstInfluence, Bones, Instance, Stamp;
    public float Blend;
    public uint Slot;
    private readonly uint _pad0, _pad1;
}

/// <summary>
/// One part a rig draws on the GPU: which, from which kept triangles, tinted how, and clipped to which part's
/// triangles; or a chain's art, on segment <see cref="Segment"/> of chain run <see cref="Chain"/>.
/// </summary>
internal readonly record struct RigGpuPart(int Instance, int Part, int FirstCorner, int Triangles, Color Modulate,
    int MaskPart, int MaskCorner, int MaskTriangles, int Chain = -1, int Segment = 0, uint Look = 0, float Size = 0f,
    bool MaskBridged = false, int Bone = -1);
