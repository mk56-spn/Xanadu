using System.Collections.Generic;

namespace Xanadu.Model.Animation;

/// <summary>Starter rig archetypes for 1-click mannequin creation.</summary>
public enum RigTemplateKind
{
    Humanoid,
    Chibi,
    Floating,
    WeaponProp,
}

/// <summary>
/// Canonical bone IDs shared by starter templates, the 2.5D body-angle driver
/// (<see cref="RigBodyAngle"/>), and pose/mirror helpers.
/// </summary>
public static class RigCanonicalBones
{
    public const string Hips = "hips";
    public const string Torso = "torso";
    public const string Head = "head";

    public const string ShoulderL = "shoulderL";
    public const string ShoulderR = "shoulderR";
    public const string ArmL = "armL";
    public const string ArmR = "armR";
    public const string HandL = "handL";
    public const string HandR = "handR";

    public const string HipL = "hipL";
    public const string HipR = "hipR";
    public const string LegL = "legL";
    public const string LegR = "legR";
    public const string FootL = "footL";
    public const string FootR = "footR";

    public const string Weapon = "weapon";
    public const string Core = "core";
    public const string Grip = "grip";
    public const string Tip = "tip";

    private static readonly HashSet<string> LeftArmBones = new(StringComparer.Ordinal)
        { ShoulderL, ArmL, HandL, "upper_arm_l", "forearm_l", "hand_l" };

    private static readonly HashSet<string> RightArmBones = new(StringComparer.Ordinal)
        { ShoulderR, ArmR, HandR, Weapon, "upper_arm_r", "forearm_r", "hand_r" };

    private static readonly HashSet<string> LeftLegBones = new(StringComparer.Ordinal)
        { HipL, LegL, FootL, "thigh_l", "shin_l", "foot_l" };

    private static readonly HashSet<string> RightLegBones = new(StringComparer.Ordinal)
        { HipR, LegR, FootR, "thigh_r", "shin_r", "foot_r" };

    /// <summary>Finds the first bone matching any of <paramref name="ids"/>, or -1.</summary>
    public static int FindAny(RigPackage package, params ReadOnlySpan<string> ids)
    {
        foreach (string id in ids)
        {
            int found = RigRig.FindBone(package, id);
            if (found >= 0)
                return found;
        }
        return -1;
    }

    /// <summary>Whether this rig has a canonical torso/shoulder setup usable by <see cref="RigBodyAngle"/>.</summary>
    public static bool SupportsBodyAngle(RigPackage package) =>
        FindAny(package, Torso, Core) >= 0 &&
        FindAny(package, ShoulderL, ArmL, "upper_arm_l") >= 0 &&
        FindAny(package, ShoulderR, ArmR, "upper_arm_r") >= 0;

    /// <summary>Whether <paramref name="boneId"/> belongs to the left arm chain.</summary>
    public static bool IsLeftArm(string boneId) => LeftArmBones.Contains(boneId);

    /// <summary>Whether <paramref name="boneId"/> belongs to the right arm chain (or weapon).</summary>
    public static bool IsRightArm(string boneId) => RightArmBones.Contains(boneId);

    /// <summary>Whether <paramref name="boneId"/> belongs to the left leg chain.</summary>
    public static bool IsLeftLeg(string boneId) => LeftLegBones.Contains(boneId);

    /// <summary>Whether <paramref name="boneId"/> belongs to the right leg chain.</summary>
    public static bool IsRightLeg(string boneId) => RightLegBones.Contains(boneId);
}
