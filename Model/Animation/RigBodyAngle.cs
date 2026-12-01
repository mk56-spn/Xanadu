using System.Collections.Generic;

namespace Xanadu.Model.Animation;

/// <summary>
/// High-level 2.5D body-angling controls in normalized <c>-1..+1</c> ranges.
/// Positive <see cref="Yaw"/> turns the body right (left side closer to the viewer).
/// </summary>
public readonly record struct RigBodyPose(float Yaw = 0f, float Lean = 0f, float Twist = 0f, float Squash = 0f)
{
    public static RigBodyPose Neutral => default;

    public RigBodyPose Clamped() => new(
        Math.Clamp(Yaw, -1f, 1f),
        Math.Clamp(Lean, -1f, 1f),
        Math.Clamp(Twist, -1f, 1f),
        Math.Clamp(Squash, -1f, 1f));
}

/// <summary>
/// Translates high-level <see cref="RigBodyPose"/> dials (<c>Yaw</c>, <c>Lean</c>,
/// <c>Twist</c>, <c>Squash</c>) into canonical bone transforms, 2.5D joint depths,
/// and automatic front/back limb draw-order layers.
/// </summary>
public static class RigBodyAngle
{
    /// <summary>Maximum horizontal body turn angle at |Yaw| = 1 (75 degrees).</summary>
    public const float MaxYawRadians = 75f * MathF.PI / 180f;

    /// <summary>Maximum spine lean tilt at |Lean| = 1 (30 degrees).</summary>
    public const float MaxLeanRadians = 30f * MathF.PI / 180f;

    /// <summary>Share of normalized yaw added/subtracted to shoulders vs hips at |Twist| = 1.</summary>
    public const float TwistShare = 0.5f;

    /// <summary>Maximum vertical squash/stretch ratio delta at |Squash| = 1.</summary>
    public const float MaxSquashAmount = 0.25f;

    /// <summary>Minimum yaw magnitude before auto-flipping front/back limb layers.</summary>
    public const float DrawOrderDeadzone = 0.05f;

    public const int FrontArmLayer = 3;
    public const int BackArmLayer = -3;
    public const int FrontLegLayer = 1;
    public const int BackLegLayer = -2;

    /// <summary>
    /// Applies <paramref name="body"/> onto <paramref name="pose"/> for any canonical
    /// bones present in <paramref name="package"/>.
    /// </summary>
    public static void Apply(RigPackage package, RigPose pose, RigBodyPose body, bool autoFlipOrder = true)
    {
        RigBodyPose clamped = body.Clamped();
        float shoulderYaw = Math.Clamp(clamped.Yaw + clamped.Twist * TwistShare, -1f, 1f);
        float hipYaw = Math.Clamp(clamped.Yaw - clamped.Twist * TwistShare, -1f, 1f);

        int hips = RigCanonicalBones.FindAny(package, RigCanonicalBones.Hips, RigCanonicalBones.Core, "root");
        int torso = RigCanonicalBones.FindAny(package, RigCanonicalBones.Torso);
        int head = RigCanonicalBones.FindAny(package, RigCanonicalBones.Head);

        // Squash / stretch: volume-preserving scale on hips/torso, lowering hips to stay grounded.
        float scaleY = 1f - clamped.Squash * MaxSquashAmount;
        float scaleX = 1f / MathF.Max(scaleY, 0.25f);
        if (hips >= 0 && hips < pose.Bones.Length)
        {
            RigBone bone = package.Skeleton.Bones[hips];
            pose.Bones[hips].Scale = new Vector2(bone.Rest.Scale.X * scaleX, bone.Rest.Scale.Y * scaleY);
            float drop = clamped.Squash * 16f;
            pose.Bones[hips].Translation = bone.Rest.Origin + new Vector2(clamped.Lean * 8f, drop);
        }

        // Lean: tilts the torso and counter-tilts the head slightly so the gaze stays level.
        float leanAngle = clamped.Lean * MaxLeanRadians;
        if (torso >= 0 && torso < pose.Bones.Length)
        {
            RigBone bone = package.Skeleton.Bones[torso];
            pose.Bones[torso].Rotation = bone.Rest.Rotation + leanAngle;
        }
        if (head >= 0 && head < pose.Bones.Length)
        {
            RigBone bone = package.Skeleton.Bones[head];
            pose.Bones[head].Rotation = bone.Rest.Rotation - leanAngle * 0.45f;
        }

        // Yaw + Twist on shoulders and hips: horizontal cosine compression + opposite depth.
        int shoulderL = RigCanonicalBones.FindAny(package, RigCanonicalBones.ShoulderL, "upper_arm_l");
        int shoulderR = RigCanonicalBones.FindAny(package, RigCanonicalBones.ShoulderR, "upper_arm_r");
        ApplyPairedYaw(package, pose, shoulderL, shoulderR, shoulderYaw,
            [RigCanonicalBones.ArmL, RigCanonicalBones.HandL, "forearm_l", "hand_l"],
            [RigCanonicalBones.ArmR, RigCanonicalBones.HandR, RigCanonicalBones.Weapon, "forearm_r", "hand_r"]);

        int hipL = RigCanonicalBones.FindAny(package, RigCanonicalBones.HipL, "thigh_l");
        int hipR = RigCanonicalBones.FindAny(package, RigCanonicalBones.HipR, "thigh_r");
        ApplyPairedYaw(package, pose, hipL, hipR, hipYaw,
            [RigCanonicalBones.LegL, RigCanonicalBones.FootL, "shin_l", "foot_l"],
            [RigCanonicalBones.LegR, RigCanonicalBones.FootR, "shin_r", "foot_r"]);

        if (autoFlipOrder)
            ApplyDrawOrder(package, pose, shoulderYaw, hipYaw);
    }

