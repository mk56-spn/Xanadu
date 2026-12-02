using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using static Xanadu.Logic.Animator.Starter.StarterPalette;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// The starter character's head: a face drawn in four views with its features
/// sliding round the skull, under a mane of silver spikes that orbit with it.
/// Every shape is in head space with the skull's centre at the origin.
/// </summary>
internal static class StarterHead
{
    /// <summary>Where the skull's centre sits on the head bone.</summary>
    private static readonly Vector2 Centre = new(0f, -30f);

    private const float Skull = 22f;
    private const float EyeTurn = 0.43f;

    public static void Add(StarterTurntable turntable)
    {
        turntable.Cluster(BackMass());
        turntable.Cluster(Neck(), Face());
        turntable.Cluster(Cap());
        foreach (StarterTurnPart lock_ in SideLocks())
            turntable.Cluster(lock_);
        foreach (StarterTurnPart spike in Crown())
            turntable.Cluster(spike);
        foreach (StarterTurnPart spike in Fringe())
            turntable.Cluster(spike);
    }

    private static StarterTurnPart Face()
    {
        List<XifPolygon> front =
        [
            StarterPath.At(0, -25).Bend(21, -25, 22, -4).Bend(22.5f, 7, 18, 13).To(8, 23.5f)
                .Bend(3.5f, 27.5f, 0, 27.5f).Bend(-3.5f, 27.5f, -8, 23.5f).To(-18, 13)
                .Bend(-22.5f, 7, -22, -4).Shape(-21, -25, Skin),
        ];
        List<XifPolygon> threeQuarter =
        [
            StarterPath.At(1, -25).Bend(-21, -25, -22, -3).Bend(-22, 9, -14, 14).To(5, 25)
                .Bend(9.5f, 28, 12.5f, 23.5f).To(19, 13).Bend(21.5f, 9, 21, 4)
                .Bend(23.5f, -2, 22, -8).Shape(22, -25, Skin),
        ];
        List<XifPolygon> profile =
        [
            StarterPath.At(-1, -25).Bend(-23, -25, -23, -3).Bend(-23, 9, -12, 14).To(7, 24.5f)
                .Bend(13, 27.5f, 15.5f, 22.5f).To(15.5f, 19.5f).To(18.5f, 16.5f).To(18, 15)
                .To(24.5f, 11).To(21, 4).Bend(22.5f, -2, 21.5f, -8).Shape(22.5f, -25, Skin),
        ];
        List<XifPolygon> back =
        [
            StarterPath.At(0, -25).Bend(22, -25, 22, -3).Bend(22, 10, 13, 16).Bend(0, 21, -13, 16)
                .Bend(-22, 10, -22, -3).Shape(-22, -25, Skin),
        ];
        return new StarterTurnPart("face")
        {
            Bone = RigCanonicalBones.Head,
            Pivot = Centre,
            Bias = 2f,
            Art = front,
            Views = StarterKit.TurnViews(threeQuarter, profile, back),
            View = StarterKit.Views(0f, 0.3f, 1.05f, 2.0f),
            Children =
            [
                StarterKit.Shade("face_shade", 11f, SkinShade, bow: 3f),
                HairShadow(),
                Eye("eye_r", EyeTurn),
                Eye("eye_l", -EyeTurn),
                Brow("brow_r", EyeTurn),
                Brow("brow_l", -EyeTurn),
                Feature("blush_r", 0.62f, 21f, 9.5f, StarterPath.Ellipse(0, 0, 4.5f, 1.6f, Blush)),
                Feature("blush_l", -0.62f, 21f, 9.5f, StarterPath.Ellipse(0, 0, 4.5f, 1.6f, Blush)),
                Feature("nose", 0.02f, 22.5f, 11f, StarterKit.Stroke(SkinShade, 1.3f, new(0.6f, -2.5f), new(1.4f, 0.8f), new(-0.6f, 1.6f))),
                Feature("mouth", 0f, 20f, 19.5f, StarterKit.Stroke(Lip, 1.1f, new(-2.8f, 0.2f), new(0f, -0.3f), new(2.6f, 0.4f))),
            ],
        };
    }

    /// <summary>The fringe's jagged shadow cast across the forehead.</summary>
    private static StarterTurnPart HairShadow() => new("hair_shadow")
    {
        Masked = true,
        Ink = 0f,
        Art =
        [
            StarterPath.At(-30, -30).To(30, -30).To(30, -6).To(19, -9).To(14, -1).To(9, -8).To(4, 2)
                .To(-1, -8).To(-6, 0).To(-11, -9).To(-16, -2).To(-20, -9).To(-30, -6).Shape(SkinShade),
        ],
    };

    private static StarterTurnPart Feature(string id, float phi, float radius, float y, XifPolygon art) => new(id)
    {
        Motion = TurnMotion.Shell,
        Phi = phi,
        Radius = radius,
        Pivot = new Vector2(0f, y),
        MinScale = 0f,
        HideBelow = 0.15f,
        Masked = true,
        Ink = 0f,
        Art = [art],
    };

