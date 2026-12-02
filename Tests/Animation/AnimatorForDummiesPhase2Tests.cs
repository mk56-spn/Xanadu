using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Xanadu.Core.Items;
using Xanadu.Core.Storage;
using Xanadu.Logic.Animator;
using Xanadu.Model.Animation;
using Xanadu.Serialisation.Items;

namespace Xanadu.Tests.Animation;

[TestFixture]
public sealed class AnimatorForDummiesPhase2Tests
{
    [Test]
    public void StarterCharacterBuildsValidRigAndMeshes()
    {
        RigPackage package = AnimatorDefaultPackage.Create();

        Assert.That(package.Skeleton.Bones.Count, Is.GreaterThanOrEqualTo(3));
        Assert.That(package.Attachments.Count, Is.GreaterThanOrEqualTo(3));
        Assert.That(package.Clips.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(RigCanonicalBones.SupportsBodyAngle(package), Is.True);

        for (int i = 0; i < package.Attachments.Count; i++)
        {
            RigAttachment part = package.Attachments[i];
            for (int art = 0; art < part.ArtCount; art++)
            {
                ArtMesh mesh = ArtMesh.Of(part.Art(art));
                Assert.That(mesh.Triangles.Length, Is.GreaterThanOrEqualTo(3), $"Attachment '{part.Id}' art {art} should produce triangles");
            }
        }
    }

    /// <summary>The starter character with a bridged torso and a bridged upper arm added, for the bridge tests.</summary>
    private static RigPackage Bridged()
    {
        RigPackage package = AnimatorDefaultPackage.Create();
        var torso = new RigAttachment { BoneId = RigCanonicalBones.Torso };
        torso.Id = "torso_bridge";
        torso.Node.Modules.Add(RigBridge.Torso(new Color("#475569"), topMargin: 10f, bottomMargin: 8f, waistPinch: 0.16f));
        package.Add(torso);
        var arm = new RigAttachment { BoneId = RigCanonicalBones.ShoulderL };
        arm.Id = "arm_bridge";
        arm.Node.Modules.Add(RigBridge.LimbTube(RigCanonicalBones.ShoulderL, RigCanonicalBones.ArmL, new Color("#64748b"), 14f, 12f, 11f));
        package.Add(arm);
        return package;
    }

    [Test]
    public void BodyAngleYawShiftsDepthForeshortensAndFlipsDrawOrder()
    {
        RigPackage package = AnimatorDefaultPackage.Create();
        RigPose pose = RigSampler.Sample(package, package.Clips[0], 0f);

        int shoulderL = RigRig.FindBone(package, RigCanonicalBones.ShoulderL);
        int shoulderR = RigRig.FindBone(package, RigCanonicalBones.ShoulderR);
        float restSpan = MathF.Abs(package.Skeleton.Bones[shoulderL].Rest.Origin.X -
                                   package.Skeleton.Bones[shoulderR].Rest.Origin.X);

        // Turn right (+0.7): left shoulder moves forward (+depth), right shoulder back (-depth).
        RigBodyAngle.Apply(package, pose, new RigBodyPose(Yaw: 0.7f, Lean: 0.25f, Twist: 0.3f, Squash: 0.2f));
        float turnedSpan = MathF.Abs(pose.Bones[shoulderL].Translation.X - pose.Bones[shoulderR].Translation.X);

        Assert.That(turnedSpan, Is.LessThan(restSpan), "Yaw should compress shoulder horizontal span via cos(yaw)");
        Assert.That(pose.Bones[shoulderL].Depth, Is.GreaterThan(0f));
        Assert.That(pose.Bones[shoulderR].Depth, Is.LessThan(0f));

        Transform2D[] bones = RigRig.WorldBones(package, pose);
        Assert.That(XifRigContext.FacingOf(package, pose, bones), Is.GreaterThan(0f));

        int leftArmPart = package.Attachments.FindIndex(a => a.Id == "upper_arm_l");
        int rightArmPart = package.Attachments.FindIndex(a => a.Id == "upper_arm_r");
        Assert.That(pose.AttachmentStates[leftArmPart].Layer, Is.GreaterThan(pose.AttachmentStates[rightArmPart].Layer));

        // Turn left (-0.7): draw order flips so right arm is in front of left arm.
        RigBodyAngle.Apply(package, pose, new RigBodyPose(Yaw: -0.7f));
        Assert.That(pose.Bones[shoulderL].Depth, Is.LessThan(0f));
        Assert.That(pose.Bones[shoulderR].Depth, Is.GreaterThan(0f));
        Assert.That(pose.AttachmentStates[rightArmPart].Layer, Is.GreaterThan(pose.AttachmentStates[leftArmPart].Layer));

        // Extract recovers Yaw and Lean accurately.
        RigBodyAngle.Apply(package, pose, new RigBodyPose(Yaw: 0.5f, Lean: -0.4f, Twist: 0f, Squash: 0.3f));
        RigBodyPose extracted = RigBodyAngle.Extract(package, pose);
        Assert.That(extracted.Yaw, Is.EqualTo(0.5f).Within(0.05f));
        Assert.That(extracted.Lean, Is.EqualTo(-0.4f).Within(0.05f));
        Assert.That(extracted.Squash, Is.EqualTo(0.3f).Within(0.05f));
    }

    [Test]
    public void RigBridgeEvaluatesTorsoQuadLimbTubeAndVertexPins()
    {
        RigPackage package = Bridged();
        RigPose pose = RigSampler.Sample(package, package.Clips[0], 0f);
        RigBodyAngle.Apply(package, pose, new RigBodyPose(Yaw: 0.5f, Twist: 0.4f));
        Transform2D[] bones = RigRig.WorldBones(package, pose);
        Transform2D[] attachments = RigRig.WorldAttachments(package, pose, bones);

        // TorsoQuad bridge produces a GPU-curved mesh spanning shoulders and hips.
        RigAttachment torso = package.Attachments.Find(a => a.Id == "torso_bridge")!;
        RigBridge torsoBridge = torso.Node.Get<RigBridge>()!;
        XifGeometry? torsoGeo = torsoBridge.Evaluate(package, bones, attachments[package.Attachments.IndexOf(torso)], null);
        Assert.That(torsoGeo, Is.Not.Null);
        Assert.That(torsoGeo!.Polygons[0].Kind, Is.EqualTo(XifShapeKind.Curve));
        ArtMesh torsoMesh = ArtMesh.Of(torsoGeo);
        Assert.That(torsoMesh.Curves.Length, Is.GreaterThan(0));

        // LimbTube bridge produces a GPU-curved tapered capsule.
        RigAttachment arm = package.Attachments.Find(a => a.Id == "arm_bridge")!;
        RigBridge armBridge = arm.Node.Get<RigBridge>()!;
        XifGeometry? armGeo = armBridge.Evaluate(package, bones, Transform2D.Identity, null);
        Assert.That(armGeo, Is.Not.Null);
        Assert.That(ArtMesh.Of(armGeo).Curves.Length, Is.GreaterThan(0));

        // Vertex pins move a pinned vertex directly to its bone's world position.
        var source = new XifGeometry();
        source.Polygons.Add(new XifPolygon
        {
            Points = [new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 10), new Vector2(0, 10)],
        });
        var pinBridge = new RigBridge
        {
            Kind = RigBridgeKind.Pins,
            Pins = [new RigVertexPin(0, 1, RigCanonicalBones.Head, new Vector2(5f, -3f), 1f)],
        };
        XifGeometry? pinned = pinBridge.Evaluate(package, bones, Transform2D.Identity, source);
        int headIdx = RigRig.FindBone(package, RigCanonicalBones.Head);
        Vector2 expected = bones[headIdx] * new Vector2(5f, -3f);
        Assert.That(pinned!.Polygons[0].Points[1].DistanceTo(expected), Is.LessThan(1e-4f));
    }

