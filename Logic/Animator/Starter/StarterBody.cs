using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using static Xanadu.Logic.Animator.Starter.StarterPalette;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// The starter character's trunk: a crimson coat open over a black bodysuit,
/// a standing gold-trimmed collar, a belt, and a long blade slung across the back.
/// Shapes are in torso-bone space (waist at the origin) unless said otherwise.
/// </summary>
internal static class StarterBody
{
    public static void Add(StarterTurntable turntable)
    {
        turntable.Cluster(BackSword());
        turntable.Cluster(CollarBack());
        turntable.Cluster(CoatTrunk());
        turntable.Cluster(WaistBelt());
        turntable.Cluster(CollarFlap("collar_l", -0.95f));
        turntable.Cluster(CollarFlap("collar_r", 0.95f));
    }

    private static StarterTurnPart CoatTrunk() => new("coat")
    {
        Bone = RigCanonicalBones.Torso,
        Motion = TurnMotion.Volume,
        DepthRatio = 0.6f,
        Art =
        [
            StarterPath.At(-12, -112).To(12, -112).Bend(25, -111, 31, -101).Bend(35, -92, 30, -76)
                .Bend(26, -56, 22, -36).Bend(18, -20, 19, -8).To(20, 6).To(-20, 6).To(-19, -8)
                .Bend(-18, -20, -22, -36).Bend(-26, -56, -30, -76).Bend(-35, -92, -31, -101).Shape(-25, -111, Coat),
        ],
        Children =
        [
            StarterKit.Shade("coat_shade", 13f, CoatShade, bow: 5f),
            StarterKit.Band("coat_shoulder_light", -140f, -104f, CoatLight, sag: 4f),
            Opening(),
            Emblem(),
        ],
    };

    /// <summary>The coat's open front: bodysuit, gold lapel edges, crossed straps and a buckle.</summary>
    private static StarterTurnPart Opening()
    {
        XifPolygon lapel = StarterPath.At(9.5f, -112).To(13.5f, -112).To(16.5f, -80).Bend(12, -50, 13.5f, -20).To(15.5f, 8)
            .To(11.5f, 8).To(9.5f, -20).Bend(8, -50, 12.5f, -80).Shape(Gold);
        return new StarterTurnPart("chest")
        {
            Motion = TurnMotion.Shell,
            Radius = 15f,
            MinScale = 0f,
            HideBelow = 0.05f,
            Masked = true,
            Ink = 0f,
            Art =
            [
                StarterPath.At(-10, -114).To(10, -114).To(13, -80).Bend(9, -50, 10, -20).To(12, 10).To(-12, 10)
                    .To(-10, -20).Bend(-9, -50, -13, -80).Shape(Suit),
                StarterPath.At(3, -114).To(10, -114).To(13, -80).Bend(9, -50, 10, -20).To(12, 10).To(5, 10)
                    .Bend(4, -50, 3, -114).Shape(SuitShade),
                StarterKit.Stroke(SuitLight, 1.2f, new(-5, -100), new(-6.5f, -88), new(-4, -78)),
                StarterKit.Stroke(SuitLight, 1.2f, new(-3, -40), new(-4, -30)),
                StarterPath.At(-13, -92).To(-9, -96).To(13, -46).To(9, -42).Shape(Leather),
                StarterPath.At(13, -92).To(9, -96).To(-13, -46).To(-9, -42).Shape(Leather),
                StarterPath.At(-4, -73).To(4, -73).To(4, -65).To(-4, -65).Shape(Steel),
                StarterPath.At(-2, -71).To(2, -71).To(2, -67).To(-2, -67).Shape(Coat),
                lapel,
                StarterPath.Mirror(lapel),
            ],
        };
    }

