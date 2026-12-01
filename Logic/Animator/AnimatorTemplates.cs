using Xanadu.Core.Items;
using Xanadu.Core.Keys;
using Xanadu.Model.Animation;
using Xanadu.Model.Levels;

namespace Xanadu.Logic.Animator;

/// <summary>
/// 1-click starter mannequin templates with canonical bone IDs (<see cref="RigCanonicalBones"/>),
/// bridged torso/limbs (<see cref="RigBridge"/>), clip-masked details (<see cref="XifClipMask"/>),
/// and pre-tuned shader presets.
/// </summary>
public static class AnimatorTemplates
{
    public static RigPackage Create(RigTemplateKind kind) => kind switch
    {
        RigTemplateKind.Humanoid => CreateHumanoid(),
        RigTemplateKind.Chibi => CreateChibi(),
        RigTemplateKind.Floating => CreateFloating(),
        RigTemplateKind.WeaponProp => CreateWeaponProp(),
        _ => CreateHumanoid(),
    };

    /// <summary>Canonical 9-zone humanoid: hips, torso, head, 2-segment IK arms/legs, and weapon.</summary>
    public static RigPackage CreateHumanoid()
    {
        var package = new RigPackage();
        int hips = AddBone(package, RigCanonicalBones.Hips, -1, new Vector2(0f, -84f), allowTranslation: true);
        int torso = AddBone(package, RigCanonicalBones.Torso, hips, new Vector2(0f, -52f));
        AddBone(package, RigCanonicalBones.Head, torso, new Vector2(0f, -26f), tip: new Vector2(0f, -24f));

        int shoulderL = AddBone(package, RigCanonicalBones.ShoulderL, torso, new Vector2(-26f, -6f), allowTranslation: true);
        int armL = AddBone(package, RigCanonicalBones.ArmL, shoulderL, new Vector2(-4f, 34f), bend: 1);
        AddBone(package, RigCanonicalBones.HandL, armL, new Vector2(0f, 32f), tip: new Vector2(0f, 10f));

        int shoulderR = AddBone(package, RigCanonicalBones.ShoulderR, torso, new Vector2(26f, -6f), allowTranslation: true);
        int armR = AddBone(package, RigCanonicalBones.ArmR, shoulderR, new Vector2(4f, 34f), bend: -1);
        int handR = AddBone(package, RigCanonicalBones.HandR, armR, new Vector2(0f, 32f), tip: new Vector2(0f, 10f));
        AddBone(package, RigCanonicalBones.Weapon, handR, new Vector2(4f, 4f), tip: new Vector2(46f, -12f));

        int hipL = AddBone(package, RigCanonicalBones.HipL, hips, new Vector2(-14f, 4f), allowTranslation: true);
        int legL = AddBone(package, RigCanonicalBones.LegL, hipL, new Vector2(0f, 38f), bend: 1);
        AddBone(package, RigCanonicalBones.FootL, legL, new Vector2(0f, 40f), tip: new Vector2(14f, 0f));

        int hipR = AddBone(package, RigCanonicalBones.HipR, hips, new Vector2(14f, 4f), allowTranslation: true);
        int legR = AddBone(package, RigCanonicalBones.LegR, hipR, new Vector2(0f, 38f), bend: -1);
        AddBone(package, RigCanonicalBones.FootR, legR, new Vector2(0f, 40f), tip: new Vector2(14f, 0f));

        // 4-corner torso bridge connecting shoulderL/R and hipL/R.
        RigAttachment torsoPart = AddBridged(package, "torso", RigCanonicalBones.Torso, 0,
            RigBridge.Torso(new Color("#475569"), topMargin: 10f, bottomMargin: 8f, waistPinch: 0.16f));
        ApplyCharacterShader(torsoPart.Node);

        // Curved head with a clip-masked visor child so Yaw wraps the visor cleanly at the head edge.
        RigAttachment headPart = AddCurvedPart(package, "head", RigCanonicalBones.Head, new Vector2(0f, -14f), 2,
            XifCurvePreset.Pill, new Vector2(36f, 40f), new Color("#e2c7b0"));
        ApplyCharacterShader(headPart.Node);

        RigAttachment visor = AddCurvedPart(package, "visor", "", new Vector2(6f, -2f), 3,
            XifCurvePreset.Pill, new Vector2(26f, 10f), new Color("#38bdf8"), parent: headPart.Node);
        visor.Node.Modules.Add(new XifClipMask { Enabled = true });
        ApplyVisorShader(visor.Node);

        // Tapered 2-bone limb tubes.
        AddLimbTube(package, "upper_arm_l", RigCanonicalBones.ShoulderL, RigCanonicalBones.ArmL, 1, 14f, 12f, 11f, new Color("#64748b"));
        AddLimbTube(package, "forearm_l", RigCanonicalBones.ArmL, RigCanonicalBones.HandL, 1, 11f, 10f, 8f, new Color("#94a3b8"));
        AddLimbTube(package, "upper_arm_r", RigCanonicalBones.ShoulderR, RigCanonicalBones.ArmR, -1, 14f, 12f, 11f, new Color("#64748b"));
        AddLimbTube(package, "forearm_r", RigCanonicalBones.ArmR, RigCanonicalBones.HandR, -1, 11f, 10f, 8f, new Color("#94a3b8"));

        AddLimbTube(package, "thigh_l", RigCanonicalBones.HipL, RigCanonicalBones.LegL, 1, 16f, 14f, 12f, new Color("#334155"));
        AddLimbTube(package, "shin_l", RigCanonicalBones.LegL, RigCanonicalBones.FootL, 1, 12f, 11f, 9f, new Color("#1e293b"));
        AddLimbTube(package, "thigh_r", RigCanonicalBones.HipR, RigCanonicalBones.LegR, -1, 16f, 14f, 12f, new Color("#334155"));
        AddLimbTube(package, "shin_r", RigCanonicalBones.LegR, RigCanonicalBones.FootR, -1, 12f, 11f, 9f, new Color("#1e293b"));

        package.Clips.Add(IdleClip(RigCanonicalBones.Torso));
        return package;
    }

