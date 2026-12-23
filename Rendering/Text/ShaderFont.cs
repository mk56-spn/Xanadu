using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Rendering;
using Xanadu.Slang;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The font shaders write with (<c>xanadu.text</c>): printable ASCII of the mono face, then printable ASCII of the sans
/// face, plus any non-ASCII codepoints (CJK, symbols, monochrome emoji) seen in shaders, baked on demand as distance
/// fields into <c>fontField</c> with a sorted lookup table in <c>fontGlyphs</c>. The sans face's own advances and its
/// kerning for every pair of printable ASCII, as HarfBuzz sets them, go in <c>fontKerning</c>.
/// The cell's numbers are said again in <c>text.slang</c>.
/// </summary>
internal static class ShaderFont
{
    private const int First = ' ';

    /// <summary>Printable ASCII, from the space.</summary>
    internal const int Count = 95;

    /// <summary>The font's size in texels: ASCII mono advance is 24, full-width CJK is ~40.</summary>
    internal const int Em = 40;

    /// <summary>Widest advance a cell holds, line height, baseline from top, and SDF spread.</summary>
    internal const int MaxAdvance = 44, Line = 53, Baseline = 41, Spread = 16;

    internal const int CellWidth = MaxAdvance + 2 * Spread, CellHeight = Line + 2 * Spread;
    private const int CellBytes = CellWidth * CellHeight;

    /// <summary>The baked cells, mono then sans, and the kerning table: an advance a character, then a signed byte a pair.</summary>
    internal const int FieldBytes = 2 * Count * CellBytes, KerningWords = Count + (Count * Count + 3) / 4;

    /// <summary>The numbers the tables are made to.</summary>
    internal static string Shape => $"{Em}|{MaxAdvance}|{Line}|{Baseline}|{Spread}|{KernSteps}";

    private static readonly List<byte> Bytes = [];
    private static readonly List<(uint Codepoint, uint Meta)> Entries = [];
    private static readonly List<int> Pending = [];
    private static FontFace? _mono;

    private static ShaderGlobal? _fieldGlobal, _glyphsGlobal;

    /// <summary>Kerning is kept in quarter texels, a signed byte a pair.</summary>
    private const float KernSteps = 4;
    private static int _seenExtras;

    public static void Declare(FontFace mono, FontTables tables)
    {
        _mono = mono;
        ShaderGlobal fieldGlobal = ShaderGlobals.Declare("fontField", sizeof(uint), _ => Sync());
        ShaderGlobal glyphsGlobal = ShaderGlobals.Declare("fontGlyphs", sizeof(uint));
        ShaderGlobal kerningGlobal = ShaderGlobals.Declare("fontKerning", sizeof(uint));
        _fieldGlobal = fieldGlobal;
        _glyphsGlobal = glyphsGlobal;
        if (fieldGlobal.Count > 0)
            return;

        Bytes.Clear();
        Entries.Clear();
        _seenExtras = 0;
        Bytes.AddRange(tables.Field);
        kerningGlobal.Write<uint>(tables.Kerning);
        Upload();
        Sync();
    }

    /// <summary>A character's cell (from a fallback face when <paramref name="face"/> lacks it).</summary>
    internal static byte[] Field(FontFace face, char character)
    {
        byte[] cell = new byte[CellBytes];
        Blit(face.RenderFieldWithFallback(character, Em, Spread).Bitmap, cell);
        return cell;
    }

    /// <summary>Where a printable ASCII character's cell goes in the baked fields: <paramref name="index"/> from the space, the mono face first.</summary>
    internal static Span<byte> Cell(byte[] field, bool sans, int index) => field.AsSpan(((sans ? Count : 0) + index) * CellBytes, CellBytes);

    /// <summary>The sans face's advance for each printable ASCII character, in texels; the kerning table starts with them, a float's bits each.</summary>
    internal static void Advances(FontFace sans, uint[] kerning, float[] advances)
    {
        var scratch = new List<ShapedGlyph>();
        for (int i = 0; i < Count; i++)
        {
            scratch.Clear();
            advances[i] = sans.Measure(((char)(First + i)).ToString(), Em, scratch);
            kerning[i] = BitConverter.SingleToUInt32Bits(advances[i]);
        }
    }

    /// <summary>
    /// The kerning of character <paramref name="a"/> before every other: what HarfBuzz sets the pair to less the two alone,
    /// in quarter texels. The table's bytes past the advances are theirs, first character major, so each writes its own.
    /// </summary>
    internal static void Kern(FontFace sans, int a, float[] advances, uint[] kerning)
    {
        Span<sbyte> kerns = MemoryMarshal.Cast<uint, sbyte>(kerning.AsSpan(Count));
        var scratch = new List<ShapedGlyph>();
        Span<char> pair = [(char)(First + a), ' '];
        for (int b = 0; b < Count; b++)
        {
            pair[1] = (char)(First + b);
            scratch.Clear();
            float kern = sans.Measure(new string(pair), Em, scratch) - advances[a] - advances[b];
            kerns[a * Count + b] = (sbyte)Math.Clamp((int)MathF.Round(kern * KernSteps), sbyte.MinValue, sbyte.MaxValue);
        }
    }

    private static void Sync()
    {
        if (_mono is null || TextLiterals.ExtraCount <= _seenExtras)
            return;

        Pending.Clear();
        TextLiterals.CopyExtras(_seenExtras, Pending);
        _seenExtras += Pending.Count;
        bool grew = false;
        foreach (int cp in Pending)
        {
            (GlyphBitmap bitmap, int adv) = _mono.RenderFieldWithFallback(cp, Em, Spread);
            if (adv <= 0)
                continue;
            uint slot = (uint)(Bytes.Count / CellBytes);
            byte[] cell = new byte[CellBytes];
            Blit(bitmap, cell);
            Bytes.AddRange(cell);
            uint advance = (uint)Math.Clamp(adv, 1, MaxAdvance);
            Entries.Add(((uint)cp, (slot << 8) | advance));
            grew = true;
        }

        if (grew)
        {
            Entries.Sort((a, b) => a.Codepoint.CompareTo(b.Codepoint));
            Upload();
        }
    }

    private static void Upload()
    {
        _fieldGlobal?.Write<uint>(MemoryMarshal.Cast<byte, uint>(CollectionsMarshal.AsSpan(Bytes)));
        uint[] table = new uint[1 + Entries.Count * 2];
        table[0] = (uint)Entries.Count;
        for (int i = 0; i < Entries.Count; i++)
        {
            table[1 + i * 2] = Entries[i].Codepoint;
            table[1 + i * 2 + 1] = Entries[i].Meta;
        }
        _glyphsGlobal?.Write<uint>(table);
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
