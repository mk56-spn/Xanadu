using Friflo.Engine.ECS;
using Xanadu.Model.Animation;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Model.Animator;

/// <summary>Screen-space areas and hit tests for the preview and timeline panels.</summary>
public static class AnimatorGeometry
{
    public const float BoneHitRadius = 16f;
    public const float AttachmentHitRadius = 22f;

    /// <summary>Screen rectangle of a laid-out panel entity.</summary>
    public static Rect2 PanelArea(Entity panel)
    {
        return panel.IsNull || !panel.HasComponent<Laid>() ? new Rect2() : UiLayout.Box(panel);
    }

    /// <summary>Where a bone's name is drawn beside its joint, which is also its right-click target.</summary>
    public static Rect2 BoneLabel(Vector2 joint) =>
        new(joint + new Vector2(8, -12), new Vector2(100, 20));

    /// <summary>Rough width of one character of a bone label, which is drawn at font size 12.</summary>
    private const float LabelCharWidth = 7f;

    /// <summary>
    /// The plate drawn behind a bone's name so it can be read over light art. The
    /// canvas cannot measure text, so the width comes from the name's length; the
    /// plate starts at the text's edge and never grows past the label's own box.
    /// </summary>
    public static Rect2 BoneLabelBackdrop(Rect2 label, string name) =>
        new(
            label.Position + new Vector2(1, 1),
            new Vector2(
                Math.Min(label.Size.X - 1, name.Length * LabelCharWidth + 10),
                label.Size.Y - 2));

    /// <summary>The bone whose joint or label is under the pointer, or -1; joints win.</summary>
    public static int PickBoneOrLabel(
        Transform2D[] world,
        Transform2D placement,
        Vector2 pointer)
    {
        int bone = PickNearest(world, placement, pointer, BoneHitRadius);
        if (bone >= 0)
            return bone;

        // Later bones draw on top, so they take overlapping labels.
        for (int i = world.Length - 1; i >= 0; i--)
        {
            if (BoneLabel(placement * world[i].Origin).HasPoint(pointer))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Id of the bone whose row label in the bone tree is under the pointer,
    /// or null. Collapsed rows and rows scrolled out of the clipping viewport
    /// are skipped (the GPU's <see cref="PointerIn"/> leaves out cut ones).
    /// </summary>
    public static string? TreeLabelAt(Entity tree, Vector2 pointer)
    {
        if (tree.IsNull)
            return null;

        foreach (Entity node in UiTreeControl.Nodes(tree))
        {
            if (node.Enabled && PointerIn.IsOver(UiTreeControl.Label(node), pointer))
                return node.GetComponent<UiTreeNode>().Id;
        }
        return null;
    }

    /// <summary>Screen rectangle of a bone's row label in the bone tree, if it is shown.</summary>
    public static Rect2? TreeLabel(Entity tree, string id)
    {
        Entity node = tree.IsNull ? default : UiTreeControl.FindNode(tree, id);
        if (node.IsNull || !node.Enabled)
            return null;
        return PanelArea(UiTreeControl.Label(node));
    }

    /// <summary>Skeleton space origin with the default view: the middle of the preview panel.</summary>
    public static Vector2 PreviewOrigin(Rect2 area) => area.Position + area.Size / 2;

    /// <summary>Screen point of the skeleton origin under a zoomed and panned view.</summary>
    public static Vector2 PreviewOrigin(Rect2 area, in PanZoom view) => PreviewOrigin(area) + view.Pan;

    /// <summary>
    /// Maps skeleton space to screen space for the preview's view: the skeleton origin at the panel's middle plus the
    /// pan, one unit a pixel at zoom 1 (what headless tests assume).
    /// </summary>
    public static Transform2D PreviewPlacement(Rect2 area, in PanZoom view) =>
        new(0f, new Vector2(view.Zoom, view.Zoom), 0f, PreviewOrigin(area, view));

    /// <summary>Frames a skeleton-space rectangle in the panel, centred.</summary>
    public static void FitPreview(ref PanZoom view, Rect2 bounds, Rect2 area)
    {
        Vector2 size = new(Math.Max(1f, bounds.Size.X), Math.Max(1f, bounds.Size.Y));
        view.Zoom = Math.Clamp(Math.Min(area.Size.X / size.X, area.Size.Y / size.Y), PanZoom.Least, PanZoom.Most);
        view.Pan = -bounds.GetCenter() * view.Zoom;
    }

    /// <summary>Index of the transform whose origin is nearest the pointer within the radius.</summary>
    public static int PickNearest(
        Transform2D[] world,
        Transform2D placement,
        Vector2 pointer,
        float radius)
    {
        int hit = -1;
        float best = radius;
        for (int i = 0; i < world.Length; i++)
        {
            float distance = (placement * world[i].Origin).DistanceTo(pointer);
            if (distance > best)
                continue;
            best = distance;
            hit = i;
        }
        return hit;
    }

    /// <summary>The pose shown in the preview: the rest pose in rest mode, else the runtime pose.</summary>
    public static RigPose PreviewPose(in AnimatorDocument document, in AnimatorModes modes)
    {
        if (!modes.Rest)
            return document.Runtime.Pose;

        RigPackage package = document.Package;
        return RigClothLayout.RestPose(package);
    }
}
