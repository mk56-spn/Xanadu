using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Rendering;
using Xanadu.Slang;

namespace Xanadu.Rendering.Text;

/// <summary>
/// The font shaders write with (<c>xanadu.text</c>): printable ASCII of the mono face plus any
/// non-ASCII codepoints (CJK, symbols, monochrome emoji) seen in shaders, baked on demand as
/// distance fields into <c>fontField</c> with a sorted lookup table in <c>fontGlyphs</c>.
/// The cell's numbers are said again in <c>text.slang</c>.
/// </summary>
internal static class ShaderFont
{
    private const int First = ' ', Count = 95;

    /// <summary>The font's size in texels: ASCII mono advance is 24, full-width CJK is ~40.</summary>
    private const int Em = 40;

    /// <summary>Widest advance a cell holds, line height, baseline from top, and SDF spread.</summary>
    private const int MaxAdvance = 44, Line = 53, Baseline = 41, Spread = 16;

    private const int CellWidth = MaxAdvance + 2 * Spread, CellHeight = Line + 2 * Spread;
    private const int CellBytes = CellWidth * CellHeight;

    private static readonly List<byte> Bytes = [];
    private static readonly List<(uint Codepoint, uint Meta)> Entries = [];
    private static readonly List<int> Pending = [];
    private static FontFace? _mono;
    private static ShaderGlobal? _fieldGlobal, _glyphsGlobal;
    private static int _seenExtras;

    public static void Declare(FontFace mono)
    {
        _mono = mono;
        ShaderGlobal fieldGlobal = ShaderGlobals.Declare("fontField", sizeof(uint), _ => Sync());
        ShaderGlobal glyphsGlobal = ShaderGlobals.Declare("fontGlyphs", sizeof(uint));
        _fieldGlobal = fieldGlobal;
        _glyphsGlobal = glyphsGlobal;
        if (fieldGlobal.Count > 0)
            return;

        Bytes.Clear();
        Entries.Clear();
        _seenExtras = 0;

        byte[] initial = new byte[Count * CellBytes];
        for (int i = 0; i < Count; i++)
            Blit(mono.RenderField(First + i, Em, Spread), initial.AsSpan(i * CellBytes, CellBytes));
        Bytes.AddRange(initial);
        Upload();
        Sync();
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