    /// <summary>A gold sigil on the coat's back: a blade through a broken ring.</summary>
    private static StarterTurnPart Emblem() => new("emblem")
    {
        Motion = TurnMotion.Shell,
        Phi = MathF.PI,
        Radius = 16f,
        Pivot = new Vector2(0f, -66f),
        MinScale = 0f,
        HideBelow = 0.05f,
        Masked = true,
        Ink = 0f,
        Art =
        [
            StarterPath.At(-3, -20).Bend(-17, -16, -17, 0).Bend(-17, 14, -3, 19).To(-4, 14).Bend(-12, 10, -12, 0)
                .Bend(-12, -10, -4, -15).Shape(Gold),
            StarterPath.At(3, -20).Bend(17, -16, 17, 0).Bend(17, 14, 3, 19).To(4, 14).Bend(12, 10, 12, 0)
                .Bend(12, -10, 4, -15).Shape(Gold),
            StarterPath.At(0, -26).To(2.5f, -18).To(2, 16).To(0, 26).To(-2, 16).To(-2.5f, -18).Shape(Gold),
            StarterPath.At(-7, -14).To(7, -14).To(7, -11).To(-7, -11).Shape(Gold),
            StarterPath.At(0, -4).To(3, 0).To(0, 4).To(-3, 0).Shape(CoatShade),
        ],
    };

    private static StarterTurnPart CollarBack() => new("collar_back")
    {
        Bone = RigCanonicalBones.Torso,
        Pivot = new Vector2(0f, -108f),
        Motion = TurnMotion.Shell,
        Phi = MathF.PI,
        Radius = 6f,
        MinScale = 0.8f,
        Art =
        [
            StarterPath.At(-17, 4).Bend(-21, -14, -16, -26).Bend(0, -30, 16, -26).Bend(21, -14, 17, 4).Shape(0, 0, CoatLining),
        ],
        Children = [StarterKit.Band("collar_back_trim", -40f, -24f, Gold, sag: -2f)],
    };

    /// <summary>One wing of the standing collar, flared out past the jaw.</summary>
    private static StarterTurnPart CollarFlap(string id, float phi)
    {
        XifPolygon flap = StarterPath.At(-5, 4).To(6, 4).Bend(10, -3, 16, -12).Bend(6, -10, -3, -8).Bend(-5, -3, -5, 4).Shape(Coat);
        XifPolygon trim = StarterPath.At(16, -12).Bend(6, -10, -3, -8).To(-3, -5.5f).Bend(6, -7.5f, 14, -9).Shape(Gold);
        bool left = phi < 0f;
        return new StarterTurnPart(id)
        {
            Bone = RigCanonicalBones.Torso,
            Pivot = new Vector2(0f, -110f),
            Motion = TurnMotion.Shell,
            Phi = phi,
            Radius = 13f,
            MinScale = 0.35f,
            Bias = 3f,
            Art = [left ? StarterPath.Mirror(flap) : flap, left ? StarterPath.Mirror(trim) : trim],
            Children = [StarterKit.Shade(id + "_shade", left ? -1f : 4f, CoatShade, bow: 2f)],
        };
    }

    /// <summary>The belt, on the hips: wraps over the coat's waist and the tops of its tails.</summary>
    private static StarterTurnPart WaistBelt() => new("belt")
    {
        Bone = RigCanonicalBones.Hips,
        Motion = TurnMotion.Volume,
        DepthRatio = 0.66f,
        Bias = 18.5f,
        Art = [StarterPath.At(-21, -9).Bend(0, -6, 21, -9).To(22, 3).Bend(0, 7, -22, 3).Shape(Leather)],
        Children =
        [
            StarterKit.Shade("belt_shade", 12f, InkColour with { A = 0.45f }),
            new StarterTurnPart("buckle")
            {
                Motion = TurnMotion.Shell,
                Radius = 14f,
                MinScale = 0f,
                HideBelow = 0.1f,
                Masked = true,
                Ink = 0f,
                Art =
                [
                    StarterPath.At(-6, -10).To(6, -10).To(7, 5).To(-7, 5).Shape(InkColour),
                    StarterPath.At(-5, -9).To(5, -9).To(6, 4).To(-6, 4).Shape(Gold),
                    StarterPath.At(-3, -6).To(3, -6).To(3.5f, 1).To(-3.5f, 1).Shape(GoldShade),
                    StarterPath.At(0, -5).To(2.4f, -2.5f).To(0, 0).To(-2.4f, -2.5f).Shape(Coat),
                ],
            },
        ],
    };

