using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Model.Animator.Intents;

namespace Xanadu.Logic.Animator.Commands;

/// <summary>
/// Pose-strip, body-angle, and A4 (1-click bend flip + foot plant) commands for Framed Mode.
/// Part/shape/shader commands live in <see cref="AnimatorFramedPartCommands"/>.
/// </summary>
public static class AnimatorFramedCommands
{
    public static void Listen(Entity session)
    {
        session.On<FlipBend>((s, e) => FlipBend(s, e.Bone));
        session.On<PlantFeet>((s, _) => PlantFeet(s));
        session.On<SelectPoseCard>((s, e) => SelectPoseCard(s, e.Index));
        session.On<AddPoseCard>((s, _) => AddPoseCard(s, duplicate: false));
        session.On<DuplicatePoseCard>((s, _) => AddPoseCard(s, duplicate: true));
        session.On<DeletePoseCard>((s, _) => DeletePoseCard(s));
        session.On<StepPoseHold>((s, e) => StepPoseHold(s, e.Index, e.Delta));
        session.On<ReorderPoseCard>((s, e) => ReorderPoseCard(s, e.From, e.To));
        session.On<CyclePoseFps>((s, _) => CyclePoseFps(s));
        session.On<ResetBodyPose>((s, _) => ResetBodyPose(s));
        AnimatorFramedPartCommands.Listen(session);
    }

    /// <summary>
    /// Flips the FABRIK bend direction of an elbow/knee (or of the selected end-effector's
    /// parent elbow/knee) and re-solves the 2-bone chain to the current end position.
    /// </summary>
    public static void FlipBend(Entity session, int explicitBone = -1)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        RigPackage package = document.Package;
        int picked = explicitBone >= 0 ? explicitBone : session.GetComponent<AnimatorSelection>().Bone;
        if (picked < 0 || picked >= package.Skeleton.Bones.Count)
        {
            AnimatorSession.SetStatus(session, "SELECT AN ELBOW, KNEE, HAND, OR FOOT TO FLIP BEND");
            return;
        }

        int end = -1;
        int middle = -1;
        int grandparent = -1;
        if (AnimatorPoseStripLayout.IsIntermediateIkJoint(package, picked))
        {
            int child = package.Skeleton.Bones.FindIndex(b => b.Parent == picked);
            if (child >= 0 && AnimatorPreviewChain.TryGet(package, child, out int p2, out int gp2))
            {
                end = child;
                middle = p2;
                grandparent = gp2;
            }
        }
        else if (AnimatorPreviewChain.TryGet(package, picked, out int p, out int gp))
        {
            end = picked;
            middle = p;
            grandparent = gp;
        }

        if (end < 0 || middle < 0 || grandparent < 0)
        {
            AnimatorSession.SetStatus(session, "SELECT A 2-BONE LIMB TO FLIP BEND");
            return;
        }

        RigPose pose = AnimatorModes.Of(session).Rest ? RigPose.For(package) : document.Runtime.Pose;
        Transform2D[] world = RigRig.WorldBones(package, pose);
        Vector2 root = world[grandparent].Origin;
        Vector2 elbow = world[middle].Origin;
        Vector2 tip = world[end].Origin;
        Vector2 reach = tip - root;
        bool currentPositive = RigJointLocks.BendPositive(package, middle) ??
                               new Vector2(-reach.Y, reach.X).Dot(elbow - root) >= 0f;
        bool flippedPositive = !currentPositive;