    /// <summary>7-bone chibi/stylized mannequin: oversized head, stubby limbs, and torso bridge.</summary>
    public static RigPackage CreateChibi()
    {
        var package = new RigPackage();
        int hips = AddBone(package, RigCanonicalBones.Hips, -1, new Vector2(0f, -44f), allowTranslation: true);
        int torso = AddBone(package, RigCanonicalBones.Torso, hips, new Vector2(0f, -34f));
        AddBone(package, RigCanonicalBones.Head, torso, new Vector2(0f, -20f), tip: new Vector2(0f, -36f));

        int shoulderL = AddBone(package, RigCanonicalBones.ShoulderL, torso, new Vector2(-20f, -2f), allowTranslation: true);
        AddBone(package, RigCanonicalBones.HandL, shoulderL, new Vector2(-6f, 30f), tip: new Vector2(0f, 8f));

        int shoulderR = AddBone(package, RigCanonicalBones.ShoulderR, torso, new Vector2(20f, -2f), allowTranslation: true);
        AddBone(package, RigCanonicalBones.HandR, shoulderR, new Vector2(6f, 30f), tip: new Vector2(0f, 8f));

        int hipL = AddBone(package, RigCanonicalBones.HipL, hips, new Vector2(-12f, 2f), allowTranslation: true);
        AddBone(package, RigCanonicalBones.FootL, hipL, new Vector2(0f, 38f), tip: new Vector2(10f, 0f));

        int hipR = AddBone(package, RigCanonicalBones.HipR, hips, new Vector2(12f, 2f), allowTranslation: true);
        AddBone(package, RigCanonicalBones.FootR, hipR, new Vector2(0f, 38f), tip: new Vector2(10f, 0f));

        RigAttachment torsoPart = AddBridged(package, "torso", RigCanonicalBones.Torso, 0,
            RigBridge.Torso(new Color("#6366f1"), topMargin: 8f, bottomMargin: 6f, waistPinch: 0.08f));
        ApplyCharacterShader(torsoPart.Node);

        RigAttachment headPart = AddCurvedPart(package, "head", RigCanonicalBones.Head, new Vector2(0f, -24f), 2,
            XifCurvePreset.Pill, new Vector2(56f, 52f), new Color("#fde68a"));
        ApplyCharacterShader(headPart.Node);

        RigAttachment visor = AddCurvedPart(package, "visor", "", new Vector2(8f, 2f), 3,
            XifCurvePreset.Pill, new Vector2(36f, 14f), new Color("#0ea5e9"), parent: headPart.Node);
        visor.Node.Modules.Add(new XifClipMask { Enabled = true });
        ApplyVisorShader(visor.Node);

        AddLimbTube(package, "arm_l", RigCanonicalBones.ShoulderL, RigCanonicalBones.HandL, 1, 13f, 12f, 10f, new Color("#818cf8"));
        AddLimbTube(package, "arm_r", RigCanonicalBones.ShoulderR, RigCanonicalBones.HandR, -1, 13f, 12f, 10f, new Color("#818cf8"));
        AddLimbTube(package, "leg_l", RigCanonicalBones.HipL, RigCanonicalBones.FootL, 1, 14f, 13f, 11f, new Color("#312e81"));
        AddLimbTube(package, "leg_r", RigCanonicalBones.HipR, RigCanonicalBones.FootR, -1, 14f, 13f, 11f, new Color("#312e81"));

        package.Clips.Add(IdleClip(RigCanonicalBones.Torso));
        return package;
    }

