using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Xanadu.Core.Rendering;
using Xanadu.Core.Storage;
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
    private const int First = ' ', Count = 95;

    /// <summary>The font's size in texels: ASCII mono advance is 24, full-width CJK is ~40.</summary>
    internal const int Em = 40;

    /// <summary>Widest advance a cell holds, line height, baseline from top, and SDF spread.</summary>
    internal const int MaxAdvance = 44, Line = 53, Baseline = 41, Spread = 16;

    internal const int CellWidth = MaxAdvance + 2 * Spread, CellHeight = Line + 2 * Spread;
    private const int CellBytes = CellWidth * CellHeight;
    private const uint CacheVersion = 1;

    private static readonly List<byte> Bytes = [];
    private static readonly List<(uint Codepoint, uint Meta)> Entries = [];
    private static readonly List<int> Pending = [];
    private static FontFace? _mono;

    /// <summary>The faces' cache file, null without one; <see cref="SpineFont"/> keeps its strip beside it.</summary>
    internal static string? Cache { get; private set; }

    private static uint[] _kerning = [];
    private static ShaderGlobal? _fieldGlobal, _glyphsGlobal;

    /// <summary>Kerning is kept in quarter texels, a signed byte a pair.</summary>
    private const float KernSteps = 4;
    private static int _seenExtras;

    public static void Declare(FontFace mono, FontFace sans, byte[] monoBytes, byte[] sansBytes)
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

        string? cachePath = Cache = CachePath(monoBytes, sansBytes);
        if (!TryReadCache(cachePath, out byte[] initial, out uint[] kerning))
        {
            initial = new byte[2 * Count * CellBytes];
            for (int i = 0; i < Count; i++)
            {
                Blit(mono.RenderField(First + i, Em, Spread), initial.AsSpan(i * CellBytes, CellBytes));
                Blit(sans.RenderField(First + i, Em, Spread), initial.AsSpan((Count + i) * CellBytes, CellBytes));
            }
            kerning = Kerning(sans);
            TryWriteCache(cachePath, initial, kerning);
        }

        Bytes.AddRange(initial);
        _kerning = kerning;
        kerningGlobal.Write<uint>(kerning);
        Upload();
        Sync();
    }

    /// <summary>The baked SDF cell for printable ASCII mono index <paramref name="index"/> (0..94), shared with <see cref="SpineFont"/>.</summary>
    internal static ReadOnlySpan<byte> MonoCell(int index) =>
        CollectionsMarshal.AsSpan(Bytes).Slice(index * CellBytes, CellBytes);

    /// <summary>A mono character's cell past ASCII, rendered now (from a fallback face when the mono one lacks it).</summary>
    internal static byte[] MonoField(char character)
    {
        byte[] cell = new byte[CellBytes];
        if (_mono is { } mono)
            Blit(mono.RenderFieldWithFallback(character, Em, Spread).Item1, cell);
        return cell;
    }

    /// <summary>The baked SDF cell for printable ASCII sans index <paramref name="index"/> (0..94).</summary>
    internal static ReadOnlySpan<byte> SansCell(int index) => MonoCell(Count + index);

    /// <summary>The sans face's advance for printable ASCII index <paramref name="index"/>, texels at the em.</summary>
    internal static float SansAdvance(int index) => BitConverter.UInt32BitsToSingle(_kerning[index]);

    private static string? CachePath(byte[] monoBytes, byte[] sansBytes)
    {
        try
        {
            using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes($"v{CacheVersion}|{Em}|{MaxAdvance}|{Line}|{Baseline}|{Spread}|{KernSteps}|"));
            sha.AppendData(monoBytes);
            sha.AppendData(sansBytes);
            string hash = Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant();
            return GamePaths.Full($"user://font_cache/shader_font_{hash}.bin");
        }
        catch
        {
            return null;
        }
    }

    private static bool TryReadCache(string? path, out byte[] initial, out uint[] kerning)
    {
        initial = [];
        kerning = [];
        if (path is null || !File.Exists(path))
            return false;
        try
        {
            byte[] raw = File.ReadAllBytes(path);
            int expectedField = 2 * Count * CellBytes;
            int expectedKern = Count + (Count * Count + 3) / 4;
            int expectedBytes = sizeof(uint) + sizeof(int) + expectedField + sizeof(int) + expectedKern * sizeof(uint);
            if (raw.Length != expectedBytes)
                return false;
            ReadOnlySpan<byte> span = raw;
            if (MemoryMarshal.Read<uint>(span) != CacheVersion)
                return false;
            int fieldLen = MemoryMarshal.Read<int>(span[4..]);
            if (fieldLen != expectedField)
                return false;
            int kernOffset = 8 + fieldLen;
            int kernLen = MemoryMarshal.Read<int>(span[kernOffset..]);
            if (kernLen != expectedKern)
                return false;
            initial = span.Slice(8, fieldLen).ToArray();
            kerning = MemoryMarshal.Cast<byte, uint>(span.Slice(kernOffset + 4, kernLen * sizeof(uint))).ToArray();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryWriteCache(string? path, byte[] initial, uint[] kerning)
    {
        WriteCache(path, bw =>
        {
            bw.Write(CacheVersion);
            bw.Write(initial.Length);
            bw.Write(initial);
            bw.Write(kerning.Length);
            bw.Write(MemoryMarshal.AsBytes(kerning.AsSpan()));
        });
    }

    /// <summary>Writes a cache file whole or not at all; nothing without a path.</summary>
    internal static void WriteCache(string? path, Action<BinaryWriter> write)
    {
        if (path is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            using (var fs = File.Create(tmp))
            using (var bw = new BinaryWriter(fs))
                write(bw);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Non-fatal: next boot will simply recompute.
        }
    }

    /// <summary>
    /// The sans face's advance for each printable ASCII character (a float's bits, in texels), then its kerning for
    /// every pair, first character major: what HarfBuzz sets the pair to less the two alone, in quarter texels, four
    /// signed bytes a uint.
    /// </summary>
    private static uint[] Kerning(FontFace sans)
    {
        var scratch = new List<ShapedGlyph>();
        float[] advances = new float[Count];
        for (int i = 0; i < Count; i++)
        {
            scratch.Clear();
            advances[i] = sans.Measure(((char)(First + i)).ToString(), Em, scratch);
        }

        uint[] table = new uint[Count + (Count * Count + 3) / 4];
        for (int i = 0; i < Count; i++)
            table[i] = BitConverter.SingleToUInt32Bits(advances[i]);
        Span<char> pair = stackalloc char[2];
        for (int a = 0; a < Count; a++)
        {
            pair[0] = (char)(First + a);
            for (int b = 0; b < Count; b++)
            {
                pair[1] = (char)(First + b);
                scratch.Clear();
                float kern = sans.Measure(new string(pair), Em, scratch) - advances[a] - advances[b];
                int steps = Math.Clamp((int)MathF.Round(kern * KernSteps), sbyte.MinValue, sbyte.MaxValue);
                int at = a * Count + b;
                table[Count + at / 4] |= (uint)(byte)(sbyte)steps << (at % 4 * 8);
            }
        }
        return table;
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