        AnimatorHistoryCommands.Edit(session, () =>
        {
            // RigJointLocks.BendPositive returns true when Bend < 0.
            package.Skeleton.Bones[middle].Bend = flippedPositive ? -1 : 1;

            if (!AnimatorModes.Of(session).Rest)
            {
                document.Runtime.SetPaused(true);
                Vector2[] solved = RigFabrik.Solve([root, elbow, tip], tip, flippedPositive);
                RigTargets.Aim(package, document.Runtime.Pose, grandparent, middle, solved[1]);
                RigTargets.Aim(package, document.Runtime.Pose, middle, end, solved[2]);
                RigJointLocks.Apply(package, document.Runtime.Pose);

                if (AnimatorModes.Of(session).AutoKey || AnimatorModes.Of(session).Framed)
                    AnimatorEditing.KeyBones(session, [grandparent, middle, end]);
            }
            AnimatorSession.RigChanged(session);
        });
        AnimatorSession.SetStatus(session, $"FLIPPED BEND ON {package.Skeleton.Bones[middle].Id.ToUpperInvariant()}");
    }

    /// <summary>
    /// One-click Foot Plant / Floor Lock: pins or releases canonical feet (footL/footR)
    /// so leaning/crouching keeps feet locked to the floor. Falls back to the selected limb.
    /// </summary>
    public static void PlantFeet(Entity session)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorModes.Of(session).Rest)
        {
            AnimatorSession.SetStatus(session, "LEAVE REST POSE TO PLANT FEET");
            return;
        }

        RigPackage package = document.Package;
        int footL = RigCanonicalBones.FindAny(package, RigCanonicalBones.FootL, "foot_l");
        int footR = RigCanonicalBones.FindAny(package, RigCanonicalBones.FootR, "foot_r");
        if (footL < 0 && footR < 0)
        {
            AnimatorPlantCommands.Toggle(session);
            return;
        }

        int savedBone = session.GetComponent<AnimatorSelection>().Bone;
        if (footL >= 0)
        {
            session.GetComponent<AnimatorSelection>().SelectOnlyBone(footL);
            AnimatorPlantCommands.Toggle(session);
        }
        if (footR >= 0)
        {
            session.GetComponent<AnimatorSelection>().SelectOnlyBone(footR);
            AnimatorPlantCommands.Toggle(session);
        }
        if (savedBone >= 0 && savedBone < package.Skeleton.Bones.Count)
            session.GetComponent<AnimatorSelection>().SelectOnlyBone(savedBone);
    }

    public static void SelectPoseCard(Entity session, int index)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        RigClip? clip = AnimatorSession.CurrentClip(document);
        int fps = session.GetComponent<AnimatorFramedState>().Fps;
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, fps);
        if (index < 0 || index >= cards.Count)
            return;

        document.Runtime.SetPaused(true);
        document.Runtime.Seek(cards[index].Time);
        AnimatorSession.SetStatus(session, $"POSE {index + 1} / {cards.Count} ({cards[index].HoldFrames}f)");
    }

    public static void AddPoseCard(Entity session, bool duplicate)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorSession.CurrentClip(document) is not { } clip)
            return;

        document.Runtime.SetPaused(true);
        int fps = session.GetComponent<AnimatorFramedState>().Fps;
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, fps);
        int active = AnimatorPoseStrip.ActiveCardIndex(cards, document.Runtime.CurrentTime);
        int hold = active < cards.Count ? cards[active].HoldFrames : 2;
        RigPose source = document.Runtime.Pose.Clone();

        AnimatorHistoryCommands.Edit(session, () =>
        {
            float newTime = AnimatorPoseStrip.InsertPoseAfter(document.Package, clip, source, active, hold, fps);
            document.Runtime.Seek(newTime);
        });
        AnimatorSession.SetStatus(session, duplicate ? $"DUPLICATED POSE {active + 1}" : $"ADDED POSE {active + 2}");
    }

    public static void DeletePoseCard(Entity session)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorSession.CurrentClip(document) is not { } clip)
            return;

        document.Runtime.SetPaused(true);
        int fps = session.GetComponent<AnimatorFramedState>().Fps;
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, fps);
        int active = AnimatorPoseStrip.ActiveCardIndex(cards, document.Runtime.CurrentTime);
        if (cards.Count <= 1)
        {
            AnimatorSession.SetStatus(session, "CANNOT DELETE THE ONLY POSE");
            return;
        }

        AnimatorHistoryCommands.Edit(session, () =>
        {
            if (AnimatorPoseStrip.DeleteCard(clip, active, fps) is { } t)
                document.Runtime.Seek(t);
        });
        AnimatorSession.SetStatus(session, $"DELETED POSE {active + 1}");
    }

    public static void StepPoseHold(Entity session, int index, int delta)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorSession.CurrentClip(document) is not { } clip)
            return;

        int fps = session.GetComponent<AnimatorFramedState>().Fps;
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, fps);
        if (index < 0 || index >= cards.Count)
            return;

        int targetHold = Math.Clamp(cards[index].HoldFrames + delta, AnimatorPoseStrip.MinHold, AnimatorPoseStrip.MaxHold);
        if (targetHold == cards[index].HoldFrames)
            return;

        AnimatorHistoryCommands.Edit(session, () =>
        {
            AnimatorPoseStrip.SetHold(clip, index, targetHold, fps);
            document.Runtime.Seek(cards[index].Time);
        });
        AnimatorSession.SetStatus(session, $"POSE {index + 1} HOLD: {targetHold}f");
    }

    public static void SetPoseHold(Entity session, int index, int holdFrames)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorSession.CurrentClip(document) is not { } clip)
            return;

        int fps = session.GetComponent<AnimatorFramedState>().Fps;
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, fps);
        if (index < 0 || index >= cards.Count)
            return;

        int clamped = Math.Clamp(holdFrames, AnimatorPoseStrip.MinHold, AnimatorPoseStrip.MaxHold);
        if (clamped == cards[index].HoldFrames)
            return;

        AnimatorPoseStrip.SetHold(clip, index, clamped, fps);
        document.Runtime.Seek(cards[index].Time);
    }

    public static void ReorderPoseCard(Entity session, int from, int to)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorSession.CurrentClip(document) is not { } clip)
            return;

        int fps = session.GetComponent<AnimatorFramedState>().Fps;
        float? movedTime = null;
        AnimatorHistoryCommands.Edit(session, () =>
        {
            movedTime = AnimatorPoseStrip.Reorder(document.Package, clip, from, to, fps);
            if (movedTime is { } t)
                document.Runtime.Seek(t);
        });
        if (movedTime is not null)
            AnimatorSession.SetStatus(session, $"MOVED POSE {from + 1} TO SLOT {to + 1}");
    }

    public static void CyclePoseFps(Entity session)
    {
        ref AnimatorFramedState framed = ref session.GetComponent<AnimatorFramedState>();
        framed.Fps = AnimatorPoseStrip.NextFps(framed.Fps);
        AnimatorSession.SetStatus(session, $"POSE STRIP: {framed.Fps} FPS");
    }

    public static void SetBodyAngle(Entity session, AnimatorSliderValue kind, float value)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorModes.Of(session).Rest)
            return;

        document.Runtime.SetPaused(true);
        RigBodyPose body = RigBodyAngle.Extract(document.Package, document.Runtime.Pose);
        body = kind switch
        {
            AnimatorSliderValue.BodyYaw => body with { Yaw = Math.Clamp(value, -1f, 1f) },
            AnimatorSliderValue.BodyLean => body with { Lean = Math.Clamp(value, -1f, 1f) },
            AnimatorSliderValue.BodyTwist => body with { Twist = Math.Clamp(value, -1f, 1f) },
            AnimatorSliderValue.BodySquash => body with { Squash = Math.Clamp(value, -1f, 1f) },
            _ => body,
        };
        RigBodyAngle.Apply(document.Package, document.Runtime.Pose, body, autoFlipOrder: true);
    }

    public static void CommitBodyAngle(Entity session)
    {
        if (AnimatorModes.Of(session).AutoKey || AnimatorModes.Of(session).Framed)
            AnimatorBodyGizmoDrag.KeyAffected(session);
    }

    public static void ResetBodyPose(Entity session)
    {
        AnimatorDocument document = session.GetComponent<AnimatorDocument>();
        if (AnimatorModes.Of(session).Rest)
            return;

        document.Runtime.SetPaused(true);
        AnimatorHistoryCommands.Edit(session, () =>
        {
            RigBodyAngle.Apply(document.Package, document.Runtime.Pose, RigBodyPose.Neutral, autoFlipOrder: true);
            CommitBodyAngle(session);
        });
        AnimatorSession.SetStatus(session, "RESET BODY ANGLE");
    }
}
