using System.Collections.Generic;
using MoonWorks.Graphics;
using Texture = MoonWorks.Graphics.Texture;

namespace Xanadu.Rendering.Text;

/// <summary>Which face a piece of text is set in.</summary>
internal enum FontKind { Regular, Bold, Mono, Light, Semibold }

/// <summary>
/// The host's text: owns the faces it draws with (<see cref="FontFaces"/>) and the glyph images cached in the
/// <see cref="TextAtlas"/>. Lays strings out into atlas quads for
/// <see cref="HostRectCanvas"/> to hand to the canvas.
/// </summary>
/// <remarks>
/// Regular text is Source Sans 3 at weight 400 and bold the same file at 700
/// (Godot drew regular text in its built-in Open Sans); mono is JetBrains Mono.
/// </remarks>
internal sealed unsafe class HostText : IDisposable
{
    /// <summary>One glyph image: its face, size, glyph, and what was made of it.</summary>
    private readonly record struct Key(int Face, int Size, uint Glyph, GlyphLook Look, float A, float B);

    private enum GlyphLook : byte { Fill, Outline }

    private readonly FontFaces _faces = new();
    private readonly Dictionary<Key, AtlasGlyph> _glyphs = [];
    private readonly List<ShapedGlyph> _shaped = [];

    public TextAtlas Atlas { get; }

    public HostText(GraphicsDevice device, Func<Texture, ulong> registerTexture)
    {
        Atlas = new TextAtlas(device, registerTexture);
        ShaderFont.Declare(Face(FontKind.Mono), FontTables.Made.Result);
        HostWords.Declare(Face);
    }

    public FontFace Face(FontKind kind) => _faces[kind];

    /// <summary>
    /// A glyph placed on the canvas: its atlas image and the top-left pixel it
    /// goes at. A glow is the plain glyph with <see cref="Glow"/> set: the GPU
    /// blurs it into its halo where it is drawn (<c>KindHalo</c> in the canvas stack's draws.slang).
    /// </summary>
    public readonly record struct Placed(AtlasGlyph Glyph, float X, float Y, GlyphGlow? Glow = null);

    /// <summary>A halo's blur: its spread (σ) and how far past the glyph it is drawn, in pixels, and its intensity.</summary>
    public readonly record struct GlyphGlow(float Sigma, float Pad, float Intensity)
    {
        /// <summary>
        /// The glow of a radius, as Godot's <c>GodotBlur</c> spread it: taps
        /// <c>max(1, radius / 8)</c> pixels apart, σ five taps.
        /// </summary>
        public static GlyphGlow Of(float radius, float intensity)
        {
            float sigma = 5f * MathF.Max(1f, radius / 8f);
            return new GlyphGlow(sigma, MathF.Ceiling(3f * sigma) + 1f, intensity);
        }
    }

    /// <summary>
    /// Shapes <paramref name="text"/> and places each glyph with its pen
    /// starting at <paramref name="origin"/> on the baseline. With
    /// <paramref name="outline"/> above 0 the glyphs are outlines that many
    /// pixels wide; with <paramref name="glowRadius"/> above 0 they are the plain
    /// glyphs marked to be drawn as halos, which the GPU blurs.
    /// </summary>
    public void Place(
        string text, FontKind kind, int size, Vector2 origin, List<Placed> into,
        float outline = 0, float glowRadius = 0, float glowIntensity = 1)
    {
        into.Clear();
        FontFace face = Face(kind);
        ReadOnlySpan<ShapedGlyph> shapedRun = face.ShapeSpan(text, size, out _);
        float baseline = MathF.Round(origin.Y);
        foreach (ShapedGlyph shaped in shapedRun)
        {
            if (shaped.Index == 0)
                continue;

            AtlasGlyph glyph = outline > 0
                    ? Glyph(shaped.Face, size, shaped.Index, GlyphLook.Outline, outline, 0)
                    : Glyph(shaped.Face, size, shaped.Index, GlyphLook.Fill, 0, 0);
            if (glyph.IsEmpty)
                continue;

            // Whole pixels, as Godot draws glyphs with subpixel positioning off.
            float x = MathF.Round(origin.X + shaped.X) + glyph.Left;
            float y = baseline + MathF.Round(shaped.Y) - glyph.Top;
            into.Add(new Placed(glyph, x, y, glowRadius > 0 ? GlyphGlow.Of(glowRadius, glowIntensity) : null));
        }
    }

    /// <summary>
    /// Coverage of <paramref name="text"/> rendered at <paramref name="size"/> in
    /// a regular face, as one bitmap with its top-left relative to a pen at the
    /// origin on the baseline: a <c>GlyphAtlas</c> cell's ink.
    /// </summary>
    public GlyphBitmap RenderInk(string text, int size)
    {
        FontFace face = Face(FontKind.Regular);
        face.Shape(text, size, _shaped);
        var pieces = new List<(GlyphBitmap Bitmap, int X, int Y)>();
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach (ShapedGlyph shaped in _shaped)
        {
            if (shaped.Index == 0)
                continue;

            GlyphBitmap bitmap = shaped.Face.Render(shaped.Index, size, 0);
            if (bitmap.Width == 0 || bitmap.Height == 0)
                continue;

            int x = (int)MathF.Round(shaped.X) + bitmap.Left, y = (int)MathF.Round(shaped.Y) - bitmap.Top;
            pieces.Add((bitmap, x, y));
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + bitmap.Width);
            bottom = Math.Max(bottom, y + bitmap.Height);
        }

        if (pieces.Count == 0)
            return new GlyphBitmap(0, 0, 0, 0, []);

        int w = right - left, h = bottom - top;
        byte[] coverage = new byte[w * h];
        foreach ((GlyphBitmap bitmap, int x, int y) in pieces)
            for (int row = 0; row < bitmap.Height; row++)
                for (int col = 0; col < bitmap.Width; col++)
                {
                    ref byte target = ref coverage[(y - top + row) * w + x - left + col];
                    target = Math.Max(target, bitmap.Coverage[row * bitmap.Width + col]);
                }

        return new GlyphBitmap(w, h, left, -top, coverage);
    }

    /// <summary>The advance of the whole string, in pixels.</summary>
    public float Width(string text, FontKind kind, int size)
    {
        Face(kind).ShapeSpan(text, size, out float width);
        return width;
    }

    private AtlasGlyph Glyph(FontFace face, int size, uint index, GlyphLook look, float a, float b)
    {
        var key = new Key(face.Id, size, index, look, a, b);
        if (_glyphs.TryGetValue(key, out AtlasGlyph cached))
            return cached;

        GlyphBitmap bitmap = look switch
        {
            // Godot's outline size is the stroke's full width; half of it shows outside the glyph.
            GlyphLook.Outline => face.Render(index, size, a / 2f),
            _ => face.Render(index, size, 0),
        };
        AtlasGlyph placed = Atlas.Add(bitmap);
        _glyphs.Add(key, placed);
        return placed;
    }

    public void Dispose()
    {
        _faces.Dispose();
        Atlas.Dispose();
    }
}