    /// <summary>A sharp, narrowed eye: white, a two-tone iris with its catchlights, and a heavy upper lash.</summary>
    private static StarterTurnPart Eye(string id, float phi)
    {
        bool right = phi > 0f;
        XifPolygon Side(XifPolygon shape) => right ? shape : StarterPath.Mirror(shape);
        return new StarterTurnPart(id)
        {
            Motion = TurnMotion.Shell,
            Phi = phi,
            Radius = Skull,
            Pivot = new Vector2(0f, 1f),
            MinScale = 0f,
            HideBelow = 0.08f,
            Masked = true,
            Ink = 0f,
            Art = [Side(StarterPath.At(-5, 1.2f).Bend(-0.5f, -4.5f, 6, -2.4f).Bend(6, 3.6f, 0.5f, 4.4f).Shape(-4, 4.2f, Sclera))],
            Children =
            [
                new StarterTurnPart(id + "_iris")
                {
                    Masked = true,
                    Ink = 0f,
                    Art =
                    [
                        Side(StarterPath.Ellipse(0.9f, 0.9f, 3.4f, 4.4f, IrisDeep)),
                        Side(StarterPath.Ellipse(0.9f, 2.0f, 2.7f, 3.1f, Iris)),
                        Side(StarterPath.Ellipse(0.9f, 0.6f, 1.3f, 2.2f, InkColour)),
                        Side(StarterPath.Ellipse(-0.5f, -0.9f, 1.1f, 1.1f, Sclera)),
                        Side(StarterPath.Ellipse(2.3f, 3.1f, 0.6f, 0.6f, Glow)),
                    ],
                },
                new StarterTurnPart(id + "_lash")
                {
                    Ink = 0f,
                    Art =
                    [
                        Side(StarterPath.At(-5.8f, 1.6f).Bend(-1.2f, -5.6f, 5.6f, -3.4f).To(8.6f, -4.8f).To(6.6f, -1.4f)
                            .Bend(0, -3.2f, -5.8f, 1.6f).Shape(InkColour)),
                        Side(StarterKit.Stroke(InkColour, 0.8f, new(-2.5f, 4.6f), new(1.5f, 4.9f), new(4.8f, 3.4f))),
                    ],
                },
            ],
        };
    }

    /// <summary>A sharp brow sloping down to the nose: a set, determined look.</summary>
    private static StarterTurnPart Brow(string id, float phi)
    {
        XifPolygon brow = StarterPath.At(-5.5f, 1.2f).Bend(0, -2.6f, 6.5f, -3.2f).To(5.8f, -1.6f).Bend(0, -0.8f, -5.5f, 2.6f).Shape(InkColour);
        return Feature(id, phi, Skull, -8.5f, phi > 0f ? brow : StarterPath.Mirror(brow));
    }

    private static StarterTurnPart Neck() => new("neck")
    {
        Bone = RigCanonicalBones.Head,
        Pivot = Centre,
        Motion = TurnMotion.Volume,
        DepthRatio = 0.9f,
        Art = [StarterPath.At(-6.5f, 8).To(6.5f, 8).To(7.5f, 40).To(-7.5f, 40).Shape(Skin)],
        Children = [StarterKit.Shade("neck_shade", -8f, SkinShade, top: -100f, bottom: 100f), StarterKit.Band("neck_under_chin", 10f, 24f, SkinShade, sag: 3f)],
    };

    private static StarterTurnPart Cap() => new("hair_cap")
    {
        Bone = RigCanonicalBones.Head,
        Pivot = Centre,
        Bias = 3f,
        Art =
        [
            StarterPath.At(-23.5f, 2).To(-25, -12).To(-34, -16).To(-25, -21).To(-29, -33).To(-16, -29).To(-12, -43)
                .To(-3, -32).To(7, -46).To(10, -32).To(23, -39).To(20, -27).To(33, -27).To(24, -17).To(34, -8)
                .To(24, -5).To(23.5f, 2).Bend(22, -8, 14, -13).Bend(0, -17, -14, -13).Shape(-22, -8, Hair),
        ],
        Children =
        [
            new StarterTurnPart("hair_cap_shade")
            {
                Masked = true,
                Ink = 0f,
                Art =
                [
                    StarterPath.At(9, -50).To(60, -50).To(60, 10).To(12, 10).To(15, -6).To(8, -14).To(14, -24).To(5, -33).Shape(HairShade),
                    StarterPath.At(-30, -20).To(-24, -22).To(-28, -33).To(-17, -30).To(-21, -24).To(-26, -18).Shape(HairShade),
                ],
            },
            new StarterTurnPart("hair_cap_shine")
            {
                Masked = true,
                Ink = 0f,
                Art =
                [
                    StarterPath.At(-20, -21).To(-14, -24).To(-11, -20).To(-6, -25).To(-2, -21).To(3, -26).To(6, -22)
                        .To(5, -19).To(1, -16.5f).To(-3, -19).To(-7, -15.5f).To(-11, -18).To(-16, -15).Shape(HairShine),
                ],
            },
        ],
    };

