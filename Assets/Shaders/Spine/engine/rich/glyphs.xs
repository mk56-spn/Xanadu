module engine.rich.glyphs;

// What laying a text out writes and drawing it reads: its glyphs and the quads they are drawn as, kept from the frame a
// text was laid until it changes. Each text holds a slice of richGlyphs (and three times as many richQuads): a power of two
// rows, handed out from a counter. Text that is laid again keeps its slice while it fits.

public pool Buffer richGlyphs { type: RichGlyph, rows: 4096 };
public pool Buffer richQuads { type: RichQuad, rows: 12288 };

public singleton RichMemory {
    uint epoch = 1;         // moves on when every slice is let go: each text then lays itself out again
    uint rows;              // richGlyphs' rows the slices were handed out from
    uint top;               // rows handed out, past the pool's end when a text found no room
    uint live;              // rows the texts of last frame asked for
}

/// Lets go of every slice when they no longer fit the pools, growing the pools when what is in use needs it. Call it once,
/// before any text is laid out.
public void PrepareRichMemory()
{
    uint rows = min(richGlyphs.rows, richQuads.rows / 3);
    if (rows != RichMemory.rows) {
        RichMemory.rows = rows;
        RichMemory.top = 0;
        RichMemory.epoch++;
    } else if (RichMemory.top > rows) {
        if (RichMemory.live * 2 > rows) {
            richGlyphs.ensure(RichMemory.live * 2);
            richQuads.ensure(RichMemory.live * 6);
        } else {
            RichMemory.top = 0;
            RichMemory.epoch++;
        }
    }
    RichMemory.live = 0;
}

/// The rows a text of `length` bytes is given: every glyph comes from at least a byte.
public uint richRoomFor(uint length)
{
    uint room = 16;
    while (room < length) room *= 2;
    return room;
}

public const uint RichBold = 1 << 0;
public const uint RichItalic = 1 << 1;
public const uint RichUnder = 1 << 2;
public const uint RichStrike = 1 << 3;
public const uint RichWave = 1 << 4;
public const uint RichShake = 1 << 5;
public const uint RichTornado = 1 << 6;
public const uint RichPulse = 1 << 7;
public const uint RichRainbow = 1 << 8;
public const uint RichGlitch = 1 << 9;
public const uint RichSwing = 1 << 10;
public const uint RichBounce = 1 << 11;
public const uint RichShimmer = 1 << 12;
public const uint RichSpin = 1 << 13;
public const uint RichNeon = 1 << 14;
public const uint RichSpace = 1 << 15;      // a space: wraps, stretches when justified, draws only its decorations
public const uint RichFire = 1 << 16;
public const uint RichChrome = 1 << 17;
public const uint RichEmboss = 1 << 18;
public const uint RichInner = 1 << 19;
public const uint RichHologram = 1 << 20;
public const uint RichMark = 1 << 21;
public const uint RichSpoiler = 1 << 22;
public const uint RichBlink = 1 << 23;
public const uint RichCursor = 1 << 24;
public const uint RichSpanStart = 1 << 25;  // the first glyph of a [mark] or [spoiler]: its rounded end
public const uint RichSpanEnd = 1 << 26;    // the last
public const uint RichRevealShift = 27;     // three bits: how a typed glyph appears
public const uint RichRevealMask = 7;
public const uint RevealPop = 0, RevealDrop = 1, RevealFade = 2, RevealType = 3, RevealDissolve = 4, RevealBurn = 5, RevealJelly = 6;

/// A spoiler hovers as a link does, under its own id: this plus its first glyph's number.
public const uint RichSpoilerLink = 0x40000000;

/// One laid glyph. Positions are in pixels from the text's rect (its top left), so a text that moves isn't laid again.
public struct RichGlyph {
    float2 at;              // the pen on the baseline
    float size;             // the em, in pixels
    uint slot;              // its outline in the glyph cache; NoGlyph draws none
    float lineTop;          // its line's top and height
    float lineHeight;
    float advance;
    uint index;             // its number in the text
    uint flags;             // Rich… bits
    uint link;              // the link it is part of, 0 none
    float revealAt;         // when it shows on the text's clock
    float outline;          // outline width, em
    uint colour, accent, back, glow, shadow, inner;     // packed rgba8: fill, outline, background, glow, shadow, inner shadow
    float2 motion;          // an effect's amplitude (pixels) and frequency
    float2 shadowOffset;
    float2 turn;            // a [rotate] span's radians, the glyph's own skew
    float fromMiddle;       // the pen's x from the middle of a [rotate] span
    uint source;            // the markup byte its character or cluster starts at
};

/// One quad of a text: a glyph, and which of its layers (0 its background, 1 its shadow and glow, 2 its ink).
public struct RichQuad {
    uint glyph;             // its row in richGlyphs
    uint layer;
};

public uint packColour(float4 c)
{
    uint4 b = uint4(saturate(c) * 255 + 0.5);
    return b.x | (b.y << 8) | (b.z << 16) | (b.w << 24);
}

public float4 unpackColour(uint c) { return float4(uint4(c, c >> 8, c >> 16, c >> 24) & 0xFF) / 255.0; }

public float richHash(uint a, uint b)
{
    uint h = (a * 0x9E3779B1) ^ ((b + 0x7F4A7C15) * 0x85EBCA77);
    h ^= h >> 15;
    h *= 0x2C1B3C6D;
    h ^= h >> 12;
    return float(h & 0xFFFF) / 65535.0;
}

public float3 richHue(float h)
{
    float3 p = abs(frac(float3(h, h + 2.0 / 3.0, h + 1.0 / 3.0)) * 6 - 3);
    return saturate(p - 1);
}