    /// <summary>A long single-edged blade across the back, drawn as seen from behind: hilt over the right shoulder.</summary>
    private static StarterTurnPart BackSword()
    {
        var pommel = new Vector2(30f, -142f);
        var tip = new Vector2(-46f, 62f);
        Vector2 dir = Vector2.Normalize(tip - pommel);
        var side = new Vector2(-dir.Y, dir.X);
        Vector2 At(float along, float across) => pommel + dir * along + side * across;
        float length = Vector2.Distance(pommel, tip);
        const float guardAt = 34f;

        XifPolygon Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color colour) =>
            StarterPath.At(a.X, a.Y).To(b.X, b.Y).To(c.X, c.Y).To(d.X, d.Y).Shape(colour);

        List<XifPolygon> art =
        [
            Quad(At(guardAt, -6.5f), At(length - 26f, -6.5f), At(length, 2f), At(guardAt, 7f), Blade),
            Quad(At(guardAt, 3.5f), At(length - 6f, 3.5f), At(length, 2f), At(guardAt, 7f), BladeEdge),
            Quad(At(guardAt + 4f, 5.2f), At(length - 10f, 5.2f), At(length - 4f, 4.2f), At(guardAt + 4f, 6.2f), Glow),
            Quad(At(guardAt + 6f, -3.5f), At(length - 40f, -3.5f), At(length - 40f, -2.2f), At(guardAt + 6f, -2.2f), BladeEdge with { A = 0.6f }),
            Quad(At(4f, -3.6f), At(guardAt, -3.6f), At(guardAt, 3.6f), At(4f, 3.6f), Leather),
            Quad(At(guardAt - 3f, -10f), At(guardAt + 3f, -10f), At(guardAt + 3f, 10f), At(guardAt - 3f, 10f), Gold),
            Quad(At(0f, -4.5f), At(5f, -4.5f), At(5f, 4.5f), At(0f, 4.5f), Gold),
        ];
        for (float a = 9f; a < guardAt - 4f; a += 5.5f)
            art.Add(Quad(At(a, -3.6f), At(a + 2.2f, -3.6f), At(a + 3.4f, 3.6f), At(a + 1.2f, 3.6f), Coat));

        // The silhouette first: the blade and hilt as one outline, for the ink under it.
        XifPolygon outline = StarterPath.At(At(0f, -4.5f).X, At(0f, -4.5f).Y)
            .To(At(guardAt - 3f, -4.5f).X, At(guardAt - 3f, -4.5f).Y).To(At(guardAt - 3f, -10f).X, At(guardAt - 3f, -10f).Y)
            .To(At(guardAt + 3f, -10f).X, At(guardAt + 3f, -10f).Y).To(At(guardAt + 3f, -6.5f).X, At(guardAt + 3f, -6.5f).Y)
            .To(At(length - 26f, -6.5f).X, At(length - 26f, -6.5f).Y).To(At(length, 2f).X, At(length, 2f).Y)
            .To(At(guardAt + 3f, 7f).X, At(guardAt + 3f, 7f).Y).To(At(guardAt + 3f, 10f).X, At(guardAt + 3f, 10f).Y)
            .To(At(guardAt - 3f, 10f).X, At(guardAt - 3f, 10f).Y).To(At(guardAt - 3f, 4.5f).X, At(guardAt - 3f, 4.5f).Y)
            .To(At(0f, 4.5f).X, At(0f, 4.5f).Y).Shape(InkColour);
        art.Insert(0, outline);

        return new StarterTurnPart("sword")
        {
            Bone = RigCanonicalBones.Torso,
            Motion = TurnMotion.Shell,
            Phi = MathF.PI,
            Radius = 24f,
            MinScale = 0.15f,
            Mirror = true,
            Art = art,
        };
    }
}
