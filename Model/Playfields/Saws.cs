using Xanadu.Core.Items;
using Xanadu.Model.Ecs.Components;

namespace Xanadu.Model.Playfields;

/// <summary>A saw's shape and look: one fixed size of disc that cuts the body's box anywhere it overlaps it.</summary>
public static class Saws
{
    /// <summary>The shader that draws a saw's look.</summary>
    public const string Shader = "Assets/Shaders/Game/saw";

    /// <summary>Every saw's radius, playfield units: across, a little under the body's height.</summary>
    public const float Radius = 80f;

    /// <summary>How far the glow reaches past the teeth, as a share of the radius.</summary>
    private const float GlowRoom = 1.4f;

    /// <summary>
    /// What every saw looks like: a quad with room round the teeth for the
    /// glow, drawn by <see cref="Shader"/>. Centred on the saw; drawn by XifDrawer.
    /// </summary>
    public static Xif Look => _look ??= ItemLooks.Quad("saw", Shader, Radius * GlowRoom, new()
    {
        ["saw_radius"] = [Radius],
        ["saw_hue"] = [PlayfieldColors.SawColor.R, PlayfieldColors.SawColor.G, PlayfieldColors.SawColor.B, 1f],
    });

    private static Xif? _look;

    /// <summary>Whether <paramref name="saw"/> touches the body's box centred at <paramref name="body"/>.</summary>
    public static bool Cuts(in Saw saw, Vector2 body)
    {
        Vector2 half = new(PlayRules.BodyWidth / 2f, PlayRules.BodyHeight / 2f);
        Vector2 nearest = Vector2.Clamp(saw.Position, body - half, body + half);
        return Vector2.DistanceSquared(nearest, saw.Position) <= Radius * Radius;
    }
}