    [Test]
    public void ClipMaskingClipsOverhangingTrianglesAndPreservesInside()
    {
        // Parent square: [0, 100] x [0, 100].
        var parentGeo = new XifGeometry();
        parentGeo.Polygons.Add(new XifPolygon
        {
            Points = [new Vector2(0, 0), new Vector2(100, 0), new Vector2(100, 100), new Vector2(0, 100)],
        });
        var maskTris = new List<Vector2>();
        XifClipMasking.ExtractSilhouette(parentGeo, Transform2D.Identity, maskTris);
        Assert.That(maskTris.Count, Is.EqualTo(6));

        // Child triangle overhanging past X = 100 (from X = 50 to X = 150).
        Vector2[] srcPts = [new Vector2(50, 20), new Vector2(150, 20), new Vector2(50, 80)];
        Color[] srcCols = [Colors.White, Colors.White, Colors.White];
        Vector2[] srcUvs = [new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1)];

        var outPts = new List<Vector2>();
        var outCols = new List<Color>();
        var outUvs = new List<Vector2>();
        XifClipMasking.ClipTriangles(maskTris, srcPts, srcCols, srcUvs, outPts, outCols, outUvs);

        Assert.That(outPts.Count, Is.GreaterThanOrEqualTo(3));
        foreach (Vector2 p in outPts)
        {
            Assert.That(p.X, Is.InRange(-1e-3f, 100f + 1e-3f), "Clipped vertex must stay inside parent X bounds");
            Assert.That(p.Y, Is.InRange(-1e-3f, 100f + 1e-3f), "Clipped vertex must stay inside parent Y bounds");
        }

        // Completely outside triangle produces 0 vertices.
        Vector2[] outsidePts = [new Vector2(200, 20), new Vector2(250, 20), new Vector2(200, 80)];
        outPts.Clear();
        outCols.Clear();
        outUvs.Clear();
        XifClipMasking.ClipTriangles(maskTris, outsidePts, srcCols, srcUvs, outPts, outCols, outUvs);
        Assert.That(outPts.Count, Is.EqualTo(0));
    }

    [Test]
    public void BinaryRoundTripPreservesRigBridgeAndClipMask()
    {
        RigPackage original = Bridged();
        // Also attach a vertex-pinned bridge on an extra part to exercise all 3 RigBridgeKind modes.
        var pinned = new RigAttachment { BoneId = RigCanonicalBones.Torso };
        pinned.Id = "pinned_part";
        pinned.Node.Modules.Add(new RigBridge
        {
            Kind = RigBridgeKind.Pins,
            Pins = [new RigVertexPin(0, 0, RigCanonicalBones.ShoulderL, new Vector2(2f, 3f), 0.75f)],
        });
        pinned.Node.Modules.Add(new XifClipMask { Enabled = true, MaskAttachmentId = "torso_bridge" });
        original.Add(pinned);

        byte[] bytes = XifFile.Write(original.Root);
        var loaded = new RigPackage(XifFile.Read(bytes));

        Assert.That(RigPackageCopy.AreEqual(original, loaded), Is.True);
        RigAttachment? loadedEmblem = loaded.Attachments.Find(a => a.Id == "pinned_part");
        Assert.That(loadedEmblem, Is.Not.Null);
        Assert.That(loadedEmblem!.Node.Get<RigBridge>()!.Pins[0].BoneId, Is.EqualTo(RigCanonicalBones.ShoulderL));
        Assert.That(loadedEmblem.Node.Get<XifClipMask>()!.MaskAttachmentId, Is.EqualTo("torso_bridge"));
    }
}
