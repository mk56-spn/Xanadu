module engine.rich.glyphs;

// What laying a text out writes and drawing it reads: its glyphs, their shared style spans, their effects and the quads
// they are drawn as. Each text holds a power-of-two slice of richGlyphs (with 3x richQuads), richSpans and richEffects.

public pool Buffer richGlyphs { type: RichGlyph, rows: 4096 };
public pool Buffer richQuads { type: RichQuad, rows: 12288 };
public pool Buffer richSpans { type: RichSpan, rows: 1024 };
public pool Buffer richEffects { type: RichEffect, rows: 1024 };

public singleton RichMemory {
    uint epoch;
    uint rows;
    uint top;
    uint live;
    uint spanEpoch;
    uint spanRows;
    uint spanTop;
    uint spanLive;
    uint effectEpoch;
    uint effectRows;
    uint effectTop;
    uint effectLive;
}

bool preparePool(inout uint epoch, inout uint keptRows, inout uint top, inout uint live, uint rows, out uint growTo)
{
    growTo = 0;
    if (epoch == 0) epoch = 1;
    if (rows != keptRows) {
        keptRows = rows;
        top = 0;
        epoch++;
    } else if (top > rows) {
        if (live * 2 > rows) growTo = live * 2;
        else {
            top = 0;
            epoch++;
        }
    }
    live = 0;
    return growTo != 0;
}

/// Lets go of slices when they no longer fit the pools, growing pools when what is in use needs it.
public void PrepareRichMemory()
{
    uint grow = 0;
    uint epoch = RichMemory.epoch, rows = RichMemory.rows, top = RichMemory.top, live = RichMemory.live;
    if (preparePool(epoch, rows, top, live, min(richGlyphs.rows, richQuads.rows / 3), grow)) {
        richGlyphs.ensure(grow);
        richQuads.ensure(grow * 3);
    }
    RichMemory.epoch = epoch; RichMemory.rows = rows; RichMemory.top = top; RichMemory.live = live;

    epoch = RichMemory.spanEpoch; rows = RichMemory.spanRows; top = RichMemory.spanTop; live = RichMemory.spanLive;
    if (preparePool(epoch, rows, top, live, richSpans.rows, grow)) richSpans.ensure(grow);
    RichMemory.spanEpoch = epoch; RichMemory.spanRows = rows; RichMemory.spanTop = top; RichMemory.spanLive = live;

    epoch = RichMemory.effectEpoch; rows = RichMemory.effectRows; top = RichMemory.effectTop; live = RichMemory.effectLive;
    if (preparePool(epoch, rows, top, live, richEffects.rows, grow)) richEffects.ensure(grow);
    RichMemory.effectEpoch = epoch; RichMemory.effectRows = rows; RichMemory.effectTop = top; RichMemory.effectLive = live;
}

public uint richRoomFor(uint need, uint least)
{
    uint room = least;
    while (room < need) room *= 2;
    return room;
}

/// Per-glyph flags (high 16 bits of RichGlyph.spanFlags).
public const uint GlyphSpace = 1 << 0;
public const uint GlyphSpanStart = 1 << 1;
public const uint GlyphSpanEnd = 1 << 2;

/// Built-in style flags only (stored in RichSpan.flags). Effects are functions (engine.rich.effects).
public const uint RichBold = 1 << 0;
public const uint RichItalic = 1 << 1;
public const uint RichUnder = 1 << 2;
public const uint RichStrike = 1 << 3;
public const uint RichSpoiler = 1 << 4;
public const uint RichCursor = 1 << 5;
public const uint RichAlwaysShown = 1 << 6;  // keep unrevealed glyphs drawn (karaoke)
public const uint RichSpanHasInk = 1 << 7;   // span has at least one Ink effect
public const uint RichSpanHasUnder = 1 << 8; // span has at least one Under effect
public const uint RichSpanHasLetter = 1 << 9;
public const uint RichSpanOwn = 1 << 10;     // span has an effect of the game's own (engine.rich.own)
public const uint RichSpanOwnColours = 1 << 11; // one of them is an Ink or Under effect

/// Look selection tags: mutually exclusive, set at layout time. RichOwnComplex is drawn by the look a game with Ink or
/// Under effects of its own has.
public tag RichPlain;
public tag RichComplex;
public tag RichOwnComplex;

/// What an effect changes (_richEffectKinds), and whether it is the game's own.
public const uint RichKindLetter = 1, RichKindInk = 2, RichKindUnder = 4, RichKindOwn = 8;

/// The span flags an effect of `kinds` puts up.
public uint spanFlagsOf(uint kinds)
{
    bool own = (kinds & RichKindOwn) != 0u, colours = (kinds & (RichKindInk | RichKindUnder)) != 0u;
    return ((kinds & RichKindLetter) != 0u ? RichSpanHasLetter : 0u) | ((kinds & RichKindInk) != 0u ? RichSpanHasInk : 0u)
        | ((kinds & RichKindUnder) != 0u ? RichSpanHasUnder : 0u) | (own ? RichSpanOwn : 0u) | (own && colours ? RichSpanOwnColours : 0u);
}

/// RichState.flags.
public const uint RichLooksComplex = 1, RichShowsAll = 2, RichWearsOwn = 4;

/// A spoiler hovers as a link does, under its own id: this plus its first glyph's number.
public const uint RichSpoilerLink = 0x40000000;

/// Maximum effects on one span (nested outer effects included).
public const uint MaxSpanEffects = 4;