    /// <summary>
    /// Automatically flips left/right limb attachment draw-order layers when yaw
    /// crosses zero so the near limb draws in front of the torso and the far limb behind.
    /// </summary>
    public static void ApplyDrawOrder(RigPackage package, RigPose pose, float shoulderYaw, float hipYaw)
    {
        bool flipArms = MathF.Abs(shoulderYaw) > DrawOrderDeadzone;
        bool flipLegs = MathF.Abs(hipYaw) > DrawOrderDeadzone;
        bool leftArmFront = shoulderYaw > 0f;
        bool leftLegFront = hipYaw > 0f;

        for (int i = 0; i < package.Attachments.Count && i < pose.AttachmentStates.Length; i++)
        {
            string boneId = package.Attachments[i].BoneId;
            if (flipArms && RigCanonicalBones.IsLeftArm(boneId))
            {
                pose.AttachmentStates[i].HasLayer = true;
                pose.AttachmentStates[i].Layer = leftArmFront ? FrontArmLayer : BackArmLayer;
            }
            else if (flipArms && RigCanonicalBones.IsRightArm(boneId))
            {
                pose.AttachmentStates[i].HasLayer = true;
                pose.AttachmentStates[i].Layer = leftArmFront ? BackArmLayer : FrontArmLayer;
            }
            else if (flipLegs && RigCanonicalBones.IsLeftLeg(boneId))
            {
                pose.AttachmentStates[i].HasLayer = true;
                pose.AttachmentStates[i].Layer = leftLegFront ? FrontLegLayer : BackLegLayer;
            }
            else if (flipLegs && RigCanonicalBones.IsRightLeg(boneId))
            {
                pose.AttachmentStates[i].HasLayer = true;
                pose.AttachmentStates[i].Layer = leftLegFront ? BackLegLayer : FrontLegLayer;
            }
        }
    }

    /// <summary>Infers the current <see cref="RigBodyPose"/> from canonical bones in <paramref name="pose"/>.</summary>
    public static RigBodyPose Extract(RigPackage package, RigPose pose)
    {
        float shoulderYaw = ExtractPairedYaw(package, pose,
            RigCanonicalBones.FindAny(package, RigCanonicalBones.ShoulderL, "upper_arm_l"),
            RigCanonicalBones.FindAny(package, RigCanonicalBones.ShoulderR, "upper_arm_r"));
        float hipYaw = ExtractPairedYaw(package, pose,
            RigCanonicalBones.FindAny(package, RigCanonicalBones.HipL, "thigh_l"),
            RigCanonicalBones.FindAny(package, RigCanonicalBones.HipR, "thigh_r"));

        bool hasHips = RigCanonicalBones.FindAny(package, RigCanonicalBones.HipL, "thigh_l") >= 0 &&
                       RigCanonicalBones.FindAny(package, RigCanonicalBones.HipR, "thigh_r") >= 0;
        float yaw = hasHips ? (shoulderYaw + hipYaw) * 0.5f : shoulderYaw;
        float twist = hasHips ? Math.Clamp((shoulderYaw - hipYaw) / (2f * TwistShare), -1f, 1f) : 0f;

        float lean = 0f;
        int torso = RigCanonicalBones.FindAny(package, RigCanonicalBones.Torso);
        if (torso >= 0 && torso < pose.Bones.Length)
        {
            float delta = pose.Bones[torso].Rotation - package.Skeleton.Bones[torso].Rest.Rotation;
            lean = Math.Clamp(delta / MaxLeanRadians, -1f, 1f);
        }

        float squash = 0f;
        int hips = RigCanonicalBones.FindAny(package, RigCanonicalBones.Hips, RigCanonicalBones.Core, "root");
        if (hips >= 0 && hips < pose.Bones.Length)
        {
            float restY = MathF.Max(MathF.Abs(package.Skeleton.Bones[hips].Rest.Scale.Y), 1e-4f);
            float ratio = pose.Bones[hips].Scale.Y / restY;
            squash = Math.Clamp((1f - ratio) / MaxSquashAmount, -1f, 1f);
        }

        return new RigBodyPose(yaw, lean, twist, squash).Clamped();
    }

