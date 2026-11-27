namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// How a drawn primitive follows its box when the box it shows in isn't the one it was drawn against (Docs/render-graph.md
/// "Drawings against their box"): the GPU's <c>expand</c> moves or stretches it by the difference. <see cref="Auto"/>:
/// each edge (a triangle: each corner) follows the third of the box it was drawn in, so a fill or border spanning the
/// box stretches, padding kept, and something small moves whole; glyphs move whole by their centre. <see cref="At"/>
/// moves it with one point of the box, unstretched: text, which must move as a whole.
/// </summary>
public static class CanvasAnchor
{
    public const uint Auto = 0;

    private const uint Fixed = 1u << 31;

    /// <summary>Moves with this point of the box: (0, 0) its top left, (1, 1) its bottom right.</summary>
    public static uint At(Vector2 point) =>
        Fixed | Byte(point.X) | Byte(point.Y) << 8;

    private static uint Byte(float v) => (uint)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
