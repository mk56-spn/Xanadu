using System.Collections.Generic;
using Friflo.Engine.ECS;

namespace Xanadu.Model.Animator;

/// <summary>Active drag gesture inside the Framed Mode Pose Strip.</summary>
public enum PoseStripDragKind
{
    None,
    Reorder,
    HoldEdge,
}

/// <summary>
/// Per-session runtime state for Framed Mode (workspace transition memory, Pose
/// Strip FPS, and card drag/hover state).
/// </summary>
public struct AnimatorFramedState : IComponent
{
    public bool Applied;
    public bool SavedIk;
    public int Fps;

    // Pose Strip interaction state
    public float ScrollX;
    public PoseStripDragKind DragKind;
    public int DragCard;
    public float DragStartX;
    public int DragStartHold;
    public int HoverCard;
    public int HoverEdgeCard;
    public int DropIndex;

    public static AnimatorFramedState Default => new()
    {
        Fps = AnimatorPoseStrip.DefaultFps,
        DragCard = -1,
        HoverCard = -1,
        HoverEdgeCard = -1,
        DropIndex = -1,
    };
}

/// <summary>UI handles belonging to Framed Mode (Pose Strip + simplified right panel).</summary>
public struct AnimatorFramedUi
{
    public Entity PoseStrip;
    public Entity PoseStripCaption;
    public Entity PoseStripFpsButton;
    public Entity PoseStripLoopButton;

    public Entity FramedPanel;
    public Entity PartTitle;
    public Entity BridgeNoneButton;
    public Entity BridgeTorsoButton;
    public Entity BridgeLimbButton;
    public Entity ClipMaskButton;
    public Entity ShaderFitButton;
    public Entity[]? SwatchButtons;
}

/// <summary>Card geometry and hit-testing for the horizontal Pose Strip.</summary>
public static class AnimatorPoseStripLayout
{
    public const float HeaderHeight = 30f;
    public const float StripPadding = 10f;
    public const float CardWidth = 108f;
    public const float CardHeight = 126f;
    public const float CardGap = 8f;
    public const float EdgeGrabWidth = 12f;

    /// <summary>Screen rect of pose card <paramref name="index"/> inside the Pose Strip panel.</summary>
    public static Rect2 CardRect(Rect2 stripArea, int index, float scrollX)
    {
        float x = stripArea.Position.X + StripPadding - scrollX + index * (CardWidth + CardGap);
        float y = stripArea.Position.Y + StripPadding + HeaderHeight + 6f;
        float h = Math.Min(CardHeight, Math.Max(64f, stripArea.Size.Y - HeaderHeight - StripPadding * 2 - 6f));
        return new Rect2(new Vector2(x, y), new Vector2(CardWidth, h));
    }

    /// <summary>Screen rect of the right-edge hold-duration drag handle on a card.</summary>
    public static Rect2 HoldEdgeRect(Rect2 card) =>
        new(new Vector2(card.End.X - EdgeGrabWidth, card.Position.Y), new Vector2(EdgeGrabWidth, card.Size.Y));

    /// <summary>Hits either a card's right edge (hold resize) or its body (select/reorder).</summary>
    public static (int Card, bool OnHoldEdge) HitTest(Rect2 stripArea, int cardCount, float scrollX, Vector2 pointer)
    {
        for (int i = 0; i < cardCount; i++)
        {
            Rect2 rect = CardRect(stripArea, i, scrollX);
            if (!rect.HasPoint(pointer))
                continue;
            return (i, HoldEdgeRect(rect).HasPoint(pointer));
        }
        return (-1, false);
    }

    /// <summary>Computes the target insertion index while dragging a card horizontally.</summary>
    public static int DropIndexAt(Rect2 stripArea, int cardCount, float scrollX, float pointerX)
    {
        if (cardCount <= 1)
            return 0;
        float rel = pointerX - (stripArea.Position.X + StripPadding - scrollX);
        int slot = (int)MathF.Floor((rel + CardGap * 0.5f) / (CardWidth + CardGap));
        return Math.Clamp(slot, 0, cardCount - 1);
    }

    /// <summary>
    /// True when <paramref name="bone"/> is an intermediate elbow/knee joint of a
    /// 2-bone IK chain (has a parent and a single leaf child, and is not torso/hips).
    /// </summary>
    public static bool IsIntermediateIkJoint(Xanadu.Model.Animation.RigPackage package, int bone)
    {
        List<Xanadu.Model.Animation.RigBone> bones = package.Skeleton.Bones;
        if (bone < 0 || bone >= bones.Count || bones[bone].Parent < 0)
            return false;
        int child = -1;
        for (int i = 0; i < bones.Count; i++)
        {
            if (bones[i].Parent != bone)
                continue;
            if (child >= 0)
                return false;
            child = i;
        }
        if (child < 0)
            return false;
        bool childHasChild = bones.Exists(b => b.Parent == child);
        return !childHasChild &&
               bones[bone].Id != Xanadu.Model.Animation.RigCanonicalBones.Torso &&
               bones[bone].Id != Xanadu.Model.Animation.RigCanonicalBones.Hips;
    }
}
