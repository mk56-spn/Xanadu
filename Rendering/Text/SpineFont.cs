using Xanadu.Rendering.Spine;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The Spine's font (<c>Systems/engine/text.xs</c>): printable ASCII of the mono face as distance fields, one cell a
/// character in a strip, white with the field in alpha. A host uploads it once a world; the cell's numbers are said
/// again in text.xs.
/// </summary>
internal static class SpineFont
{
    /// <summary>The strip's texture name on the bridge, and the scalar its bindless index goes in.</summary>
    public const string Texture = "engine.text.font", Scalar = "textFont";

    private const int First = ' ', Count = 95, Em = 40;
    private const int Advance = 24, Line = 53, Baseline = 41, Spread = 16;
    private const int CellWidth = Advance + 2 * Spread, CellHeight = Line + 2 * Spread;

    public static SpineFontStrip Bake(FontFace mono)
    {
        int width = CellWidth * Count;
        byte[] rgba = new byte[width * CellHeight * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;

        for (int i = 0; i < Count; i++)
        {
            GlyphBitmap field = mono.RenderField(First + i, Em, Spread);
            for (int y = 0; y < field.Height; y++)
            {
                int row = Spread + Baseline - field.Top + y;
                for (int x = 0; x < field.Width; x++)
                {
                    int column = Spread + field.Left + x;
                    if (row >= 0 && row < CellHeight && column >= 0 && column < CellWidth)
                        rgba[(row * width + i * CellWidth + column) * 4 + 3] = field.Coverage[y * field.Width + x];
                }
            }
        }

        return new SpineFontStrip(rgba, width, CellHeight);
    }
}
