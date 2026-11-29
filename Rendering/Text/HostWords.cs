using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Text;

/// <summary>
/// Words for shaders (<c>xanadu.glyphs</c>): a stack's <c>[Words]</c> lists filled with shaped glyphs, and every glyph
/// asked for so far as a distance field in the global <c>wordFields</c>. A run is shaped once.
/// </summary>
internal static class HostWords
{
    // Said again in glyphs.slang.
    private const int Spread = 8;

    private static readonly Dictionary<(string Text, int Size, string Font), Glyph[]> Runs = [];
    private static readonly Dictionary<(int Face, uint Index, int Size), (uint At, GlyphBitmap Bitmap)> Fields = [];
    private static readonly List<byte> Bytes = [];
    private static Func<FontKind, FontFace>? _faces;
    private static bool _grew;

    public static void Declare(Func<FontKind, FontFace> faces)
    {
        _faces = faces;
        ShaderGlobals.Declare("wordFields", sizeof(uint), global =>
        {
            if (!_grew)
                return;
            _grew = false;
            while (Bytes.Count % sizeof(uint) != 0)
                Bytes.Add(0);
            global.Write<uint>(MemoryMarshal.Cast<byte, uint>(CollectionsMarshal.AsSpan(Bytes)));
        });
    }

    /// <summary>Fills each list of <paramref name="words"/>; unchanged ones are not sent again.</summary>
    public static void Fill(HostLists lists, WordList[] words)
    {
        foreach (WordList word in words)
        {
            Glyph[] run = Run(word);
            lists.Size(word.Name, run.Length);
            lists.Set<Glyph>(word.Name, run);
        }
    }

    private static Glyph[] Run(WordList word)
    {
        if (Runs.TryGetValue((word.Text, word.Size, word.Font), out Glyph[]? made))
            return made;
        FontFace face = _faces!(word.Font switch { "bold" => FontKind.Bold, "mono" => FontKind.Mono, _ => FontKind.Regular });
        var shaped = new List<ShapedGlyph>();
        float width = face.Shape(word.Text, word.Size, shaped);
        var size = new Vector2(width, face.Height(word.Size));
        float baseline = face.Ascent(word.Size);
        var run = new List<Glyph>(shaped.Count);
        foreach (ShapedGlyph glyph in shaped)
        {
            (uint at, GlyphBitmap bitmap) = Field(glyph, word.Size);
            if (bitmap.Width > 0)
            {
                run.Add(new Glyph
                {
                    At = new Vector2(glyph.X + bitmap.Left, baseline + glyph.Y - bitmap.Top),
                    Size = new Vector2(bitmap.Width, bitmap.Height),
                    Run = size,
                    Field = at,
                });
            }
        }

        // A run with nothing to show still has its first glyph to say so.
        if (run.Count == 0)
            run.Add(new Glyph { Run = size });
        else
            for (int k = 0; k < run.Count; k++)
                run[k] = run[k] with { Count = (uint)run.Count };
        return Runs[(word.Text, word.Size, word.Font)] = [.. run];
    }

    private static (uint At, GlyphBitmap Bitmap) Field(ShapedGlyph glyph, int size)
    {
        if (Fields.TryGetValue((glyph.Face.Id, glyph.Index, size), out (uint, GlyphBitmap) made))
            return made;
        GlyphBitmap bitmap = glyph.Face.RenderGlyphField(glyph.Index, size, Spread);
        var field = ((uint)Bytes.Count, bitmap);
        Bytes.AddRange(bitmap.Coverage);
        _grew |= bitmap.Coverage.Length > 0;
        return Fields[(glyph.Face.Id, glyph.Index, size)] = field;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct Glyph(Vector2 At, Vector2 Size, Vector2 Run, uint Field, uint Count);
}
