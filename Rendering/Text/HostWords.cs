using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Xanadu.Core.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Text;

/// <summary>
/// Words for shaders (<c>ui.glyphs</c>): strings shaped with HarfBuzz into a list a stack asked for, and every glyph
/// asked for so far as a distance field in the global <c>wordFields</c>. A list holds a header per string (its size,
/// where its glyphs start and how many), then the glyphs. A string is shaped once.
/// </summary>
internal static class HostWords
{
    // Said again in glyphs.slang.
    private const int Spread = 8;

    /// <summary>Past this many shaped strings the cache starts over, so ever-changing text can't grow it without bound.</summary>
    private const int MaxRuns = 4096;

    private static readonly Dictionary<(string Text, int Size, string Font, int Wrap), (Glyph[] Glyphs, Vector2 Size)> Runs = [];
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

    /// <summary>A <c>[Words]</c> list: its strings, at its size, font and wrap width.</summary>
    public static void Fill(HostLists lists, HostList list) =>
        Send(lists, list.Name, list.Strings, list.Numbers[0], list.Names.Length > 0 ? list.Names[0] : "", list.Numbers.Length > 1 ? list.Numbers[1] : 0);

    /// <summary>A <c>[Typeset]</c> list: the characters the GPU last reported in its source list, up to the first 0.</summary>
    public static void Typeset(CanvasMaterial material, HostList list)
    {
        var text = new StringBuilder();
        if (material.Reports.TryGetValue(list.Names[0], out byte[]? bytes))
        {
            foreach (uint code in MemoryMarshal.Cast<byte, uint>(bytes))
            {
                if (code == 0 || !Rune.IsValid(code))
                    break;
                text.Append(new Rune(code).ToString());
            }
        }

        Send(material.Lists, list.Name, [text.ToString()], list.Numbers[0], list.Names.Length > 1 ? list.Names[1] : "",
            list.Numbers.Length > 1 ? list.Numbers[1] : 0);
    }

    private static void Send(HostLists lists, string name, string[] strings, int size, string font, int wrap)
    {
        var all = new List<Glyph>(strings.Length);
        var runs = new (Glyph[] Glyphs, Vector2 Size)[strings.Length];
        uint start = (uint)strings.Length;
        for (int k = 0; k < strings.Length; k++)
        {
            runs[k] = Run(strings[k], size, font, wrap);
            all.Add(new Glyph { Run = runs[k].Size, Field = start, Count = (uint)runs[k].Glyphs.Length });
            start += (uint)Math.Max(1, runs[k].Glyphs.Length);
        }

        foreach ((Glyph[] glyphs, _) in runs)
        {
            all.AddRange(glyphs);
            // A string with nothing to show still has a place to read.
            if (glyphs.Length == 0)
                all.Add(default);
        }

        lists.Size(name, all.Count);
        lists.Set<Glyph>(name, CollectionsMarshal.AsSpan(all));
    }

    /// <summary>The string's glyphs from its top left, broken between words to fit <paramref name="wrap"/> pixels when that is set.</summary>
    private static (Glyph[] Glyphs, Vector2 Size) Run(string text, int size, string font, int wrap)
    {
        if (Runs.TryGetValue((text, size, font, wrap), out (Glyph[], Vector2) made))
            return made;
        FontFace face = _faces!(font switch { "bold" => FontKind.Bold, "mono" => FontKind.Mono, _ => FontKind.Regular });
        var run = new List<Glyph>();
        var shaped = new List<ShapedGlyph>();
        float height = face.Height(size), baseline = face.Ascent(size), space = face.Shape(" ", size, shaped);
        float x = 0, y = 0, widest = 0;
        foreach (string word in wrap > 0 ? text.Split(' ') : [text])
        {
            float width = face.Shape(word, size, shaped);
            if (x > 0 && x + space + width > wrap)
                (x, y) = (0, y + height);
            else if (x > 0)
                x += space;
            foreach (ShapedGlyph glyph in shaped)
            {
                (uint at, GlyphBitmap bitmap) = Field(glyph, size);
                if (bitmap.Width > 0)
                {
                    run.Add(new Glyph
                    {
                        At = new Vector2(x + glyph.X + bitmap.Left, y + baseline + glyph.Y - bitmap.Top),
                        Size = new Vector2(bitmap.Width, bitmap.Height),
                        Field = at,
                    });
                }
            }

            x += width;
            widest = Math.Max(widest, x);
        }

        var whole = new Vector2(widest, y + height);
        for (int k = 0; k < run.Count; k++)
            run[k] = run[k] with { Run = whole, Count = (uint)run.Count };
        if (Runs.Count >= MaxRuns)
            Runs.Clear();
        return Runs[(text, size, font, wrap)] = ([.. run], whole);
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
