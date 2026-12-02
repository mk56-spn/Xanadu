using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using static Xanadu.Logic.Animator.Starter.StarterPalette;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// The starter character's arms and legs: crimson sleeves with gold cuffs and
/// black gloves; slim black legs in tall plated boots. Each limb is a cluster
/// drawn as one, its depth following its shoulder or hip round the turn.
/// Shapes are in each bone's own space, hanging down the bone.
/// </summary>
internal static class StarterLimbs
{
    public const float ShoulderSpan = 30f;
    public const float HipSpan = 15f;

    public static void Add(StarterTurntable turntable)
    {
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
        {
            turntable.Cluster(Leg(side));
            turntable.Cluster(Arm(side));
        }
    }

    private static string Suffix(int side) => side < 0 ? "_l" : "_r";

    private static string Bone(int side, string left, string right) => side < 0 ? left : right;

    private static StarterTurnPart[] Arm(int side)
    {
        string s = Suffix(side);
        StarterTurnPart Piece(string id, string bone, List<XifPolygon> art, List<StarterTurnPart> children) => new(id + s)
        {
            Bone = bone,
            Side = side,
            SideRadius = ShoulderSpan,
            Bias = 0.5f,
            Art = art,
            Children = children,
        };

        StarterTurnPart upper = Piece("upper_arm", Bone(side, RigCanonicalBones.ShoulderL, RigCanonicalBones.ShoulderR),
            [StarterPath.At(-9.5f, -6).Bend(0, -16, 9.5f, -6).Bend(10, 24, 7, 55).To(-7, 55).Bend(-10, 24, -9.5f, -6).Shape(Coat)],
            [
                StarterKit.Shade("upper_arm_shade" + s, 2.5f, CoatShade, bow: 3f),
                StarterKit.Band("upper_arm_cap" + s, -30f, -6f, Gold, sag: 3f),
                StarterKit.Band("upper_arm_cap_line" + s, -6f, -4f, InkColour, sag: 3f),
            ]);
        StarterTurnPart fore = Piece("forearm", Bone(side, RigCanonicalBones.ArmL, RigCanonicalBones.ArmR),
            [StarterPath.At(-7, -5).To(7, -5).Bend(8, 22, 11.5f, 44).Bend(0, 47, -11.5f, 44).Bend(-8, 22, -7, -5).Shape(Coat)],
            [
                StarterKit.Shade("forearm_shade" + s, 2f, CoatShade, bow: 3f),
                StarterKit.Band("forearm_cuff" + s, 34f, 60f, Gold, sag: 1.5f),
                StarterKit.Band("forearm_cuff_line" + s, 32f, 34f, InkColour, sag: 1.5f),
            ]);
        StarterTurnPart hand = Piece("hand", Bone(side, RigCanonicalBones.HandL, RigCanonicalBones.HandR),
            [
                StarterPath.At(-5.5f, -5).To(5.5f, -5).Bend(8.5f, 6, 6.5f, 15).Bend(0, 21.5f, -6.5f, 15).Bend(-8.5f, 6, -5.5f, -5).Shape(Suit),
                StarterPath.At(-4.5f, 5).To(4.5f, 5).To(4, 10).To(-4, 10).Shape(Steel),
            ],
            [StarterKit.Shade("hand_shade" + s, 1.5f, SuitShade, bow: 2f)]);
        // The sleeve and glove are part of the arm's silhouette; the cuff overhangs the glove.
        return [upper, hand, fore];
    }

    private static StarterTurnPart[] Leg(int side)
    {
        string s = Suffix(side);
        var thigh = new StarterTurnPart("thigh" + s)
        {
            Bone = Bone(side, RigCanonicalBones.HipL, RigCanonicalBones.HipR),
            Side = side,
            SideRadius = HipSpan,
            Bias = -1f,
            Art = [StarterPath.At(-9, -8).To(9, -8).Bend(10.5f, 32, 6.5f, 78).To(-6.5f, 78).Bend(-10.5f, 32, -9, -8).Shape(Suit)],
            Children = [StarterKit.Shade("thigh_shade" + s, 2.5f, SuitShade, bow: 3f)],
        };
        var boot = new StarterTurnPart("boot" + s)
        {
            Bone = Bone(side, RigCanonicalBones.LegL, RigCanonicalBones.LegR),
            Side = side,
            SideRadius = HipSpan,
            Bias = -1f,
            Art =
            [
                StarterPath.At(-8.5f, -1).To(-3, -9).To(3, -9).To(8.5f, -1).Bend(9.5f, 34, 6.5f, 70).To(7, 76)
                    .To(-7, 76).To(-6.5f, 70).Bend(-9.5f, 34, -8.5f, -1).Shape(Leather),
            ],
            Children =
            [
                StarterKit.Shade("boot_shade" + s, 2f, InkColour with { A = 0.5f }, bow: 3f),
                StarterKit.Band("boot_stripe" + s, 20f, 25f, Coat),
                new StarterTurnPart("knee_plate" + s)
                {
                    Motion = TurnMotion.Shell,
                    Radius = 6f,
                    MinScale = 0f,
                    HideBelow = 0.1f,
                    Ink = 0f,
                    Art =
                    [
                        StarterPath.At(-7.5f, -13).To(7.5f, -13).To(6.5f, 4).To(0, 9.5f).To(-6.5f, 4).Shape(InkColour),
                        StarterPath.At(-6, -11.5f).To(6, -11.5f).To(5, 3).To(0, 7.5f).To(-5, 3).Shape(Steel),
                        StarterPath.At(1, -11.5f).To(6, -11.5f).To(5, 3).To(1, 6.5f).Shape(SteelShade),
                    ],
                },
            ],
        };
        var foot = new StarterTurnPart("foot" + s)
        {
            Bone = Bone(side, RigCanonicalBones.FootL, RigCanonicalBones.FootR),
            Motion = TurnMotion.Shell,
            Radius = 4f,
            MinScale = 1f,
            Side = side,
            SideRadius = HipSpan,
            Bias = -0.5f,
            Art = [StarterPath.At(-7, -7).To(7, -7).Bend(10, 1, 8.5f, 4).To(-8.5f, 4).Bend(-10, 1, -7, -7).Shape(Leather)],
            Views = StarterKit.TurnViews(
                [StarterPath.At(-7, -8).To(6, -8).Bend(9, -2, 14, 0.5f).Bend(17, 4, 13, 4).To(-7.5f, 4).Bend(-9, -1, -7, -8).Shape(Leather)],
                [StarterPath.At(-7, -8).To(5, -8).Bend(9, -3, 18, 0.5f).Bend(23, 4, 18, 4).To(-8, 4).Bend(-9.5f, -2, -7, -8).Shape(Leather)],
                [StarterPath.At(-7, -8).To(7, -8).To(7.5f, 4).To(-7.5f, 4).Shape(Leather)]),
            View = StarterKit.Views(0f, 0.45f, 1.15f, 2.4f),
            Children = [StarterKit.Band("sole" + s, 1.5f, 20f, InkColour)],
        };
        return [thigh, boot, foot];
    }
}
