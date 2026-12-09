using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A material that tints an entity's white text along a line, in the entity's
/// local space. Attach it with <see cref="UiMaterial"/> to an entity with a
/// transparent fill, so only the glyphs are recoloured. The text colour still
/// supplies the alpha, so fades keep working.
/// </summary>
public static class UiTextGradient
{
    public const string Shader = "Assets/Shaders/Ui/text_gradient";

    /// <summary>
    /// Blends from <paramref name="from"/> at <paramref name="start"/> to
    /// <paramref name="to"/> at <paramref name="end"/>, clamped beyond either end.
    /// </summary>
    public static CanvasMaterial Create(Color from, Color to, Vector2 start, Vector2 end)
    {
        var material = new CanvasMaterial(Shader);
        material.Set("startColour", from);
        material.Set("endColour", to);
        material.Set("start", start);
        material.Set("end", end);
        return material;
    }
}
