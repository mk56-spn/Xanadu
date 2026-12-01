using Xanadu.Model.Animation;

namespace Xanadu.Model.Animator;

/// <summary>
/// Screen-space geometry and hit-testing for the on-canvas 2.5D body-angle gizmo
/// drawn over the chest/hips of rigs with canonical torso/shoulder bones.
/// </summary>
public static class AnimatorBodyGizmo
{
    public const float HandleRadius = 11f;
    public const float ArcRadius = 34f;
    public const float DragScale = 120f;

    /// <summary>
    /// Computes the screen-space anchor of the body-angle gizmo (midpoint of torso and hips),
    /// returning false if the rig does not have canonical torso/shoulder bones.
    /// </summary>
    public static bool TryAnchor(
        RigPackage package,
        Transform2D[] worldBones,
        Transform2D placement,
        out Vector2 screenCenter)
    {
        screenCenter = Vector2.Zero;
        if (!RigCanonicalBones.SupportsBodyAngle(package))
            return false;

        int torso = RigCanonicalBones.FindAny(package, RigCanonicalBones.Torso, RigCanonicalBones.Core);
        int shoulderL = RigCanonicalBones.FindAny(package, RigCanonicalBones.ShoulderL, "upper_arm_l");
        int shoulderR = RigCanonicalBones.FindAny(package, RigCanonicalBones.ShoulderR, "upper_arm_r");
        if (torso < 0 || torso >= worldBones.Length)
            return false;

        Vector2 rigCenter = shoulderL >= 0 && shoulderR >= 0 &&
                            shoulderL < worldBones.Length && shoulderR < worldBones.Length
            ? ((worldBones[shoulderL].Origin + worldBones[shoulderR].Origin) * 0.5f + worldBones[torso].Origin) * 0.5f
            : worldBones[torso].Origin;
        screenCenter = placement * rigCenter;
        return true;
    }

    /// <summary>Returns true if <paramref name="pointer"/> hits the body-angle gizmo handle.</summary>
    public static bool HitTest(
        RigPackage package,
        Transform2D[] worldBones,
        Transform2D placement,
        Vector2 pointer) =>
        TryAnchor(package, worldBones, placement, out Vector2 center) &&
        pointer.DistanceTo(center) <= HandleRadius + 4f;
}
