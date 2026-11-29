// xanadu.glyphs: words in the UI's fonts, shaped by the host (HarfBuzz, kerning, fallback fonts) and drawn by the
// stack. The stack says the words on a list; the host fills it (Rendering/Text/HostWords.cs), a Glyph a character:
//
//     [Words("PLAY", 40)] List<Glyph> play;                 // also: 40, bold   or   40, mono
//
//     [Draw(shade: ink, copies: 32)]                        // at least as many copies as glyphs
//     ItemVertex word(ItemVertex v)
//     {
//         Glyph g = play[glyphs.at(copy, play[0])];
//         return glyphs.quad(v, g, copy, middle - g.run * 0.5);
//     }
//
//     float4 ink(ItemInput i) => float4(1, 1, 1, glyphs.coverage(play[glyphs.at(copy, play[0])], i.local));
//
// The distance is true up to SPREAD pixels outside a letter, for outlines and glows.
module glyphs;
import xanadu.stage;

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

    /// The list's place for copy `nth`, given any glyph of it (`list[0]`).
    public uint at(uint nth, Glyph first) => nth < first.count ? nth : 0;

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
