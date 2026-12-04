// xanadu.text: one line of up to 20 Unicode characters as a value, and the shape that draws it.
// Supports ASCII, CJK, symbols and monochrome emoji (anything missing shows '?'); no wrapping. Text is mono unless
// made sans (`t.sans()`): then ASCII is set in the sans face, each letter its own width and each pair kerned.
//
//     Text t = text("桜ノ雨 ");          // a literal, written into the shader as codepoints
//     t.append(combo);                  // a number worked out here, on the GPU
//     c.paint(Label(t, 60).filled(), colours.white);
//     c.paint(Label(t, 60).haloed(12), colours.gold, blend.add);
//
// A Label or Letter is a shape like any other: moved, rotated, stroked, haloed, melted with others.
module text;
import xanadu.math;
import xanadu.stage;
import xanadu.shape;

/// Printable ASCII in the mono face, then in the sans face, then any non-ASCII glyphs used by shaders, as distance
/// fields written by the host (Rendering/Text/ShaderFont.cs, which has the same cell numbers).
/// @hidden
[Global] public StructuredBuffer<uint> fontField;

/// Sorted lookup table for non-ASCII glyphs: [0] = count, then pairs of (codepoint, (slot << 8) | advance).
/// @hidden
[Global] public StructuredBuffer<uint> fontGlyphs;

/// The sans face's printable ASCII: each one's advance (a float, in texels), then every pair's kerning, first character
/// major, a signed byte of quarter texels each, four to a uint.
/// @hidden
[Global] public StructuredBuffer<uint> fontKerning;

static const uint PRINTABLE = 95;
/// Which face a Text's ASCII is set in.
static const uint MONO = 0, SANS = 1;

// In the field's texels: half-width ASCII advance, widest cell advance (fits full-width CJK),
// a line's height, the room the field reaches past them, and the cell holding one character.
static const int ADVANCE = 24;
static const int MAX_ADVANCE = 44;
static const int LINE = 53;
static const int SPREAD = 16;
static const int CELL_WIDTH = MAX_ADVANCE + 2 * SPREAD;
static const int CELL_HEIGHT = LINE + 2 * SPREAD;

float fieldTexel(uint glyph, int2 at)
{
    uint byte = glyph * uint(CELL_WIDTH * CELL_HEIGHT) + uint(at.y * CELL_WIDTH + at.x);
    return float((fontField[byte >> 2] >> ((byte & 3) * 8)) & 255);
}

bool printable(uint code) => code >= 32 && code <= 126;

/// Resolves a Unicode codepoint to its cell slot in `fontField` and horizontal advance in texels, in `face`.
void lookupGlyph(uint code, uint face, out uint slot, out float adv)
{
    if (printable(code))
    {
        slot = code - 32 + (face == SANS ? PRINTABLE : 0);
        adv = face == SANS ? asfloat(fontKerning[code - 32]) : float(ADVANCE);
        return;
    }

    uint extra = fontGlyphs[0];
    uint lo = 0;
    uint hi = extra;
    while (lo < hi)
    {
        uint mid = (lo + hi) >> 1;
        if (fontGlyphs[1 + mid * 2] < code)
            lo = mid + 1;
        else
            hi = mid;
    }

    if (lo < extra && fontGlyphs[1 + lo * 2] == code)
    {
        uint meta = fontGlyphs[1 + lo * 2 + 1];
        slot = meta >> 8;
        adv = float(meta & 255);
        return;
    }

    slot = 63 - 32; // '?'
    adv = float(ADVANCE);
}

float glyphAdvance(uint code, uint face)
{
    uint slot;
    float adv;
    lookupGlyph(code, face, slot, adv);
    return adv;
}

/// How much closer (negative) or further the sans face sets `b` after `a`, in texels; 0 unless both are ASCII.
float kerning(uint a, uint b)
{
    if (!printable(a) || !printable(b))
        return 0;
    uint at = (a - 32) * PRINTABLE + (b - 32);
    int steps = int(fontKerning[PRINTABLE + (at >> 2)] << (24 - (at & 3) * 8)) >> 24;
    return float(steps) * 0.25;
}

/// Distance to a character slot, in texels, from a point measured from its own top left.
float glyphDistance(uint glyph, float2 p)
{
    float2 cell = p + float(SPREAD) - 0.5;
    float2 held = clamp(cell, float2(0), float2(CELL_WIDTH - 1, CELL_HEIGHT - 1));
    int2 low = min(int2(held), int2(CELL_WIDTH - 2, CELL_HEIGHT - 2));
    float2 f = held - float2(low);
    float value = lerp(lerp(fieldTexel(glyph, low), fieldTexel(glyph, low + int2(1, 0)), f.x),
        lerp(fieldTexel(glyph, low + int2(0, 1)), fieldTexel(glyph, low + int2(1, 1)), f.x), f.y);
    return (128.0 - value) * float(SPREAD) / 128.0 + length(cell - held);
}

/// One line of up to 20 Unicode characters. Start from a literal, text("SCORE ") or text("桜ノ雨"),
/// or empty, Text(); what doesn't fit is dropped.
public struct Text
{
    /// @hidden
    public uint codes[20];
    /// How many characters it holds.
    public uint count;
    /// @hidden
    public uint face;

    /// The most it holds.
    public static const uint most = 20;

    public __init()
    {
        codes = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        count = 0;
        face = MONO;
    }

    /// A copy set in the sans face: ASCII each letter its own width, every pair kerned.
    public Text sans()
    {
        Text made = this;
        made.face = SANS;
        return made;
    }

    /// How far the pen moves past character `i`: its advance, and in sans its kerning with the next.
    float step(uint i)
    {
        float adv = glyphAdvance(codes[i], face);
        if (face == SANS && i + 1 < count)
            adv += kerning(codes[i], codes[i + 1]);
        return adv;
    }

