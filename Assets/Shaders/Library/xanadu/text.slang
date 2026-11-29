// xanadu.text: one line of up to 20 characters as a value, and the shape that draws it.
// Monospaced, plain ASCII (anything else shows '?'), no kerning or wrapping.
//
//     Text t = text("COMBO ");          // a literal, written into the shader as numbers
//     t.append(combo);                  // a number worked out here, on the GPU
//     c.paint(Label(t, 60).filled(), colours.white);
//     c.paint(Label(t, 60).haloed(12), colours.gold, blend.add);
//
// A Label is a shape like any other: moved, rotated, stroked, haloed, melted with
// others. A Text is 24 bytes, so a particle can carry its own.
module text;
import xanadu.math;
import xanadu.stage;
import xanadu.shape;

/// The mono font's printable ASCII as distance fields, written by the host
/// (Rendering/Text/ShaderFont.cs, which has the same cell numbers).
/// @hidden
[Global] public StructuredBuffer<uint> fontField;

// In the field's texels: a character's advance, a line's height, the room the field
// reaches past them, and the cell holding one character.
static const int ADVANCE = 24;
static const int LINE = 53;
static const int SPREAD = 16;
static const int CELL_WIDTH = ADVANCE + 2 * SPREAD;
static const int CELL_HEIGHT = LINE + 2 * SPREAD;

float fieldTexel(uint glyph, int2 at)
{
    uint byte = glyph * uint(CELL_WIDTH * CELL_HEIGHT) + uint(at.y * CELL_WIDTH + at.x);
    return float((fontField[byte >> 2] >> ((byte & 3) * 8)) & 255);
}

/// Distance to a character, in texels, from a point measured from its own top left.
float glyphDistance(uint code, float2 p)
{
    uint glyph = (code >= 32 && code <= 126 ? code : 63) - 32;
    float2 cell = p + float(SPREAD) - 0.5;
    float2 held = clamp(cell, float2(0), float2(CELL_WIDTH - 1, CELL_HEIGHT - 1));
    int2 low = min(int2(held), int2(CELL_WIDTH - 2, CELL_HEIGHT - 2));
    float2 f = held - float2(low);
    float value = lerp(lerp(fieldTexel(glyph, low), fieldTexel(glyph, low + int2(1, 0)), f.x),
        lerp(fieldTexel(glyph, low + int2(0, 1)), fieldTexel(glyph, low + int2(1, 1)), f.x), f.y);
    return (128.0 - value) * float(SPREAD) / 128.0 + length(cell - held);
}

/// One line of up to 20 characters. Start from a literal, text("SCORE "), or
/// empty, Text(); what doesn't fit is dropped.
public struct Text
{
    /// @hidden
    public uint words[5];
    /// How many characters it holds.
    public uint count;

    /// The most it holds.
    public static const uint most = 20;

    public __init()
    {
        words = { 0, 0, 0, 0, 0 };
        count = 0;
    }

    /// What text("...") is written as.
    /// @hidden
    public static Text packed(uint length, uint a, uint b, uint c, uint d, uint e)
    {
        Text made = Text();
        made.words = { a, b, c, d, e };
        made.count = length;
        return made;
    }

    /// The character at `index`, as its ASCII code.
    public uint code(uint index) => (words[index >> 2] >> ((index & 3) * 8)) & 255;

    /// One character by its ASCII code (65 is A).
    [mutating]
    public void add(uint code)
    {
        if (count >= most)
            return;
        words[count >> 2] |= (code & 255) << ((count & 3) * 8);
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

    /// How wide it is set `height` tall.
    public float width(float height) => float(count * ADVANCE) * height / float(LINE);

    /// From one character's middle to the next, set `height` tall.
    public float advance(float height) => float(ADVANCE) * height / float(LINE);

    /// The middle of the character at `index`, from the middle of the line.
    public float2 letterAt(uint index, float height) => float2((float(index) - (float(count) - 1) * 0.5) * advance(height), 0);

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
        float2 size = float2(count * ADVANCE, LINE);
        float2 q = p * texels + size * 0.5;
        // Far from the line nothing is read: the distance to its box will do.
        float away = length(max(abs(q - size * 0.5) - size * 0.5, float2(0)));
        if (away > float(SPREAD))
            return away / texels;
        // Only the character under the point and its neighbours can be within reach.
        int under = clamp(int(floor(q.x / float(ADVANCE))), 0, int(count) - 1);
        float nearest = 1e5;
        for (int i = max(under - 1, 0); i <= min(under + 1, int(count) - 1); i++)
            nearest = min(nearest, glyphDistance(code(uint(i)), q - float2(i * ADVANCE, 0)));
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
        return glyphDistance(text.code(index), p * texels + float2(ADVANCE, LINE) * 0.5) / texels;
    }
}
