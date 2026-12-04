using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// Rig-aware shader uniforms supplied automatically by <see cref="XifDrawer"/>
/// for every part, chain, and cloth drawn. All names carry the <c>xif_</c> prefix
/// so the shader inspector filters them out of manual editing.
/// </summary>
public readonly record struct XifRigContext(
    float Depth,
    float Facing,
    float BoneAngle,
    Vector2 Speed,
    float Time)
{
    /// <summary>Rig depth units that map to ±1 in <c>xif_depth</c>.</summary>
    public const float DepthReference = 50f;

    public const string DepthName = "xif_depth";
    public const string FacingName = "xif_facing";
    public const string BoneAngleName = "xif_bone_angle";
    public const string SpeedName = "xif_speed";
    public const string TimeName = "xif_time";

    /// <summary>
    /// Computes the rig shader context for attachment <paramref name="index"/>. With no world <paramref name="bones"/>
    /// (a part the rig stack poses, which hands its shader the bone's angle itself) the angle is left at 0.
    /// </summary>
    public static XifRigContext OfAttachment(
        RigPackage package,
        RigPose pose,
        Transform2D[]? bones,
        Transform2D[]? attachments,
        int index,
        Vector2 speed = default,
        float time = 0f)
    {
        RigAttachment part = package.Attachments[index];
        int bone = RigRig.FindBone(package, part.BoneId);

        float rawDepth = bone >= 0 && bone < pose.Bones.Length ? pose.Bones[bone].Depth : 0f;
        float depth = Math.Clamp(rawDepth / DepthReference, -1f, 1f);

        float angle = 0f;
        if (bones is not null && attachments is not null)
        {
            Transform2D world = bone >= 0 && bone < bones.Length
                ? bones[bone]
                : index < attachments.Length ? attachments[index] : Transform2D.Identity;
            angle = MathF.Atan2(world.X.Y, world.X.X);
        }

        float facing = FacingOf(package, pose);
        return new XifRigContext(depth, facing, angle, speed, time);
    }

    /// <summary>The rig shader context for a chain or cloth hanging from <paramref name="boneId"/>; the rig stack hands it the bone's angle.</summary>
    public static XifRigContext OfBone(RigPackage package, RigPose pose, string boneId, float time = 0f)
    {
        int bone = RigRig.FindBone(package, boneId);
        float rawDepth = bone >= 0 && bone < pose.Bones.Length ? pose.Bones[bone].Depth : 0f;
        return new XifRigContext(Math.Clamp(rawDepth / DepthReference, -1f, 1f), FacingOf(package, pose), 0f, Vector2.Zero, time);
    }

    /// <summary>
    /// Derives a normalized facing value in <c>-1..+1</c> from the rig's pose:
    /// if canonical shoulders (<c>shoulderL</c>/<c>shoulderR</c>) or arms (<c>armL</c>/<c>armR</c>)
    /// have depth separation, uses their depth delta; otherwise uses the root bone's horizontal flip (its pose is
    /// its place in rig space).
    /// </summary>
    public static float FacingOf(RigPackage package, RigPose pose)
    {
        int left = FindFirst(package, "shoulderL", "armL");
        int right = FindFirst(package, "shoulderR", "armR");
        if (left >= 0 && right >= 0 && left < pose.Bones.Length && right < pose.Bones.Length)
        {
            float delta = pose.Bones[left].Depth - pose.Bones[right].Depth;
            if (MathF.Abs(delta) > 1e-3f)
                return Math.Clamp(delta / DepthReference, -1f, 1f);
        }

        if (pose.Bones.Length > 0 && pose.Bones[0].ToTransform().X.X < 0f)
            return -1f;
        return 0f;
    }

    /// <summary>Pushes all <c>xif_*</c> rig uniforms onto the active shader run.</summary>
    public static void Apply(IRectCanvas canvas, in XifRigContext context)
    {
        canvas.SetShaderValue(DepthName, new Vector4(context.Depth, 0f, 0f, 0f), 1);
        canvas.SetShaderValue(FacingName, new Vector4(context.Facing, 0f, 0f, 0f), 1);
        canvas.SetShaderValue(BoneAngleName, new Vector4(context.BoneAngle, 0f, 0f, 0f), 1);
        canvas.SetShaderValue(SpeedName, new Vector4(context.Speed.X, context.Speed.Y, 0f, 0f), 2);
        canvas.SetShaderValue(TimeName, new Vector4(context.Time, 0f, 0f, 0f), 1);
    }

    private static int FindFirst(RigPackage package, string a, string b)
    {
        int index = RigRig.FindBone(package, a);
        return index >= 0 ? index : RigRig.FindBone(package, b);
    }
}
