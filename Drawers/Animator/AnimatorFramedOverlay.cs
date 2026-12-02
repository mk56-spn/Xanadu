using System.Collections.Generic;
using Xanadu.Core.Theme;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Animator;

/// <summary>
/// Framed Mode &amp; Silhouette Check visual helpers (E4 &amp; A4):
/// - Floor Line &amp; Center-of-Gravity Plumb Line from hips to floor
/// - Pose-card Onion Skin (previous card in blue, next card in red)
/// - Target-First IK handle visibility filter (hides elbows/knees unless hovered)
/// </summary>
internal static class AnimatorFramedOverlay
{
    private static readonly Color FloorLineColor = new(Palette.TextDim, 0.45f);
    private static readonly Color FloorLineDark = new(Colors.Black, 0.30f);
    private static readonly Color PlumbLineColor = new(Palette.Cyan, 0.50f);
    private static readonly Color PlumbLineDark = new(Colors.Black, 0.35f);
    private static readonly Color OnionPrev = new(Palette.Info, 0.24f);
    private static readonly Color OnionNext = new(Palette.Rose, 0.24f);

    /// <summary>
    /// Returns true if a bone's handle should be hidden: always in Silhouette
    /// Check, and for intermediate elbow/knee joints in Framed Mode with IK on
    /// unless hovered or selected (Target-First IK).
    /// </summary>
    public static bool ShouldHideHandle(
        RigPackage package,
        int bone,
        AnimatorModes modes,
        AnimatorSelection selection,
        AnimatorHover hover)
    {
        if (modes.Silhouette)
            return true;
        if (!modes.Framed || !modes.Ik || modes.Rest)
            return false;
        if (bone == hover.Bone || selection.IsBoneSelected(bone))
            return false;
        return AnimatorPoseStripLayout.IsIntermediateIkJoint(package, bone);
    }

    /// <summary>Draws the horizontal floor line and vertical center-of-gravity plumb line from hips to floor.</summary>
    public static void DrawFloorAndPlumb(
        IRectCanvas canvas,
        Handle target,
        RigPackage package,
        Transform2D[] world,
        Transform2D placement,
        Rect2 area,
        bool silhouette)
    {
        if (world.Length == 0)
            return;

        float floorRigY = FloorRigY(package);
        float floorScreenY = (placement * new Vector2(0f, floorRigY)).Y;
        Color floorColor = silhouette ? FloorLineDark : FloorLineColor;
        Color plumbColor = silhouette ? PlumbLineDark : PlumbLineColor;

        // Horizontal floor line with subtle ground ticks.
        canvas.DrawLine(target,
            new Vector2(area.Position.X, floorScreenY),
            new Vector2(area.End.X, floorScreenY),
            floorColor, 1.5f);

        float originX = (placement * new Vector2(0f, floorRigY)).X;
        for (int t = -3; t <= 3; t++)
        {
            float tx = originX + t * 60f;
            if (tx < area.Position.X || tx > area.End.X)
                continue;
            canvas.DrawLine(target,
                new Vector2(tx, floorScreenY),
                new Vector2(tx - 6f, floorScreenY + 7f),
                floorColor, 1f);
        }

        // Center-of-Gravity plumb line dropped vertically from hips (or root bone 0) to the floor.
        int hips = RigCanonicalBones.FindAny(package, RigCanonicalBones.Hips, RigCanonicalBones.Core);
        if (hips < 0)
            hips = 0;
        if (hips >= world.Length)
            return;

        Vector2 hipsScreen = placement * world[hips].Origin;
        Vector2 footPoint = new(hipsScreen.X, floorScreenY);
        canvas.DrawLine(target, hipsScreen, footPoint, plumbColor, 1.25f);
        canvas.DrawCircleOutline(target, footPoint, 5f, plumbColor, 1.5f, 12);
        canvas.DrawLine(target, footPoint + new Vector2(-8f, 0f), footPoint + new Vector2(8f, 0f), plumbColor, 1.25f);
    }

    /// <summary>
    /// Framed Mode simplified onion skin: draws the previous pose card in faint
    /// blue and the next pose card in faint red as clean silhouettes.
    /// </summary>
    public static void DrawFramedOnion(
        IRectCanvas canvas,
        Handle target,
        AnimatorArt visuals,
        RigPackage package,
        RigClip clip,
        float currentTime,
        int fps,
        Transform2D placement)
    {
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, fps);
        int active = AnimatorPoseStrip.ActiveCardIndex(cards, currentTime);
        if (active > 0)
        {
            RigPose prev = RigSampler.Sample(package, clip, cards[active - 1].Time);
            visuals.DrawSilhouetteGhost(canvas, target, package, prev, placement, OnionPrev);
        }
        if (active + 1 < cards.Count)
        {
            RigPose next = RigSampler.Sample(package, clip, cards[active + 1].Time);
            visuals.DrawSilhouetteGhost(canvas, target, package, next, placement, OnionNext);
        }
    }

    /// <summary>Rig-space Y of the floor: lowest rest-pose foot, or 0 if no feet exist.</summary>
    public static float FloorRigY(RigPackage package)
    {
        Transform2D[] rest = RigRig.WorldBones(package, RigPose.For(package));
        int footL = RigCanonicalBones.FindAny(package, RigCanonicalBones.FootL, "foot_l");
        int footR = RigCanonicalBones.FindAny(package, RigCanonicalBones.FootR, "foot_r");
        if (footL >= 0 && footR >= 0 && footL < rest.Length && footR < rest.Length)
            return MathF.Max(rest[footL].Origin.Y, rest[footR].Origin.Y);
        if (footL >= 0 && footL < rest.Length)
            return rest[footL].Origin.Y;
        if (footR >= 0 && footR < rest.Length)
            return rest[footR].Origin.Y;
        return 0f;
    }
}
