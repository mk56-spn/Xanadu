using Friflo.Engine.ECS;
using Xanadu.Logic.Animator.Commands;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;

namespace Xanadu.Logic.Animator;

/// <summary>
/// Handles dragging the on-canvas 2.5D body-angle gizmo:
/// horizontal = Yaw, vertical = Lean, Alt = Twist, Ctrl = Squash.
/// </summary>
public static class AnimatorBodyGizmoDrag
{
    public static bool TryBegin(
        Entity session,
        Vector2 pointer,
        Transform2D placement,
        RigPose pose,
        Transform2D[] worldBones)
    {
        if (AnimatorModes.Of(session).Rest)
            return false;

        ref AnimatorDocument document = ref session.GetComponent<AnimatorDocument>();
        if (!AnimatorBodyGizmo.HitTest(document.Package, worldBones, placement, pointer))
            return false;

        document.Runtime.SetPaused(true);
        AnimatorHistoryCommands.BeginGesture(session);
        RigBodyPose start = RigBodyAngle.Extract(document.Package, pose);
        session.GetComponent<AnimatorDrag>() = new AnimatorDrag
        {
            Kind = AnimatorDragKind.BodyAngle,
            StartPointer = pointer,
            StartValue = new Vector2(start.Yaw, start.Lean),
            StartRotation = start.Twist,
            Turned = start.Squash,
        };
        AnimatorSession.SetStatus(session, "BODY ANGLE · DRAG YAW/LEAN · ALT TWIST · CTRL SQUASH");
        return true;
    }

    public static void Drag(Entity session, Vector2 pointer, bool alt, bool ctrl)
    {
        AnimatorDrag drag = session.GetComponent<AnimatorDrag>();
        ref AnimatorDocument document = ref session.GetComponent<AnimatorDocument>();
        Vector2 delta = (pointer - drag.StartPointer) / AnimatorBodyGizmo.DragScale;

        float yaw = drag.StartValue.X;
        float lean = drag.StartValue.Y;
        float twist = drag.StartRotation;
        float squash = drag.Turned;

        if (alt)
            twist = Math.Clamp(twist + delta.X, -1f, 1f);
        else if (ctrl)
            squash = Math.Clamp(squash + delta.Y, -1f, 1f);
        else
        {
            yaw = Math.Clamp(yaw + delta.X, -1f, 1f);
            lean = Math.Clamp(lean + delta.Y, -1f, 1f);
        }

        var body = new RigBodyPose(yaw, lean, twist, squash);
        RigBodyAngle.Apply(document.Package, document.Runtime.Pose, body, autoFlipOrder: true);
    }

    public static void KeyAffected(Entity session)
    {
        RigPackage package = session.GetComponent<AnimatorDocument>().Package;
        int[] bones = RigBodyAngle.AffectedBones(package);
        if (bones.Length > 0)
            AnimatorEditing.KeyBones(session, bones);

        RigClip? clip = AnimatorSession.CurrentClip(session.GetComponent<AnimatorDocument>());
        if (clip is null)
            return;

        RigPose pose = session.GetComponent<AnimatorDocument>().Runtime.Pose;
        float time = session.GetComponent<AnimatorDocument>().Runtime.CurrentTime;
        foreach (int index in RigBodyAngle.AffectedAttachments(package))
        {
            if (index >= pose.AttachmentStates.Length || !pose.AttachmentStates[index].HasLayer)
                continue;
            RigAuthoring.SetChannel(
                clip,
                RigChannelTarget.Attachment,
                package.Attachments[index].Id,
                RigChannelProperty.Layer,
                time,
                pose.AttachmentStates[index].Layer);
        }
    }
}
