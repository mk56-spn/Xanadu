using System.Collections.Generic;
using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core.Items;
using Xanadu.Logic.Animator;
using Xanadu.Logic.Animator.Commands;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Model.Levels;

namespace Xanadu.Tests.Animation;

/// <summary>
/// Unit tests for Animator for Dummies Phase 3 (Docs/animator-for-dummies.md):
/// E1 (Framed Mode workspace toggle), E2 (Visual Pose Strip model &amp; clip compilation),
/// E3 (Simplified right panel commands), E4 (Silhouette mode &amp; framing), and
/// A4 (Target-first IK intermediate joint filter, 1-click bend flip, 1-click foot plant).
/// </summary>
[TestFixture]
public sealed class AnimatorForDummiesPhase3Tests
{
    private static (EntityStore Store, Entity Session) CreateHumanoidSession()
    {
        var store = new EntityStore();
        RigPackage package = AnimatorTemplates.Create(RigTemplateKind.Humanoid);
        Entity session = AnimatorSessionSetup.Create(store, package, "test.xif");
        return (store, session);
    }

    [Test]
    public void FramedWorkspaceToggle_EnablesIkAndRestoresPreviousStateOnExit()
    {
        (_, Entity session) = CreateHumanoidSession();
        Assert.That(AnimatorWorkspaceCommands.Current(session), Is.EqualTo(AnimatorWorkspace.Animate));
        Assert.That(AnimatorModes.Of(session).Ik, Is.False);

        AnimatorWorkspaceCommands.Set(session, AnimatorWorkspace.Framed);
        Assert.That(AnimatorWorkspaceCommands.Current(session), Is.EqualTo(AnimatorWorkspace.Framed));
        Assert.That(AnimatorModes.Of(session).Framed, Is.True);
        Assert.That(AnimatorModes.Of(session).Ik, Is.True);

        AnimatorWorkspaceCommands.Set(session, AnimatorWorkspace.Animate);
        Assert.That(AnimatorWorkspaceCommands.Current(session), Is.EqualTo(AnimatorWorkspace.Animate));
        Assert.That(AnimatorModes.Of(session).Framed, Is.False);
        Assert.That(AnimatorModes.Of(session).Ik, Is.False);
    }

    [Test]
    public void PoseStrip_InsertHoldReorderAndDeleteCompileDirectlyToRigClip()
    {
        RigPackage package = AnimatorTemplates.Create(RigTemplateKind.Humanoid);
        RigClip clip = package.Clips[0];
        clip.Channels.Clear();
        clip.Duration = 0.5f;

        List<PoseCard> initial = AnimatorPoseStrip.ExtractCards(clip, fps: 12);
        Assert.That(initial.Count, Is.EqualTo(1));
        Assert.That(initial[0].Time, Is.EqualTo(0f).Within(1e-3f));

        RigPose pose1 = RigPose.For(package);
        int torso = RigRig.FindBone(package, RigCanonicalBones.Torso);
        pose1.Bones[torso].Rotation = 0.45f;
        float t1 = AnimatorPoseStrip.InsertPoseAfter(package, clip, pose1, afterIndex: 0, holdFrames: 3, fps: 12);
        Assert.That(t1, Is.GreaterThan(0f));

        List<PoseCard> twoCards = AnimatorPoseStrip.ExtractCards(clip, fps: 12);
        Assert.That(twoCards.Count, Is.EqualTo(2));
        Assert.That(twoCards[1].HoldFrames, Is.EqualTo(3));

        Assert.That(AnimatorPoseStrip.SetHold(clip, index: 0, newHold: 4, fps: 12), Is.True);
        List<PoseCard> afterHold = AnimatorPoseStrip.ExtractCards(clip, fps: 12);
        Assert.That(afterHold[0].HoldFrames, Is.EqualTo(4));
        Assert.That(afterHold[1].Time, Is.EqualTo(4f / 12f).Within(1e-2f));

        float? movedTime = AnimatorPoseStrip.Reorder(package, clip, from: 1, to: 0, fps: 12);
        Assert.That(movedTime, Is.Not.Null);
        Assert.That(movedTime!.Value, Is.EqualTo(0f).Within(1e-3f));
        RigPose sampledStart = RigSampler.Sample(package, clip, 0f);
        Assert.That(sampledStart.Bones[torso].Rotation, Is.EqualTo(0.45f).Within(1e-2f));

        float? nextTime = AnimatorPoseStrip.DeleteCard(clip, index: 0, fps: 12);
        Assert.That(nextTime, Is.Not.Null);
        List<PoseCard> afterDelete = AnimatorPoseStrip.ExtractCards(clip, fps: 12);
        Assert.That(afterDelete.Count, Is.EqualTo(1));
        Assert.That(afterDelete[0].Time, Is.EqualTo(0f).Within(1e-3f));

        Assert.That(AnimatorPoseStrip.DeleteCard(clip, index: 0, fps: 12), Is.Null);
    }

    [Test]
    public void PoseStrip_FpsCyclesThrough8_12_24()
    {
        Assert.That(AnimatorPoseStrip.NextFps(8), Is.EqualTo(12));
        Assert.That(AnimatorPoseStrip.NextFps(12), Is.EqualTo(24));
        Assert.That(AnimatorPoseStrip.NextFps(24), Is.EqualTo(8));
    }