    private static StarterTurnPart BackMass() => new("hair_back")
    {
        Bone = RigCanonicalBones.Head,
        Pivot = Centre,
        Motion = TurnMotion.Shell,
        Phi = MathF.PI,
        Radius = 9f,
        MinScale = 0.85f,
        Art =
        [
            StarterPath.At(-25, -6).Bend(-29, -35, 0, -36).Bend(29, -35, 25, -6).To(29, 22).To(23, 16).To(22, 42)
                .To(15, 31).To(10, 56).To(3, 38).To(-3, 58).To(-9, 35).To(-15, 48).To(-19, 20).To(-27, 28).Shape(Hair),
        ],
        Children =
        [
            new StarterTurnPart("hair_back_shade")
            {
                Masked = true,
                Ink = 0f,
                Art =
                [
                    StarterPath.At(6, -40).To(60, -40).To(60, 80).To(14, 80).To(8, 30).To(13, 12).To(5, -6).To(10, -22).Shape(HairShade),
                    StarterPath.At(-12, 80).To(-8, 20).To(-4, 6).To(-3, 24).To(0, 80).Shape(HairShade),
                    StarterPath.At(-60, 80).To(-60, 34).To(-40, 30).To(-28, 18).To(-22, 34).To(-16, 26).To(-10, 40)
                        .To(-4, 32).To(2, 44).To(8, 30).To(14, 42).To(20, 26).To(60, 30).To(60, 80).Shape(HairDeep),
                ],
            },
            new StarterTurnPart("hair_back_strands")
            {
                Masked = true,
                Ink = 0f,
                Art =
                [
                    StarterKit.Stroke(HairDeep, 1.3f, new(-14, -24), new(-17, 4), new(-15, 30)),
                    StarterKit.Stroke(HairDeep, 1.3f, new(-3, -30), new(-6, 6), new(-3, 36)),
                    StarterKit.Stroke(HairDeep, 1.3f, new(14, -26), new(16, 2), new(10, 34)),
                ],
            },
        ],
    };

    private static IEnumerable<StarterTurnPart> Fringe()
    {
        (float Phi, float Dx, float Length, float Width, float Curl)[] spikes =
        [
            (-0.8f, -5f, 13f, 10f, -0.08f), (0.8f, 5f, 13f, 10f, 0.08f),
            (-0.5f, -3f, 13f, 10f, -0.06f), (0.5f, 3f, 12f, 10f, 0.07f),
            (0.05f, 2f, 19f, 9f, 0.04f),
        ];
        foreach ((float phi, float dx, float length, float width, float curl) in spikes)
            yield return Lock($"fringe_{Name(phi)}", phi, 21f, -17f, new(dx, length), width, curl, TurnMotion.Shell, 0.45f);
    }

    private static IEnumerable<StarterTurnPart> SideLocks()
    {
        yield return Lock("lock_l", -1.32f, 19f, -9f, new(-4f, 42f), 11f, -0.05f, TurnMotion.Shell, 0.5f);
        yield return Lock("lock_r", 1.32f, 19f, -9f, new(4f, 42f), 11f, 0.05f, TurnMotion.Shell, 0.5f);
    }

    private static IEnumerable<StarterTurnPart> Crown()
    {
        (float Phi, Vector2 Tip, float Width, float Radius, float Y)[] spikes =
        [
            (-2.3f, new(-17f, 4f), 12f, 13f, -16f), (2.3f, new(17f, 4f), 12f, 13f, -16f),
            (-1.8f, new(-17f, 16f), 11f, 16f, -6f), (1.8f, new(17f, 16f), 11f, 16f, -6f),
        ];
        foreach ((float phi, Vector2 tip, float width, float radius, float y) in spikes)
            yield return Lock($"crown_{Name(phi)}", phi, radius, y, tip, width, 0f, TurnMotion.Radial, 0.3f, bias: -12f);
    }

    private static string Name(float phi) => phi < 0f ? $"l{(int)MathF.Round(-phi * 100f)}" : $"r{(int)MathF.Round(phi * 100f)}";

    private static StarterTurnPart Lock(string id, float phi, float radius, float y, Vector2 tip, float width, float curl, TurnMotion motion,
        float minScale, float bias = 4f) =>
        new(id)
        {
            Bone = RigCanonicalBones.Head,
            Pivot = new Vector2(0f, Centre.Y + y),
            Motion = motion,
            Phi = phi,
            Radius = radius,
            MinScale = minScale,
            Bias = bias,
            Art = [StarterPath.Spike(Vector2.Zero, tip, width, curl, Hair)],
            Children = [StarterKit.Shade(id + "_shade", tip.X * 0.25f + 1f, HairShade, bow: 2f)],
        };
}