    /// <summary>6-bone floating/cloaked mannequin with a pre-attached Verlet cloak chain.</summary>
    public static RigPackage CreateFloating()
    {
        var package = new RigPackage();
        int core = AddBone(package, RigCanonicalBones.Core, -1, new Vector2(0f, -90f), allowTranslation: true);
        int torso = AddBone(package, RigCanonicalBones.Torso, core, new Vector2(0f, -38f));
        AddBone(package, RigCanonicalBones.Head, torso, new Vector2(0f, -24f), tip: new Vector2(0f, -24f));

        int shoulderL = AddBone(package, RigCanonicalBones.ShoulderL, torso, new Vector2(-24f, -4f), allowTranslation: true);
        AddBone(package, RigCanonicalBones.HandL, shoulderL, new Vector2(-10f, 42f), tip: new Vector2(0f, 10f));

        int shoulderR = AddBone(package, RigCanonicalBones.ShoulderR, torso, new Vector2(24f, -4f), allowTranslation: true);
        AddBone(package, RigCanonicalBones.HandR, shoulderR, new Vector2(10f, 42f), tip: new Vector2(0f, 10f));

        RigAttachment body = AddCurvedPart(package, "cloak_top", RigCanonicalBones.Torso, new Vector2(0f, 6f), 0,
            XifCurvePreset.Teardrop, new Vector2(52f, 68f), new Color("#4c1d95"));
        ApplyCharacterShader(body.Node);

        RigAttachment head = AddCurvedPart(package, "head", RigCanonicalBones.Head, new Vector2(0f, -14f), 2,
            XifCurvePreset.Pill, new Vector2(36f, 38f), new Color("#1e1b4b"));
        ApplyCharacterShader(head.Node);

        RigAttachment eyes = AddCurvedPart(package, "visor", "", new Vector2(6f, -2f), 3,
            XifCurvePreset.Crescent, new Vector2(24f, 10f), new Color("#f472b6"), parent: head.Node);
        eyes.Node.Modules.Add(new XifClipMask { Enabled = true });
        ApplyVisorShader(eyes.Node);

        AddLimbTube(package, "arm_l", RigCanonicalBones.ShoulderL, RigCanonicalBones.HandL, 1, 13f, 11f, 8f, new Color("#6d28d9"));
        AddLimbTube(package, "arm_r", RigCanonicalBones.ShoulderR, RigCanonicalBones.HandR, -1, 13f, 11f, 8f, new Color("#6d28d9"));

        // Pre-attached flowing cloak tail chain hanging off core.
        var cloak = new RigChain
        {
            BoneId = RigCanonicalBones.Core,
            Offset = new Vector2(0f, 8f),
            Segments = 6,
            SegmentLength = 14f,
            Gravity = 650f,
            Damping = 0.94f,
            Width = 34f,
            Sheet = true,
            Layer = -2,
        };
        cloak.Id = "cloak_tail";
        AddScaledPreset(cloak.Node, XifCurvePreset.Teardrop, new Vector2(32f, 80f), new Color("#3b0764"));
        ApplyCharacterShader(cloak.Node);
        package.Add(cloak);

        package.Clips.Add(IdleClip(RigCanonicalBones.Core, RigChannelProperty.TranslationY, -90f, -98f));
        return package;
    }

    /// <summary>Standalone animated weapon/prop rig: root, grip, and blade tip.</summary>
    public static RigPackage CreateWeaponProp()
    {
        var package = new RigPackage();
        int root = AddBone(package, "root", -1, Vector2.Zero, allowTranslation: true);
        int grip = AddBone(package, RigCanonicalBones.Grip, root, new Vector2(0f, 0f));
        AddBone(package, RigCanonicalBones.Tip, grip, new Vector2(0f, -110f), tip: new Vector2(0f, -18f));

        RigAttachment blade = AddCurvedPart(package, "blade", RigCanonicalBones.Grip, new Vector2(0f, -62f), 1,
            XifCurvePreset.Capsule, new Vector2(20f, 112f), new Color("#e2e8f0"));
        ApplyBladeShader(blade.Node);

        RigAttachment guard = AddCurvedPart(package, "guard", RigCanonicalBones.Grip, new Vector2(0f, -8f), 2,
            XifCurvePreset.Pill, new Vector2(38f, 12f), new Color("#f59e0b"));
        ApplyCharacterShader(guard.Node);

        RigAttachment handle = AddCurvedPart(package, "handle", RigCanonicalBones.Grip, new Vector2(0f, 16f), 0,
            XifCurvePreset.Pill, new Vector2(10f, 36f), new Color("#475569"));
        ApplyCharacterShader(handle.Node);

        package.Clips.Add(IdleClip(RigCanonicalBones.Grip, RigChannelProperty.Rotation, -0.08f, 0.08f));
        return package;
    }

