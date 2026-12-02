using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>How a turntable part moves as the body turns about its upright axis.</summary>
internal enum TurnMotion
{
    /// <summary>Stays put: a ball, or anything that rides a bone the turn already moves.</summary>
    Fixed,

    /// <summary>A column with an elliptical cross-section: narrows to its depth as it turns side-on.</summary>
    Volume,

    /// <summary>Sits on a ring round the axis (a lock of hair, a coat panel, an eye): slides round it and foreshortens.</summary>
    Shell,

    /// <summary>
    /// A shell that sticks straight out from the axis (a spike of hair): its
    /// width follows its sideways reach, so it always points away from the head.
    /// </summary>
    Radial,
}

/// <summary>Which view of a part shows at a turn angle, and whether mirrored.</summary>
internal readonly record struct TurnView(int Art, bool Flip, bool Visible = true);

/// <summary>
/// One piece of the starter character, authored as seen from the front, with
/// where it sits in 3D round the body's axis. <see cref="StarterTurntable"/>
/// turns that into parts, ink and keys.
/// </summary>
internal sealed class StarterTurnPart(string id)
{
    public string Id { get; } = id;

    /// <summary>The bone a top-level part rides; children ride their parent part.</summary>
    public string Bone { get; init; } = "";

    /// <summary>Where the part's origin sits, in its bone's (or parent part's) space, at the front view.</summary>
    public Vector2 Pivot { get; init; }

    public TurnMotion Motion { get; init; } = TurnMotion.Fixed;

    /// <summary>A shell's angle round the axis, 0 facing the viewer, positive towards screen right.</summary>
    public float Phi { get; init; }

    /// <summary>A shell's distance from the axis.</summary>
    public float Radius { get; init; }

    /// <summary>A shell's narrowest width share when side-on, so cloth and hair never vanish to a line.</summary>
    public float MinScale { get; init; } = 0.2f;

    /// <summary>A shell seen from behind is mirrored rather than only narrowed (flat things: a blade, a panel).</summary>
    public bool Mirror { get; init; }

    /// <summary>A shell hides once its facing (cos of its angle to the viewer) drops below this.</summary>
    public float HideBelow { get; init; } = -2f;

    /// <summary>A volume's depth over its width.</summary>
    public float DepthRatio { get; init; } = 1f;

    /// <summary>Added to the depth the draw order is sorted by.</summary>
    public float Bias { get; init; }

    /// <summary>-1 for a left limb, 1 for a right one: its depth follows its shoulder or hip round the turn.</summary>
    public int Side { get; init; }

    /// <summary>How far the shoulder or hip of a <see cref="Side"/> limb sits from the axis.</summary>
    public float SideRadius { get; init; }

    /// <summary>Line weight drawn under a top-level part's silhouette (its first shape); 0 for none.</summary>
    public float Ink { get; init; } = StarterPalette.Line;

    /// <summary>A child clipped to the part above it, colouring inside its lines.</summary>
    public bool Masked { get; init; }

    /// <summary>The part's own art: the first shape is its silhouette.</summary>
    public List<XifPolygon> Art { get; init; } = [];

    /// <summary>Other views the part switches to, picked by <see cref="View"/>.</summary>
    public List<List<XifPolygon>> Views { get; init; } = [];

    /// <summary>The view at a turn angle (wrapped to -pi..pi); null for always its own art.</summary>
    public Func<float, TurnView>? View { get; init; }

    public List<StarterTurnPart> Children { get; init; } = [];

    /// <summary>Where the part is, how wide, how near and whether shown, at turn angle <paramref name="theta"/>.</summary>
    public TurnState At(float theta)
    {
        float x = Pivot.X, scale = 1f, depth = Bias;
        bool visible = true;
        switch (Motion)
        {
            case TurnMotion.Volume:
                (float s, float c) = MathF.SinCos(theta);
                scale = MathF.Sqrt(c * c + DepthRatio * DepthRatio * s * s);
                break;
            case TurnMotion.Radial:
                (float rs, float rc) = MathF.SinCos(Phi + theta);
                x += Radius * rs;
                depth += Radius * rc;
                float reach = rs / MathF.Max(MathF.Abs(MathF.Sin(Phi)), 0.3f);
                scale = MathF.CopySign(Math.Clamp(MathF.Abs(reach), MinScale, 1.25f), reach * MathF.Sign(MathF.Sin(Phi) + 1e-6f));
                break;
            case TurnMotion.Shell:
                (float sin, float cos) = MathF.SinCos(Phi + theta);
                x += Radius * sin;
                depth += Radius * cos;
                float width = MathF.Max(MathF.Abs(cos), MinScale);
                scale = Mirror && cos < 0f ? -width : width;
                visible = cos >= HideBelow;
                break;
        }
        if (Side != 0)
            depth += -Side * SideRadius * MathF.Sin(theta);

        int art = 0;
        if (View is not null)
        {
            TurnView view = View(Wrap(theta));
            art = view.Art;
            if (view.Flip)
                scale = -scale;
            visible &= view.Visible;
        }
        return new TurnState(x, scale, depth, visible, art);
    }

    public static float Wrap(float angle)
    {
        float a = MathF.IEEERemainder(angle, MathF.Tau);
        return a <= -MathF.PI ? a + MathF.Tau : a;
    }
}

/// <summary>A part at one turn angle.</summary>
internal readonly record struct TurnState(float X, float ScaleX, float Depth, bool Visible, int Art);
