using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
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

    /// <summary>Goes up whenever the strip is made differently, so an older cached one is left behind.</summary>
    private const int Version = 3;

    /// <summary>The strip, from the disk when these faces' was made before.</summary>
    public static SpineFontStrip Load(FontFace[] faces)
    {
        string? path = ShaderFont.Cache is { } cache ? Path.ChangeExtension(cache, $".strip{Version}") : null;
        if (Read(path) is { } kept)
            return new SpineFontStrip(kept, Width, Height);
        byte[] made = Bake(faces);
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

    private static char CharacterAt(int index) => index < Ascii ? (char)(' ' + index) : SpineFontStrip.Extras[index - Ascii];

    private static byte[] Bake(FontFace[] faces)
    {
        // FreeType's faces aren't thread-safe, so outlines are read first and the fields made in parallel.
        var cells = new Cell[Faces * Count];
        byte[] rgba = new byte[Width * Height * 4];
        var shaped = new List<ShapedGlyph>();
        for (int face = 0; face < Faces; face++)
        {
            for (int i = 0; i < Count; i++)
            {
                char character = CharacterAt(i);
                cells[face * Count + i] = new Cell(faces[face].Outline(character, ShaderFont.Em), ShaderFont.Field(faces[face], character), i, face);
                int advance = (int)MathF.Round(faces[face].Shape(character.ToString(), ShaderFont.Em, shaped) * 256), at = MetricsAt(face, i);
                rgba[at] = (byte)(advance >> 8);
                rgba[at + 1] = (byte)advance;
            }
        }

        Parallel.ForEach(cells, cell => Blit(rgba, cell));
        return rgba;
    }

    /// <summary>The byte where a character's advance and stem are.</summary>
    private static int MetricsAt(int face, int index) => ((Faces * CellHeight + face) * Width + index) * 4;

    private static void Blit(byte[] rgba, Cell cell)
    {
        byte[] field = MsdfGlyph.Render(MsdfEdges.Colour(cell.Outline), cell.Plain);
        for (int row = 0; row < CellHeight; row++)
            field.AsSpan(row * CellWidth * 4, CellWidth * 4).CopyTo(rgba.AsSpan(((cell.Face * CellHeight + row) * Width + cell.Index * CellWidth) * 4));
        float stem = GlyphOutline.Stem(cell.Outline, StemLeast);
        rgba[MetricsAt(cell.Face, cell.Index) + 2] = (byte)Math.Clamp(MathF.Round(stem * StemSteps), 0, 255);
    }

    private readonly record struct Cell(List<GlyphEdge[]> Outline, byte[] Plain, int Index, int Face);
}