    /// What text("...") is written as.
    /// @hidden
    public static Text packed(uint length, uint codes[20])
    {
        Text made = Text();
        made.codes = codes;
        made.count = length;
        return made;
    }

    /// The character at `index`, as its Unicode codepoint.
    public uint code(uint index) => codes[index];

    /// One character by its Unicode codepoint (65 is 'A', 0x685C is '桜').
    [mutating]
    public void add(uint code)
    {
        if (count >= most)
            return;
        codes[count] = code;
        count++;
    }

    [mutating]
    public void append(Text other)
    {
        for (uint i = 0; i < other.count; i++)
            add(other.code(i));
    }

    /// A whole number's digits, padded with zeros to at least `digits`.
    [mutating]
    public void append(uint value, uint digits = 1)
    {
        uint length = 1;
        for (uint rest = value / 10; rest > 0; rest /= 10)
            length++;
        for (uint i = max(length, digits); i > 0; i--)
        {
            uint place = 1;
            for (uint n = 1; n < i && i <= 10; n++)
                place *= 10;
            add(48 + (i <= 10 ? value / place % 10 : 0));
        }
    }

    [mutating]
    public void append(int value)
    {
        if (value < 0)
            add(45);
        append(uint(abs(value)));
    }

    /// A number with `decimals` places, rounded; past four billion it stops there.
    [mutating]
    public void append(float value, uint decimals = 1)
    {
        uint scale = 1;
        for (uint i = 0; i < decimals; i++)
            scale *= 10;
        uint scaled = uint(min(round(abs(value) * float(scale)), 4.0e9));
        if (value < 0 && scaled > 0)
            add(45);
        append(scaled / scale);
        if (decimals == 0)
            return;
        add(46);
        append(scaled % scale, decimals);
    }

    /// A copy with it on the end: text("x").appended(combo).
    public Text appended(Text other)
    {
        Text made = this;
        made.append(other);
        return made;
    }

    public Text appended(uint value, uint digits = 1)
    {
        Text made = this;
        made.append(value, digits);
        return made;
    }

    public Text appended(int value)
    {
        Text made = this;
        made.append(value);
        return made;
    }

    public Text appended(float value, uint decimals = 1)
    {
        Text made = this;
        made.append(value, decimals);
        return made;
    }

    float totalTexels()
    {
        float total = 0;
        for (uint i = 0; i < count; i++)
            total += step(i);
        return total;
    }

    /// How wide it is set `height` tall.
    public float width(float height) => totalTexels() * height / float(LINE);

    /// Half-width character advance, set `height` tall.
    public float advance(float height) => float(ADVANCE) * height / float(LINE);

    /// Advance of the character at `index`, set `height` tall.
    public float advance(uint index, float height) => (index < count ? glyphAdvance(codes[index], face) : float(ADVANCE)) * height / float(LINE);

    /// The middle of the character at `index`, from the middle of the line.
    public float2 letterAt(uint index, float height)
    {
        float total = 0;
        float before = 0;
        float own = float(ADVANCE);
        for (uint i = 0; i < count; i++)
        {
            float moved = step(i);
            if (i < index)
                before += moved;
            else if (i == index)
                own = glyphAdvance(codes[i], face);
            total += moved;
        }
        return float2((before + own * 0.5 - total * 0.5) * height / float(LINE), 0);
    }

    /// The box round one character that holds all its distance reaches: the size of
    /// a quad to draw a character on its own.
    public float2 letterBox(float height) => float2(CELL_WIDTH, CELL_HEIGHT) * height / float(LINE);

    /// Signed distance from `p`, measured from the middle of the line set `height` tall:
    /// negative inside a character. It is true up to about 0.3 of the height outside.
    public float distance(float2 p, float height)
    {
        if (count == 0)
            return 1e5;
        float texels = float(LINE) / height;
        float total = totalTexels();
        float2 size = float2(total, LINE);
        float2 q = p * texels + size * 0.5;
        // Far from the line nothing is read: the distance to its box will do.
        float away = length(max(abs(q - size * 0.5) - size * 0.5, float2(0)));
        if (away > float(SPREAD))
            return away / texels;
        float x = 0;
        float nearest = 1e5;
        for (uint i = 0; i < count; i++)
        {
            uint slot;
            float adv;
            lookupGlyph(codes[i], face, slot, adv);
            if (q.x >= x - float(SPREAD) && q.x <= x + adv + float(SPREAD))
                nearest = min(nearest, glyphDistance(slot, q - float2(x, 0)));
            x += step(i);
        }
        return nearest / texels;
    }
}

/// A line of text as a shape, centred: `height` is the line's, capitals a bit over half of it.
public struct Label : IShape
{
    public Placement placement = Placement();
    public Text text;
    public float height;

    public __init(Text text, float height)
    {
        this.text = text;
        this.height = height;
    }

    public float local(float2 p) => text.distance(p, height);
}

/// One character of a text on its own, centred: for moving, turning or colouring
/// letters each their own way. Its middle in the line is text.letterAt(index, height).
public struct Letter : IShape
{
    public Placement placement = Placement();
    public Text text;
    public uint index;
    public float height;

    public __init(Text text, uint index, float height)
    {
        this.text = text;
        this.index = index;
        this.height = height;
    }

    public float local(float2 p)
    {
        if (index >= text.count)
            return 1e5;
        float texels = float(LINE) / height;
        uint slot;
        float adv;
        lookupGlyph(text.code(index), text.face, slot, adv);
        return glyphDistance(slot, p * texels + float2(adv, float(LINE)) * 0.5) / texels;
    }
}
