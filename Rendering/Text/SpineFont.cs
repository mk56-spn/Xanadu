using Xanadu.Spine;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The Spine's font (<c>engine/text.xs</c>): printable ASCII as distance fields, one cell a character, the sans face
/// in the strip's top row and the mono face in the bottom one, white with the field in alpha. The mono row goes on with
/// the characters past ASCII that code is written with (<see cref="SpineFontStrip.Extras"/>). Every texel of a sans
/// cell carries that character's advance in red, in quarter texels at the em, so the GPU lays proportional lines out
/// with a single texel load. Reuses the cells already baked (and disk-cached) by <see cref="ShaderFont"/> so boot
/// never renders the same SDFs twice.
/// </summary>
internal static class SpineFont
{
    private const int Ascii = 95, Count = Ascii + SpineFontStrip.ExtraCount;
    private const int CellWidth = ShaderFont.CellWidth, CellHeight = ShaderFont.CellHeight;

    /// <summary>Advances are kept in quarter texels so the widest (44) still fits a byte.</summary>
    private const float AdvanceSteps = 4;

    public static SpineFontStrip Bake()
    {
        int width = CellWidth * Count;
        byte[] rgba = new byte[width * CellHeight * 2 * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;

        for (int i = 0; i < Ascii; i++)
        {
            byte advance = (byte)Math.Clamp(MathF.Round(ShaderFont.SansAdvance(i) * AdvanceSteps), 1, 255);
            Blit(rgba, width, i, 0, ShaderFont.SansCell(i), advance);
            Blit(rgba, width, i, CellHeight, ShaderFont.MonoCell(i), 255);
        }
        for (int i = 0; i < SpineFontStrip.ExtraCount; i++)
            Blit(rgba, width, Ascii + i, CellHeight, ShaderFont.MonoField(SpineFontStrip.Extras[i]), 255);

        return new SpineFontStrip(rgba, width, CellHeight * 2);
    }

    private static void Blit(byte[] rgba, int width, int index, int top, ReadOnlySpan<byte> cell, byte red)
    {
        for (int row = 0; row < CellHeight; row++)
        {
            int dstRow = ((top + row) * width + index * CellWidth) * 4;
            for (int col = 0; col < CellWidth; col++)
            {
                rgba[dstRow + col * 4] = red;
                rgba[dstRow + col * 4 + 3] = cell[row * CellWidth + col];
            }
        }
    }
}
