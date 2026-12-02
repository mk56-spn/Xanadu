using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using static Xanadu.Logic.Animator.Starter.StarterPalette;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// The coat's long skirt: panels hung round the hips that slide and
/// foreshorten as the body turns, showing their dark lining when seen from
/// inside. Shapes are in hips-bone space, hanging down from the belt.
/// </summary>
internal static class StarterCoat
{
    private const float Ring = 19f;
    private const float Top = -4f;

    private enum Hem
    {
        Swallow,
        Point,
        Slant,
    }

    public static void Add(StarterTurntable turntable)
    {
        turntable.Cluster(Panel("tail_back", MathF.PI, 40f, 70f, 132f, Hem.Swallow));
        turntable.Cluster(Panel("tail_back_l", -2.45f, 26f, 42f, 118f, Hem.Point));
        turntable.Cluster(Panel("tail_back_r", 2.45f, 26f, 42f, 118f, Hem.Point));
        turntable.Cluster(Panel("tail_side_l", -1.75f, 24f, 36f, 104f, Hem.Point));
        turntable.Cluster(Panel("tail_side_r", 1.75f, 24f, 36f, 104f, Hem.Point));
        turntable.Cluster(Panel("tail_front_l", -1.32f, 15f, 24f, 92f, Hem.Slant));
        turntable.Cluster(Panel("tail_front_r", 1.32f, 15f, 24f, 92f, Hem.Slant));
    }

    private static StarterTurnPart Panel(string id, float phi, float top, float bottom, float length, Hem hem)
    {
        float t = top * 0.5f, b = bottom * 0.5f;
        StarterPath path = StarterPath.At(-t, Top).To(t, Top).Bend(t + 2f, length * 0.5f, b, length);
        path = hem switch
        {
            Hem.Swallow => path.To(b * 0.35f, length - 4f).To(0f, length - 26f).To(-b * 0.35f, length - 4f).To(-b, length),
            Hem.Point => path.To(0f, length + 10f).To(-b, length),
            _ => path.To(-b, length - 18f),
        };
        XifPolygon outline = path.Bend(-t - 2f, length * 0.5f, -t, Top).Shape(Coat);
        // The front panels drawn for the right side; the left is its mirror.
        if (phi < 0f && hem == Hem.Slant)
            outline = StarterPath.Mirror(outline);

        List<XifPolygon> outside =
        [
            outline,
            StarterKit.Stroke(CoatShade, 1.3f, new(-b * 0.3f, length * 0.35f), new(-b * 0.36f, length * 0.7f), new(-b * 0.4f, length * 0.92f)),
            StarterKit.Stroke(CoatShade, 1.1f, new(b * 0.25f, length * 0.5f), new(b * 0.3f, length * 0.8f)),
        ];
        List<XifPolygon> inside = StarterKit.Recolour(outside, colour => colour == Coat ? CoatLining : CoatLiningShade);

        return new StarterTurnPart(id)
        {
            Bone = RigCanonicalBones.Hips,
            Pivot = Vector2.Zero,
            Motion = TurnMotion.Shell,
            Phi = phi,
            Radius = Ring,
            MinScale = 0.22f,
            Mirror = true,
            Art = outside,
            Views = [inside],
            View = theta => new TurnView(MathF.Cos(phi + theta) < 0f ? 1 : 0, false),
            Children =
            [
                StarterKit.Shade(id + "_shade", b * 0.25f, CoatShade, bow: 6f),
                StarterKit.Band(id + "_hem", length - 9f, length + 40f, Gold, sag: 0f),
                StarterKit.Band(id + "_hem_line", length - 12f, length - 9f, InkColour, sag: 0f),
            ],
        };
    }
}
