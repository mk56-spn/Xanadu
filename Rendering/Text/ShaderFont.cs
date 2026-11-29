using System.Runtime.InteropServices;
using Xanadu.Core.Rendering;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The font shaders write with (<c>xanadu.text</c>): printable ASCII of the mono face as distance
/// fields, one fixed cell each, packed four texels to a uint in the global <c>fontField</c>.
/// The cell's numbers are said again in <c>text.slang</c>.
/// </summary>
internal static class ShaderFont
{
    private const int First = ' ', Count = 95;

    /// <summary>The font's size in texels: the mono advance is 0.6 of it, so 24.</summary>
    private const int Em = 40;

    /// <summary>A line's advance and height, the baseline down from its top, and the room round it for the field.</summary>
    private const int Advance = 24, Line = 53, Baseline = 41, Spread = 16;

    private const int CellWidth = Advance + 2 * Spread, CellHeight = Line + 2 * Spread;

    public static void Declare(FontFace mono)
    {
        ShaderGlobal global = ShaderGlobals.Declare("fontField", sizeof(uint));
        if (global.Count > 0)
            return;

        // Zero is as far outside as the field reaches.
        byte[] field = new byte[Count * CellWidth * CellHeight];
        for (int i = 0; i < Count; i++)
            Blit(mono.RenderField(First + i, Em, Spread), field.AsSpan(i * CellWidth * CellHeight, CellWidth * CellHeight));
        global.Write<uint>(MemoryMarshal.Cast<byte, uint>(field));
    }

    private static void Blit(GlyphBitmap glyph, Span<byte> cell)
    {
        for (int y = 0; y < glyph.Height; y++)
        {
            int row = Spread + Baseline - glyph.Top + y;
            for (int x = 0; x < glyph.Width; x++)
            {
                int column = Spread + glyph.Left + x;
                if (row >= 0 && row < CellHeight && column >= 0 && column < CellWidth)
                    cell[row * CellWidth + column] = glyph.Coverage[y * glyph.Width + x];
            }
        }
    }
}
