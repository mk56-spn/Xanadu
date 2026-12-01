using System.Collections.Generic;
using NUnit.Framework;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Model.Levels;

namespace Xanadu.Tests.Animation;

[TestFixture]
public sealed class AnimatorForDummiesPhase1Tests
{
    [Test]
    public void RigContextComputesDepthFacingAndBoneAngle()
    {
        var package = new RigPackage();
        package.Skeleton.Bones.Add(new RigBone { Id = "hips", Parent = -1 });
        package.Skeleton.Bones.Add(new RigBone { Id = "shoulderL", Parent = 0 });
        package.Skeleton.Bones.Add(new RigBone { Id = "shoulderR", Parent = 0 });
        package.Add(new RigAttachment { Id = "armL", BoneId = "shoulderL" });
        package.Add(new RigAttachment { Id = "armR", BoneId = "shoulderR" });

        var pose = new RigPose(3, 2);
        pose.Bones[0] = new RigTransform { Scale = Vector2.One };
        pose.Bones[1] = new RigTransform { Rotation = MathF.PI / 4f, Scale = Vector2.One, Depth = 25f };
        pose.Bones[2] = new RigTransform { Rotation = -MathF.PI / 4f, Scale = Vector2.One, Depth = -25f };
        pose.Attachments[0] = new RigTransform { Scale = Vector2.One };
        pose.Attachments[1] = new RigTransform { Scale = Vector2.One };
        Transform2D[] bones = RigRig.WorldBones(package, pose);
        Transform2D[] attachments = RigRig.WorldAttachments(package, pose, bones);

        XifRigContext left = XifRigContext.OfAttachment(package, pose, bones, attachments, 0, new Vector2(10f, -5f), 1.25f);
        XifRigContext right = XifRigContext.OfAttachment(package, pose, bones, attachments, 1, Vector2.Zero, 1.25f);

        Assert.That(left.Depth, Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(right.Depth, Is.EqualTo(-0.5f).Within(1e-4f));
        Assert.That(left.Facing, Is.EqualTo(1f).Within(1e-4f));
        Assert.That(left.BoneAngle, Is.EqualTo(MathF.PI / 4f).Within(1e-4f));
        Assert.That(left.Speed, Is.EqualTo(new Vector2(10f, -5f)));
        Assert.That(left.Time, Is.EqualTo(1.25f));
    }

    [Test]
    public void ShaderPresetsApplyAndResetCleanly()
    {
        var item = new Xif { Name = "torso" };
        XifShaderPreset cel = XifShaderPresets.All[0];
        Assert.That(cel.Apply(item), Is.True);
        Assert.That(cel.Apply(item), Is.False, "Re-applying the same preset should be a no-op");

        XifShader? shader = item.Get<XifShader>();
        Assert.That(shader, Is.Not.Null);
        Assert.That(shader!.Layers, Does.Contain(CommonShaders.CelShadeLayer));
        Assert.That(shader.Layers, Does.Contain(CommonShaders.DepthShadeLayer));

        XifShaderPreset reset = XifShaderPresets.All[^1];
        Assert.That(reset.Apply(item), Is.True);
        Assert.That(item.Get<XifShader>(), Is.Null);
    }

    [TestCase(XifCurvePreset.Pill)]
    [TestCase(XifCurvePreset.Capsule)]
    [TestCase(XifCurvePreset.Teardrop)]
    [TestCase(XifCurvePreset.Crescent)]
    public void CurvePresetsProduceValidGpuCurvedArtMesh(XifCurvePreset preset)
    {
        var item = new Xif { Name = preset.ToString() };
        int index = XifCurveEditing.AddPreset(item, preset);

        Assert.That(index, Is.EqualTo(0));
        XifPolygon polygon = item.Polygons[0];
        Assert.That(polygon.Kind, Is.EqualTo(XifShapeKind.Curve));
        Assert.That(polygon.Points.Count % 2, Is.EqualTo(0));

        ArtMesh mesh = ArtMesh.Of(item.Get<XifGeometry>());
        Assert.That(mesh.Triangles.Length, Is.GreaterThanOrEqualTo(3));
        Assert.That(mesh.Curves.Length, Is.GreaterThan(0), "Curve preset should emit GPU curve tags");
    }

    [Test]
    public void ToggleSegmentStraightSnapsAndRestoresCurvature()
    {
        var item = new Xif();
        XifEditing.AddPrimitive(item, XifShapeKind.Curve);
        XifPolygon curve = item.Polygons[0];

        Assert.That(XifCurveEditing.IsSegmentStraight(curve, 0), Is.False);

        bool? afterStraight = XifCurveEditing.ToggleSegmentStraight(curve, 0);
        Assert.That(afterStraight, Is.False);
        Assert.That(XifCurveEditing.IsSegmentStraight(curve, 0), Is.True);
        Assert.That(curve.Points[1], Is.EqualTo((curve.Points[0] + curve.Points[2]) * 0.5f));

        bool? afterCurve = XifCurveEditing.ToggleSegmentStraight(curve, 0);
        Assert.That(afterCurve, Is.True);
        Assert.That(XifCurveEditing.IsSegmentStraight(curve, 0), Is.False);
    }

    [Test]
    public void SmoothCornerMakesAdjacentHandlesCollinear()
    {
        var curve = new XifPolygon
        {
            Kind = XifShapeKind.Curve,
            Points =
            [
                new Vector2(0, 0),   new Vector2(10, -20),
                new Vector2(20, 0),  new Vector2(10, 20),
                new Vector2(0, 20),  new Vector2(-10, 10),
            ],
        };

        Assert.That(XifCurveEditing.SmoothCorner(curve, 2), Is.True);

        Vector2 on = curve.Points[2];
        Vector2 inDir = (curve.Points[1] - on).Normalized();
        Vector2 outDir = (curve.Points[3] - on).Normalized();
        Assert.That(inDir.Dot(outDir), Is.EqualTo(-1f).Within(1e-4f));
    }
}