    private static int AddBone(
        RigPackage package,
        string id,
        int parent,
        Vector2 offset,
        bool allowTranslation = false,
        int bend = 0,
        Vector2 tip = default)
    {
        package.Skeleton.Bones.Add(new RigBone
        {
            Id = id,
            Parent = parent,
            Rest = new Transform2D(0f, offset),
            AllowTranslation = allowTranslation,
            Bend = bend,
            Tip = tip,
        });
        return package.Skeleton.Bones.Count - 1;
    }

    private static RigAttachment AddBridged(RigPackage package, string id, string boneId, int zOrder, RigBridge bridge)
    {
        var part = new RigAttachment { BoneId = boneId, ZOrder = zOrder };
        part.Id = id;
        part.Node.Modules.Add(bridge);
        package.Add(part);
        return part;
    }

    private static void AddLimbTube(
        RigPackage package,
        string id,
        string boneA,
        string boneB,
        int zOrder,
        float startW,
        float midW,
        float endW,
        Color fill)
    {
        RigAttachment part = AddBridged(package, id, boneA, zOrder,
            RigBridge.LimbTube(boneA, boneB, fill, startW, midW, endW));
        ApplyCharacterShader(part.Node);
    }

    private static RigAttachment AddCurvedPart(
        RigPackage package,
        string id,
        string boneId,
        Vector2 offset,
        int zOrder,
        XifCurvePreset preset,
        Vector2 size,
        Color fill,
        Xif? parent = null)
    {
        var part = new RigAttachment { BoneId = boneId, Transform = new Transform2D(0f, offset), ZOrder = zOrder };
        part.Id = id;
        AddScaledPreset(part.Node, preset, size, fill);
        package.Add(part, parent);
        return part;
    }

    private static void AddScaledPreset(Xif node, XifCurvePreset preset, Vector2 size, Color fill)
    {
        int index = XifCurveEditing.AddPreset(node, preset);
        XifPolygon polygon = node.Need<XifGeometry>().Polygons[index];
        polygon.Fill = fill;
        Rect2 bounds = ArtMesh.BoundsOf(new XifGeometry { Polygons = [polygon] });
        Vector2 center = bounds.GetCenter();
        float sx = bounds.Size.X > 1e-3f ? size.X / bounds.Size.X : 1f;
        float sy = bounds.Size.Y > 1e-3f ? size.Y / bounds.Size.Y : 1f;
        for (int i = 0; i < polygon.Points.Count; i++)
        {
            Vector2 p = polygon.Points[i] - center;
            polygon.Points[i] = new Vector2(p.X * sx, p.Y * sy);
        }
    }

    private static void ApplyCharacterShader(Xif node)
    {
        if (XifShaderPresets.All.Count > 0)
            XifShaderPresets.All[0].Apply(node);
    }

    private static void ApplyVisorShader(Xif node)
    {
        foreach (XifShaderPreset preset in XifShaderPresets.All)
        {
            if (preset.Name.Contains("Visor", StringComparison.OrdinalIgnoreCase) ||
                preset.Name.Contains("Gloss", StringComparison.OrdinalIgnoreCase))
            {
                preset.Apply(node);
                return;
            }
        }
    }

    private static void ApplyBladeShader(Xif node)
    {
        foreach (XifShaderPreset preset in XifShaderPresets.All)
        {
            if (preset.Name.Contains("Blade", StringComparison.OrdinalIgnoreCase) ||
                preset.Name.Contains("Shiny", StringComparison.OrdinalIgnoreCase))
            {
                preset.Apply(node);
                return;
            }
        }
    }

    private static RigClip IdleClip(
        string bone,
        RigChannelProperty property = RigChannelProperty.Rotation,
        float start = -0.04f,
        float end = 0.04f)
    {
        var clip = new RigClip { Id = "idle", Duration = 1.6f, Loop = true };
        KeyChannel channel = RigChannels.New(RigChannelTarget.Bone, bone, property);
        channel.Keys.Add(new Keyframe { Time = 0f, Value = start });
        channel.Keys.Add(new Keyframe { Time = 0.8f, Value = end });
        channel.Keys.Add(new Keyframe { Time = 1.6f, Value = start });
        clip.Channels.Add(channel);
        return clip;
    }
}