/// A letter-motion effect's state (runs per corner).
public struct Letter {
    float2 move;
    float2 stretch;
    float turn;
    float lean;
    float2 at;          // pen on baseline (target pixels)
    float middle;       // x middle of [rotate] span from text corner
    uint index;
    uint count;
    float size;
    float advance;
    float age;
    float reveal;       // 0..1 progress of reveal
    float alpha;        // multiplied into ink/under opacity (fade, blink)
    float4 box;         // text's DrawRect
};

/// An ink effect's state (runs per pixel on layer 2). An effect that draws past its letter sets `grow`, how far on each side
/// in ems (left, up, right, down); while `sizing` that is all it is asked for.
public struct Ink {
    float4 grow;
    bool sizing;
    float4 colour;
    float cover;
    float field;
    float2 q;
    float2 local;
    float2 at;
    float2 rectSize;
    float4 glow;
    float4 accent;
    float2 shadowOffset;
    float scale;
    float texel;
    float edge;
    float advance;
    uint slot;
    uint index;
    uint flags;
    bool bold;
    float age;
};

/// An under-layer effect's state (runs per pixel on layer 1). It sets `grow` and minds `sizing` as an Ink effect does.
public struct Under {
    float4 colour;
    float4 grow;
    bool sizing;
    bool cell;          // set while sizing: it covers its letter's whole width, spaces too
    float2 q;
    float2 local;
    float2 at;
    float2 rectSize;
    float4 glow;
    float4 shadow;
    float2 shadowOffset;
    float scale;
    float texel;
    float edge;
    float advance;
    uint slot;
    uint index;
    uint glyphFlags;
    float size;
    bool bold;
    float age;
};

/// How far past its letter an effect draws, in ems a side, and whether it covers its whole cell.
public struct RichReach {
    float4 grow;
    bool cell;
};

/// One attached effect: its FNV-1a id, up to 6 parameter words, and what drives its amount. 32 bytes.
public struct RichEffect {
    uint id;
    uint args[6];
    uint drive;         // 0 for a tag's; else a letter drive's number and 1 (low 2 bits) | its span's first glyph
};

/// One laid glyph: what differs from its neighbours. 36 bytes.
public struct RichGlyph {
    float2 at;          // the pen on the baseline, from the text's corner
    uint slot;          // its outline; NoGlyph draws none
    float revealAt;     // when it shows on the text's clock
    uint colour;        // stays here: a gradient differs a glyph
    float lineTop;      // its line's top, from the text's corner
    uint spanFlags;     // span offset (low 16) | GlyphSpace/GlyphSpanStart/GlyphSpanEnd (high 16)
    uint sourceAdvance; // markup byte (low 16) | advance, half (high 16)
    uint lineHeight;    // half
};

/// The style of a run of glyphs. 64 bytes.
public struct RichSpan {
    float size;
    float outline;
    float lean;         // built-in skew
    float turn;         // built-in rotate, radians
    float middle;       // a [rotate] span's x middle, from the text's corner
    uint accent;        // packed rgba8: outline colour
    uint back;          // background colour
    uint glow;          // glow colour
    uint shadow;        // shadow colour
    uint shadowOffset;  // two halves: x, y
    uint link;          // link id, 0 none
    uint flags;         // built-in Rich… bits
    uint effects;       // offset in text's richEffects slice (low 24) | count (high 8, 0..4)
    uint reveal;        // FNV-1a hash of [reveal=name] effect, 0 = default pop
    uint tagName;       // unknown tag name hash (for Phase D span naming)
    uint spare;
};

/// One quad of a text: glyph row (low 30 bits) | layer (high 2 bits: 0 back, 1 under/shadow/glow, 2 ink).
public struct RichQuad {
    uint packed;
};

public uint packHalf2(float2 v) { return (f32tof16(v.x) & 0xFFFF) | (f32tof16(v.y) << 16); }
public float2 unpackHalf2(uint p) { return float2(f16tof32(p & 0xFFFF), f16tof32(p >> 16)); }

public uint packSpanFlags(uint span, uint flags) { return (span & 0xFFFF) | (flags << 16); }
public uint glyphSpan(RichGlyph g) { return g.spanFlags & 0xFFFF; }
public uint glyphFlags(RichGlyph g) { return g.spanFlags >> 16; }

public uint packSourceAdvance(uint source, float advance) { return (source & 0xFFFF) | (f32tof16(advance) << 16); }
public uint glyphSource(RichGlyph g) { return g.sourceAdvance & 0xFFFF; }
public float glyphAdvance(RichGlyph g) { return f16tof32(g.sourceAdvance >> 16); }

public uint packLineHeight(float h) { return f32tof16(h) & 0xFFFF; }
public float glyphLineHeight(RichGlyph g) { return f16tof32(g.lineHeight & 0xFFFF); }

public uint packSpanEffects(uint offset, uint count) { return (offset & 0xFFFFFF) | (count << 24); }
public uint spanEffectOffset(RichSpan sp) { return sp.effects & 0xFFFFFF; }
public uint spanEffectCount(RichSpan sp) { return sp.effects >> 24; }

public RichQuad packQuad(uint glyph, uint layer) { RichQuad q = { (glyph & 0x3FFFFFFF) | (layer << 30) }; return q; }
public uint quadGlyph(RichQuad q) { return q.packed & 0x3FFFFFFF; }
public uint quadLayer(RichQuad q) { return q.packed >> 30; }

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
