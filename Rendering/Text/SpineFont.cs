using System.Collections.Generic;
using Xanadu.Spine;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The Spine's font (<c>engine/text.xs</c>): one cell a character, a row of cells a face (<see cref="Kinds"/>), each printable
/// ASCII and then a few characters past it (<see cref="SpineFontStrip.Extras"/>). RGB holds a character's multi-channel field
/// (<see cref="MsdfGlyph"/>), alpha its plain one. Below the cells is one row of texels a face, which holds each character's
/// advance (whole texels in red, 256ths in green) and where its stem stands (<see cref="GlyphOutline.Stem"/>, in fifths in
/// blue), so the GPU lays a character out with one texel load.
/// </summary>
internal static class SpineFont
{
    /// <summary>The strip's faces from the top, as <c>engine/text.xs</c> numbers them (<c>Sans</c>, <c>Mono</c>, …).</summary>
    public static readonly FontKind[] Kinds = [FontKind.Regular, FontKind.Mono, FontKind.Light, FontKind.Semibold, FontKind.Bold];

    private const int Ascii = 95, Count = Ascii + SpineFontStrip.ExtraCount, Faces = 5;
    private const int CellWidth = ShaderFont.CellWidth, CellHeight = ShaderFont.CellHeight, Width = CellWidth * Count, Height = (CellHeight + 1) * Faces;

    /// <summary>A stem counts from this tall, in texels, and is kept in fifths so the widest cell fits a byte.</summary>
    private const float StemLeast = 10, StemSteps = 5;

    /// <summary>How many characters it holds, over all its faces, and its size.</summary>
    internal const int Cells = Faces * Count, Bytes = Width * Height * 4;

    public static SpineFontStrip Strip(FontTables tables) => new(tables.Strip, Width, Height);

    private static char CharacterAt(int index) => index < Ascii ? (char)(' ' + index) : SpineFontStrip.Extras[index - Ascii];

    /// <summary>
    /// Makes cell <paramref name="cell"/> of the strip, and with it the character's cell of the canvas's fields
    /// (<see cref="ShaderFont"/>), which holds the same plain field for the mono and the regular face.
    /// </summary>
    internal static void Bake(FontFaces faces, int cell, byte[] rgba, byte[] field)
    {
        (int row, int index) = (cell / Count, cell % Count);
        char character = CharacterAt(index);
        FontFace face = faces[Kinds[row]];
        List<GlyphEdge[]> outline = face.Outline(character, ShaderFont.Em);
        byte[] plain = ShaderFont.Field(face, character);
        if (index < Ascii && Kinds[row] is (FontKind.Mono or FontKind.Regular))
            plain.CopyTo(ShaderFont.Cell(field, sans: Kinds[row] == FontKind.Regular, index));

        byte[] made = MsdfGlyph.Render(MsdfEdges.Colour(outline), plain);
        for (int y = 0; y < CellHeight; y++)
            made.AsSpan(y * CellWidth * 4, CellWidth * 4).CopyTo(rgba.AsSpan(((row * CellHeight + y) * Width + index * CellWidth) * 4));
        int advance = (int)MathF.Round(face.Shape(character.ToString(), ShaderFont.Em, []) * 256), at = MetricsAt(row, index);
        rgba[at] = (byte)(advance >> 8);
        rgba[at + 1] = (byte)advance;
        rgba[at + 2] = (byte)Math.Clamp(MathF.Round(GlyphOutline.Stem(outline, StemLeast) * StemSteps), 0, 255);
    }

    /// <summary>The byte where a character's advance and stem are.</summary>
    private static int MetricsAt(int face, int index) => ((Faces * CellHeight + face) * Width + index) * 4;
}