    [Test]
    public void TargetFirstIk_IdentifiesIntermediateElbowsAndKnees()
    {
        RigPackage package = AnimatorTemplates.Create(RigTemplateKind.Humanoid);
        int armL = RigRig.FindBone(package, RigCanonicalBones.ArmL);
        int legL = RigRig.FindBone(package, RigCanonicalBones.LegL);
        int handL = RigRig.FindBone(package, RigCanonicalBones.HandL);
        int hips = RigRig.FindBone(package, RigCanonicalBones.Hips);
        int torso = RigRig.FindBone(package, RigCanonicalBones.Torso);

        Assert.That(AnimatorPoseStripLayout.IsIntermediateIkJoint(package, armL), Is.True);
        Assert.That(AnimatorPoseStripLayout.IsIntermediateIkJoint(package, legL), Is.True);
        Assert.That(AnimatorPoseStripLayout.IsIntermediateIkJoint(package, handL), Is.False);
        Assert.That(AnimatorPoseStripLayout.IsIntermediateIkJoint(package, hips), Is.False);
        Assert.That(AnimatorPoseStripLayout.IsIntermediateIkJoint(package, torso), Is.False);
    }

    [Test]
    public void FlipBend_InvertsBendLockAndPreservesEndEffectorPosition()
    {
        (_, Entity session) = CreateHumanoidSession();
        AnimatorWorkspaceCommands.Set(session, AnimatorWorkspace.Framed);
        AnimatorDocument doc = session.GetComponent<AnimatorDocument>();
        int armL = RigRig.FindBone(doc.Package, RigCanonicalBones.ArmL);
        int handL = RigRig.FindBone(doc.Package, RigCanonicalBones.HandL);

        doc.Runtime.Pose.Bones[armL].Rotation += 0.35f;
        int bendBefore = doc.Package.Skeleton.Bones[armL].Bend;
        Vector2 handBefore = RigRig.WorldBones(doc.Package, doc.Runtime.Pose)[handL].Origin;

        AnimatorFramedCommands.FlipBend(session, armL);

        int bendAfter = doc.Package.Skeleton.Bones[armL].Bend;
        Vector2 handAfter = RigRig.WorldBones(doc.Package, doc.Runtime.Pose)[handL].Origin;
        Assert.That(bendAfter, Is.EqualTo(-bendBefore));
        Assert.That(handBefore.DistanceTo(handAfter), Is.LessThan(2.0f));
    }

    [Test]
    public void PlantFeet_PinsCanonicalFeetInOneClick()
    {
        (_, Entity session) = CreateHumanoidSession();
        AnimatorDocument doc = session.GetComponent<AnimatorDocument>();
        RigClip clip = AnimatorSession.CurrentClip(doc)!;
        clip.Targets.Clear();

        AnimatorFramedCommands.PlantFeet(session);

        Assert.That(clip.Targets.Exists(t => t.BoneId == RigCanonicalBones.FootL && t.Shape == RigTargetShape.Spot), Is.True);
        Assert.That(clip.Targets.Exists(t => t.BoneId == RigCanonicalBones.FootR && t.Shape == RigTargetShape.Spot), Is.True);
    }

    [Test]
    public void MirrorId_SupportsCanonicalCamelCaseLeftRightBones()
    {
        Assert.That(AnimatorPoseCommands.MirrorId(RigCanonicalBones.ArmL), Is.EqualTo(RigCanonicalBones.ArmR));
        Assert.That(AnimatorPoseCommands.MirrorId(RigCanonicalBones.FootR), Is.EqualTo(RigCanonicalBones.FootL));
        Assert.That(AnimatorPoseCommands.MirrorId(RigCanonicalBones.ShoulderL), Is.EqualTo(RigCanonicalBones.ShoulderR));
        Assert.That(AnimatorPoseCommands.MirrorId(RigCanonicalBones.Torso), Is.EqualTo(RigCanonicalBones.Torso));
    }

    [Test]
    public void FramedPartCommands_ApplyPrimitivesBridgeClipMaskAndSwatch()
    {
        (_, Entity session) = CreateHumanoidSession();
        AnimatorDocument doc = session.GetComponent<AnimatorDocument>();
        RigAttachment part = doc.Package.Attachments[0];
        int initialPolys = part.Node.Polygons.Count;

        AnimatorFramedPartCommands.AddPrimitive(session, XifCurvePreset.Crescent);
        Assert.That(part.Node.Polygons.Count, Is.EqualTo(initialPolys + 1));

        AnimatorFramedPartCommands.ToggleClipMask(session);
        Assert.That(part.Node.Get<XifClipMask>()?.Enabled, Is.True);

        string swatch = XifShaderPresets.All[0].Name;
        AnimatorFramedPartCommands.ApplySwatch(session, swatch);
        Assert.That(part.Node.Get<XifShader>(), Is.Not.Null);

        AnimatorFramedPartCommands.ToggleShaderFit(session);
        Assert.That(part.Node.Get<XifShader>()!.Fit, Is.True);

        AnimatorFramedPartCommands.ClearShader(session);
        Assert.That(part.Node.Get<XifShader>(), Is.Null);
    }

    [Test]
    public void SilhouetteTint_ProducesSolidBlackPreservingAlpha()
    {
        XifTint sil = XifTint.Solid(Colors.Black);
        Color result = sil.Apply(new Color(0.8f, 0.3f, 0.2f, 0.5f));
        Assert.That(result.R, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(result.G, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(result.B, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(result.A, Is.EqualTo(0.5f).Within(1e-3f));
    }
}
