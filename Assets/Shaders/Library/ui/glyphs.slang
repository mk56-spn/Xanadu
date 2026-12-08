// ui.glyphs: words in the UI's fonts, shaped by the host (HarfBuzz, kerning, fallback fonts) and drawn by the stack.
//
//     [Words("Play", "Quit", 40, bold)] inbox Glyph labels;      // strings, size, then a font and a wrap width if wanted
//     Glyph g = glyphs.get(labels, 1, copy);                      // glyph `copy` of "Quit"; draw at least as many copies
//
// Text made on the GPU is written as character codes into a list the host reads, and comes back shaped two or three
// frames later:
//
//     outbox uint score[64];
//     [Typeset(score, 26)] inbox Glyph scoreText;
//     glyphs.writer(score).appended(text("Score ")).appended(points);  // import xanadu.text; for text(...)
//
// ui.screen draws them in a game's own units. The distance is true up to SPREAD pixels outside a letter.
module glyphs;
import xanadu.stage;
import xanadu.text;

/// One shaped glyph: its box from the run's top left, in pixels, and where its distance field sits.
public struct Glyph
{
    public float2 at;
    public float2 size;
    /// The whole run's width and line height.
    public float2 run;
    /// @hidden
    public uint field;
    /// How many glyphs the list holds.
    public uint count;
};

/// @hidden
[Global] public StructuredBuffer<uint> wordFields;

public namespace glyphs
{
    /// How far outside a letter its distance reaches, in pixels.
    public static const int SPREAD = 8;

    /// Glyph `nth` of string `k` of the list; its `count` says how many that string has.
    public Glyph get(List<Glyph> words, uint k, uint nth)
    {
        Glyph head = words[k];
        Glyph g = words[head.field + min(nth, max(head.count, 1u) - 1)];
        g.count = head.count;
        g.run = head.run;
        return g;
    }

    /// The width and height of string `k`.
    public float2 size(List<Glyph> words, uint k = 0) => words[k].run;

    /// Puts `t`'s characters at `at` in a list for [Typeset], ended there; where the next write goes on comes back.
    public uint write(List<uint> into, uint at, Text t)
    {
        for (uint i = 0; i < t.count; i++)
            into[at + i] = t.code(i);
        into[at + t.count] = 0;
        return at + t.count;
    }

    /// Puts a whole number's digits (zero-padded to `digits`) at `at` in a list for [Typeset], ended there.
    public uint write(List<uint> into, uint at, uint value, uint digits = 1)
    {
        Text t = Text();
        t.append(value, digits);
        return write(into, at, t);
    }

    /// Puts a signed whole number at `at` in a list for [Typeset], ended there.
    public uint write(List<uint> into, uint at, int value)
    {
        Text t = Text();
        t.append(value);
        return write(into, at, t);
    }

    /// Puts a decimal number (`decimals` places, rounded) at `at` in a list for [Typeset], ended there.
    public uint write(List<uint> into, uint at, float value, uint decimals = 1)
    {
        Text t = Text();
        t.append(value, decimals);
        return write(into, at, t);
    }

    /// A draw's corner placed on glyph `g`, copy `nth`, the run's top left at `origin`; copies past the run fold away.
    public ItemVertex quad(ItemVertex v, Glyph g, uint nth, float2 origin)
    {
        v.local = v.uv * g.size;
        v.position = nth < g.count ? origin + g.at + v.local : float2(-16);
        return v;
    }

    float texel(Glyph g, int2 at)
    {
        uint byte = g.field + uint(at.y) * uint(g.size.x) + uint(at.x);
        return float((wordFields[byte >> 2] >> ((byte & 3) * 8)) & 255);
    }

    /// Distance to the letter's edge in pixels, below 0 inside, at `p` from the glyph box's top left (`i.local`).
    public float distance(Glyph g, float2 p)
    {
        int2 size = int2(g.size);
        if (size.x < 2 || size.y < 2)
            return SPREAD;
        float2 cell = p - 0.5;
        float2 held = clamp(cell, float2(0), float2(size - 1));
        int2 low = min(int2(held), size - 2);
        float2 f = held - float2(low);
        float value = lerp(lerp(texel(g, low), texel(g, low + int2(1, 0)), f.x),
            lerp(texel(g, low + int2(0, 1)), texel(g, low + int2(1, 1)), f.x), f.y);
        return (128.0 - value) * float(SPREAD) / 128.0 + length(cell - held);
    }

    /// How much of the pixel at `p` the letter covers.
    public float coverage(Glyph g, float2 p) => saturate(0.5 - distance(g, p));
}

/// Cursor for writing mixed text and numbers into a `[Typeset]` outbox list (past `Text`'s 20-character limit):
///
///     GlyphWriter w = glyphs.writer(status);
///     w.append(text("Score "));
///     w.append(score);
///
/// Or chained: `glyphs.writer(status).appended(text("Score ")).appended(score);`.
public struct GlyphWriter
{
    public List<uint> into;
    public uint at;

    public __init(List<uint> into, uint at = 0)
    {
        this.into = into;
        this.at = at;
    }

    /// Appends `t` and null-terminates after it.
    [mutating] public void append(Text t) { at = glyphs.write(into, at, t); }
    /// Appends a whole number's digits, padded with zeros to at least `digits`.
    [mutating] public void append(uint value, uint digits = 1) { at = glyphs.write(into, at, value, digits); }
    /// Appends a signed whole number.
    [mutating] public void append(int value) { at = glyphs.write(into, at, value); }
    /// Appends a decimal number with `decimals` places, rounded.
    [mutating] public void append(float value, uint decimals = 1) { at = glyphs.write(into, at, value, decimals); }
    /// Appends one Unicode codepoint and null-terminates after it.
    [mutating] public void add(uint code) { into[at++] = code; into[at] = 0; }

    /// Appends `t`, returning the advanced writer for chaining.
    public GlyphWriter appended(Text t) => GlyphWriter(into, glyphs.write(into, at, t));
    /// Appends a whole number's digits, returning the advanced writer for chaining.
    public GlyphWriter appended(uint value, uint digits = 1) => GlyphWriter(into, glyphs.write(into, at, value, digits));
    /// Appends a signed whole number, returning the advanced writer for chaining.
    public GlyphWriter appended(int value) => GlyphWriter(into, glyphs.write(into, at, value));
    /// Appends a decimal number, returning the advanced writer for chaining.
    public GlyphWriter appended(float value, uint decimals = 1) => GlyphWriter(into, glyphs.write(into, at, value, decimals));
};

namespace glyphs
{
    /// Starts a writer at `at` (default 0) in a list for `[Typeset]`, null-terminating at `at`.
    public GlyphWriter writer(List<uint> into, uint at = 0)
    {
        into[at] = 0;
        return GlyphWriter(into, at);
    }
}