    /// <summary>Indices of all canonical bones modified by <see cref="Apply"/>.</summary>
    public static int[] AffectedBones(RigPackage package)
    {
        var result = new List<int>(16);
        string[] ids =
        [
            RigCanonicalBones.Hips, RigCanonicalBones.Core, "root",
            RigCanonicalBones.Torso, RigCanonicalBones.Head,
            RigCanonicalBones.ShoulderL, RigCanonicalBones.ShoulderR,
            RigCanonicalBones.ArmL, RigCanonicalBones.ArmR,
            RigCanonicalBones.HandL, RigCanonicalBones.HandR, RigCanonicalBones.Weapon,
            RigCanonicalBones.HipL, RigCanonicalBones.HipR,
            RigCanonicalBones.LegL, RigCanonicalBones.LegR,
            RigCanonicalBones.FootL, RigCanonicalBones.FootR,
            "upper_arm_l", "upper_arm_r", "forearm_l", "forearm_r", "hand_l", "hand_r",
            "thigh_l", "thigh_r", "shin_l", "shin_r", "foot_l", "foot_r",
        ];
        foreach (string id in ids)
        {
            int index = RigRig.FindBone(package, id);
            if (index >= 0 && !result.Contains(index))
                result.Add(index);
        }
        return [.. result];
    }

    /// <summary>Indices of limb attachments whose layer may be auto-flipped by <see cref="ApplyDrawOrder"/>.</summary>
    public static int[] AffectedAttachments(RigPackage package)
    {
        var result = new List<int>();
        for (int i = 0; i < package.Attachments.Count; i++)
        {
            string boneId = package.Attachments[i].BoneId;
            if (RigCanonicalBones.IsLeftArm(boneId) || RigCanonicalBones.IsRightArm(boneId) ||
                RigCanonicalBones.IsLeftLeg(boneId) || RigCanonicalBones.IsRightLeg(boneId))
            {
                result.Add(i);
            }
        }
        return [.. result];
    }

    private static void ApplyPairedYaw(
        RigPackage package,
        RigPose pose,
        int left,
        int right,
        float yaw,
        ReadOnlySpan<string> leftChildren,
        ReadOnlySpan<string> rightChildren)
    {
        if (left < 0 || right < 0 || left >= pose.Bones.Length || right >= pose.Bones.Length)
            return;

        RigBone leftBone = package.Skeleton.Bones[left];
        RigBone rightBone = package.Skeleton.Bones[right];
        float radius = (MathF.Abs(leftBone.Rest.Origin.X) + MathF.Abs(rightBone.Rest.Origin.X)) * 0.5f;
        if (radius < 1e-3f)
            radius = 20f;

        float angle = yaw * MaxYawRadians;
        float cos = MathF.Cos(angle);
        float depth = MathF.Sin(angle) * radius;

        pose.Bones[left].Translation = new Vector2(leftBone.Rest.Origin.X * cos, leftBone.Rest.Origin.Y);
        pose.Bones[right].Translation = new Vector2(rightBone.Rest.Origin.X * cos, rightBone.Rest.Origin.Y);
        pose.Bones[left].Depth = depth;
        pose.Bones[right].Depth = -depth;

        // Propagate receding/advancing depth softly down each limb so RigRig.Foreshorten
        // shortens segments cleanly and depth_shade separates front vs back limbs.
        ApplyChildDepths(package, pose, leftChildren, depth);
        ApplyChildDepths(package, pose, rightChildren, -depth);
    }

    private static void ApplyChildDepths(RigPackage package, RigPose pose, ReadOnlySpan<string> childIds, float baseDepth)
    {
        float factor = 0.65f;
        foreach (string id in childIds)
        {
            int index = RigRig.FindBone(package, id);
            if (index < 0 || index >= pose.Bones.Length)
                continue;
            pose.Bones[index].Depth = baseDepth * factor;
            factor *= 0.65f;
        }
    }

    private static float ExtractPairedYaw(RigPackage package, RigPose pose, int left, int right)
    {
        if (left < 0 || right < 0 || left >= pose.Bones.Length || right >= pose.Bones.Length)
            return 0f;

        float radius = (MathF.Abs(package.Skeleton.Bones[left].Rest.Origin.X) +
                        MathF.Abs(package.Skeleton.Bones[right].Rest.Origin.X)) * 0.5f;
        if (radius < 1e-3f)
            radius = 20f;

        float avgDepth = (pose.Bones[left].Depth - pose.Bones[right].Depth) * 0.5f;
        float sin = Math.Clamp(avgDepth / radius, -1f, 1f);
        float angle = MathF.Asin(sin);
        return Math.Clamp(angle / MaxYawRadians, -1f, 1f);
    }
}
