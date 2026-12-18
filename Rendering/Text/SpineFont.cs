using Xanadu.Spine;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The Spine's font (<c>engine/text.xs</c>): printable ASCII of the mono face as distance fields, one cell a
/// character in a strip, white with the field in alpha. Reuses the cells already baked (and disk-cached) by
/// <see cref="ShaderFont"/> so boot never renders the same 95 SDFs twice.
/// </summary>
internal static class SpineFont
{
    private const int Count = 95;
    private const int Advance = 24, Line = ShaderFont.Line, Spread = ShaderFont.Spread;
    private const int CellWidth = Advance + 2 * Spread, CellHeight = Line + 2 * Spread;

    public static SpineFontStrip Bake()
    {
        int width = CellWidth * Count;
        byte[] rgba = new byte[width * CellHeight * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;

        for (int i = 0; i < Count; i++)
        {
            ReadOnlySpan<byte> cell = ShaderFont.MonoCell(i);
            for (int row = 0; row < CellHeight; row++)
            {
                int srcRow = row * ShaderFont.CellWidth;
                int dstRow = (row * width + i * CellWidth) * 4 + 3;
                for (int col = 0; col < CellWidth; col++)
                    rgba[dstRow + col * 4] = cell[srcRow + col];
            }
        }

        return new SpineFontStrip(rgba, width, CellHeight);
    }
}
