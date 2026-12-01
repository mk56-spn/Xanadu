using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Animator;

/// <summary>
/// Draws the on-canvas 2.5D body-angle gizmo over the chest/hips:
/// center handle, facing direction arc, front/back limb badge, and live drag readout.
/// </summary>
internal sealed class AnimatorBodyAngleOverlay(IRectCanvas canvas, Handle target)
{
    private const int ArcSegments = 16;
    private static readonly Color RingColor = new(Palette.Cyan, 0.85f);
    private static readonly Color ArcColor = new(Palette.Accent, 0.9f);
    private static readonly Color HandleFill = new(Palette.Cyan, 0.25f);
    private static readonly Color BadgeBackdrop = new(Palette.SurfaceDeep, 0.85f);

    public void Draw(Entity session, RigPackage package, RigPose pose, Transform2D[] worldBones, Transform2D placement)
    {
        if (AnimatorPreviewMode.IsOn(session) || AnimatorModes.Of(session).Rest)
            return;
        if (!AnimatorBodyGizmo.TryAnchor(package, worldBones, placement, out Vector2 center))
            return;

        AnimatorDrag drag = session.GetComponent<AnimatorDrag>();
        bool active = drag.Kind == AnimatorDragKind.BodyAngle;
        RigBodyPose body = RigBodyAngle.Extract(package, pose);

        // Facing arc around the chest showing yaw direction.
        float halfArc = MathF.PI * 0.35f;
        float facingAngle = -MathF.PI * 0.5f + body.Yaw * (MathF.PI * 0.45f);
        float radius = AnimatorBodyGizmo.ArcRadius;
        Vector2 prev = center + new Vector2(MathF.Cos(facingAngle - halfArc), MathF.Sin(facingAngle - halfArc)) * radius;
        for (int i = 1; i <= ArcSegments; i++)
        {
            float a = float.Lerp(facingAngle - halfArc, facingAngle + halfArc, i / (float)ArcSegments);
            Vector2 next = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            canvas.DrawLine(target, prev, next, active ? Colors.White : RingColor, active ? 2.5f : 1.5f);
            prev = next;
        }

        // Facing pointer needle on the arc.
        Vector2 tip = center + new Vector2(MathF.Cos(facingAngle), MathF.Sin(facingAngle)) * (radius + 6f);
        canvas.DrawLine(target, center, tip, ArcColor, active ? 2.5f : 2f);
        canvas.DrawCircle(target, tip, active ? 4.5f : 3.5f, ArcColor);

        // Center draggable dial handle.
        canvas.DrawCircle(target, center, AnimatorBodyGizmo.HandleRadius, HandleFill);
        canvas.DrawCircleOutline(target, center, AnimatorBodyGizmo.HandleRadius, active ? Colors.White : RingColor, active ? 2.5f : 1.5f, 20);

        // Front/back limb badge + live dial readout while dragging.
        string badge = MathF.Abs(body.Yaw) <= RigBodyAngle.DrawOrderDeadzone
            ? "FRONT"
            : body.Yaw > 0f ? "L FRONT →" : "← R FRONT";
        string text = active
            ? $"{badge}  YAW {body.Yaw:+0.00;-0.00;0.00}  LEAN {body.Lean:+0.00;-0.00;0.00}  TWIST {body.Twist:+0.00;-0.00;0.00}"
            : badge;
        var rect = new Rect2(center + new Vector2(-42f, radius + 8f), new Vector2(active ? 320f : 96f, 18f));
        canvas.DrawRect(target, rect, BadgeBackdrop);
        canvas.DrawTextStyledLeft(target, new Rect2(rect.Position + new Vector2(4f, 2f), rect.Size), text, active ? Colors.White : Palette.TextMuted, 11);
    }
}
