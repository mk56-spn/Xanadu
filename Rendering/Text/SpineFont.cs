using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xanadu.Spine;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The Spine's font (<c>engine/text.xs</c>): one cell a character, the sans face's in the strip's top row and the mono
/// face's below, each printable ASCII and then a few characters past it (<see cref="SpineFontStrip.Extras"/>). RGB holds a character's multi-channel field (<see cref="MsdfGlyph"/>), alpha its
/// plain one, already baked and disk-cached by <see cref="ShaderFont"/>. Two last rows of texels, the sans face's and the
/// mono face's, hold each character's advance (whole texels in red, 256ths in green; the sans face's only) and where its
/// stem stands (<see cref="GlyphOutline.Stem"/>, in fifths in blue), so the GPU lays a character out with one texel load.
/// </summary>
internal static class SpineFont
{
    private const int Ascii = 95, Count = Ascii + SpineFontStrip.ExtraCount;
    private const int CellWidth = ShaderFont.CellWidth, CellHeight = ShaderFont.CellHeight, Width = CellWidth * Count, Height = CellHeight * 2 + 2;

    /// <summary>A stem counts from this tall, in texels, and is kept in fifths so the widest cell fits a byte.</summary>
    private const float StemLeast = 10, StemSteps = 5;

    /// <summary>Goes up whenever the strip is made differently, so an older cached one is left behind.</summary>
    private const int Version = 2;

    /// <summary>The strip, from the disk when these faces' was made before.</summary>
    public static SpineFontStrip Load(FontFace sans, FontFace mono)
    {
        string? path = ShaderFont.Cache is { } cache ? Path.ChangeExtension(cache, $".strip{Version}") : null;
        if (Read(path) is { } kept)
            return new SpineFontStrip(kept, Width, Height);
        byte[] made = Bake(sans, mono);
        ShaderFont.WriteCache(path, file => file.Write(made));
        return new SpineFontStrip(made, Width, Height);
    }

    private static byte[]? Read(string? path)
    {
        try
        {
            return File.Exists(path) && File.ReadAllBytes(path) is { Length: Width * Height * 4 } kept ? kept : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static byte[] Bake(FontFace sans, FontFace mono)
    {
        // FreeType's faces aren't thread-safe, so outlines are read first and the fields made in parallel.
        var cells = new Cell[2 * Count];
        for (int i = 0; i < Ascii; i++)
        {
            cells[i] = new Cell(sans.Outline(' ' + i, ShaderFont.Em), ShaderFont.SansCell(i).ToArray(), i, 0);
            cells[Ascii + i] = new Cell(mono.Outline(' ' + i, ShaderFont.Em), ShaderFont.MonoCell(i).ToArray(), i, 1);
        }
        for (int i = 0; i < SpineFontStrip.ExtraCount; i++)
        {
            char extra = SpineFontStrip.Extras[i];
            cells[2 * Ascii + 2 * i] = new Cell(sans.Outline(extra, ShaderFont.Em), ShaderFont.Field(sans, extra), Ascii + i, 0);
            cells[2 * Ascii + 2 * i + 1] = new Cell(mono.Outline(extra, ShaderFont.Em), ShaderFont.Field(mono, extra), Ascii + i, 1);
        }

        byte[] rgba = new byte[Width * Height * 4];
        Parallel.ForEach(cells, cell => Blit(rgba, cell));
        var shaped = new List<ShapedGlyph>();
        for (int i = 0; i < Count; i++)
        {
            float pen = i < Ascii ? ShaderFont.SansAdvance(i) : sans.Shape(SpineFontStrip.Extras[i - Ascii].ToString(), ShaderFont.Em, shaped);
            int advance = (int)MathF.Round(pen * 256), at = (2 * CellHeight * Width + i) * 4;
            rgba[at] = (byte)(advance >> 8);
            rgba[at + 1] = (byte)advance;
        }
        return rgba;
    }

    private static void Blit(byte[] rgba, Cell cell)
    {
        byte[] field = MsdfGlyph.Render(MsdfEdges.Colour(cell.Outline), cell.Plain);
        for (int row = 0; row < CellHeight; row++)
            field.AsSpan(row * CellWidth * 4, CellWidth * 4).CopyTo(rgba.AsSpan(((cell.Face * CellHeight + row) * Width + cell.Index * CellWidth) * 4));
        float stem = GlyphOutline.Stem(cell.Outline, StemLeast);
        rgba[((2 * CellHeight + cell.Face) * Width + cell.Index) * 4 + 2] = (byte)Math.Clamp(MathF.Round(stem * StemSteps), 0, 255);
    }

    private readonly record struct Cell(List<GlyphEdge[]> Outline, byte[] Plain, int Index, int Face);
}
