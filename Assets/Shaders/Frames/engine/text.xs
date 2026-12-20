module engine.text;

// A line of text on an entity: its characters in a Text, drawn in the entity's DrawRect on its Target by its DrawOrder.
//
//     prefab Title : Words { DrawRect(float4(0, 0, 600, 60)); DrawOrder(2); }
//     void ShowCombo(ref Text t, Combo, Play p) { textClear(t); textAdd(t, "COMBO "); textAdd(t, p.combo); }
//     void Frame() { …; text.Layout(); }
//
// Layout gives each character its place along the line; a pixel then finds the characters near it by halving, so a line is
// one rect however long. The glyphs are the host's font strip: two faces as multi-channel distance fields, a cell per
// character from ' ', the sans face on the top row and the mono face below, then a row of texels a face with advances and
// stems (Rendering/Text/SpineFont.cs bakes it and says these numbers again). Text is fitted to the pixel grid: baselines,
// x-heights, capitals and stems start on whole pixels.

public const uint TextMost = 64;       // characters a line holds
public const uint TextLeft = 0, TextCentre = 1, TextRight = 2;

const uint TextFirst = 32;             // ' '
const uint TextCount = 127;            // printable ASCII, then SpineFontStrip.Extras: 127..158
const float TextEm = 40;              // texels the font was drawn at
const float TextAdvance = 24;         // a mono character's advance at TextEm
const float TextLineHeight = 53;      // a line at TextEm
const float TextBaseline = 41;        // baseline from the line's top at TextEm
const float TextSpread = 16;          // field reach past the ink, texels
const float TextInkReach = 4;         // reach of the RGB field either side of the edge, texels
const float TextCellW = 76;           // the widest advance (44) + 2 * TextSpread
const float TextCellH = 85;           // TextLineHeight + 2 * TextSpread
const float TextPenSteps = 16;        // a kept pen's steps a pixel

[Default(0)] uniform uint textFont;     // the strip's bindless index; 0 until the host has uploaded it

/// One line of text: fill it with textClear, textAdd, textPut and textFixed. `size` is the em in pixels, `align` where the
/// line sits in its rect, `mono` 1 for code and columns. `pens` and `width` (pixels) are Layout's.
public component Text {
    uint4 chars[4];     // four characters a uint, low byte first
    uint4 pens[8];      // where each character is drawn, from the line's left, two a uint
    uint count;
    float width;
    uint laid;          // what the pens were worked out from
    float size = 32;
    float4 colour = float4(1, 1, 1, 1);
    uint align = 0;
    uint mono = 0;
}

/// An entity that is a line of text. A Text on an entity not made from Words is drawn by that entity's own look (textInk).
public prefab Words { Text; DrawRect; DrawOrder; }

/// Every Text has its characters placed and its width known.
public void Layout() { PlaceCharacters(); }

uint textAt(Text t, uint i) { return (t.chars[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF; }

uint textSlot(uint code) { return clamp(code, TextFirst, TextFirst + TextCount - 1) - TextFirst; }

/// Where `q` (0..1 over a cell) of character `code`'s cell sits in the strip.
float2 textStripUv(uint code, uint mono, float2 q)
{
    return float2((float(textSlot(code)) + q.x) / float(TextCount), (float(min(mono, 1)) + q.y) * TextCellH / (2 * TextCellH + 2));
}

/// How far inside character `code`'s edge the point `at` of its cell is, in texels at TextEm: negative outside.
public float textDistance(uint code, uint mono, float2 at)
{
    float4 t = sampleTextureLod(textFont, textStripUv(code, mono, at / float2(TextCellW, TextCellH)), 0);
    float sharp = (max(min(t.r, t.g), min(max(t.r, t.g), t.b)) - 0.5) * 2 * TextInkReach;
    float wide = (t.a - 128.0 / 255) * 2 * TextSpread;
    return lerp(sharp, wide, smoothstep(0.6 * TextInkReach, 0.9 * TextInkReach, abs(wide)));
}

/// How far below its line's top a line's baseline is drawn: whole pixels.
float textBase(float size) { return round(TextBaseline * size / TextEm); }

/// The whole pixel a line whose top is at `top` is drawn from, so its baseline is on the pixel nearest its true place.
float textTop(float top, float size) { return round(top + TextBaseline * size / TextEm) - textBase(size); }

/// Where `above` pixels over the baseline is in the font, in texels at TextEm: x-heights and capitals are stretched to
/// whole pixels, less and less as text grows past 32 pixels.
float textUp(float above, uint mono, float size)
{
    float s = size / TextEm, plain = above / s;
    if (above <= 0 || size >= 48) return plain;
    float2 font = mono != 0 ? float2(22, 29.2) : float2(19.12, 26.4);    // x-height, capitals
    float x = max(round(font.x * s), 1), capital = max(round(font.y * s), x + 1);
    float up = above < x ? above * font.x / x
        : above < capital ? font.x + (above - x) * (font.y - font.x) / (capital - x)
        : font.y + (above - capital) / s;
    return lerp(up, plain, saturate((size - 32) / 16));
}

/// Where character `code`'s pen is drawn for a pen at `pen` pixels along its line: moved, by half a pixel at most, so its
/// stem starts on a whole pixel; less and less as text grows past 32 pixels.
float textPen(float pen, uint code, uint mono, float size)
{
    if (textFont == 0 || size >= 48) return pen;
    float stem = round(loadTexture(textFont, int2(int(textSlot(code)), 2 * int(TextCellH) + int(min(mono, 1)))).b * 255) * 0.2 * size / TextEm;
    return lerp(round(pen + stem) - stem, pen, saturate((size - 32) / 16));
}

/// Character `code`'s ink at `p`, pixels from its drawn pen (textPen) on its line's top (textTop), drawn `size` pixels
/// to the em: 0..1, antialiased over one pixel. It needs no derivatives, so it may sit in a branch.
public float textGlyphInk(uint code, uint mono, float2 p, float size)
{
    float s = size / TextEm;
    float2 at = float2(p.x / s, TextBaseline - textUp(textBase(size) - p.y, mono, size)) + TextSpread;
    if (any(at < 0) || at.x > TextCellW || at.y > TextCellH) return 0;
    return saturate(textDistance(code, mono, at) * s + 0.5);
}

/// A character's advance at TextEm in the given face.
float textAdvanceOf(uint code, uint mono)
{
    if (mono != 0) return TextAdvance;
    if (textFont == 0) return TextAdvance * 0.5;
    float2 t = loadTexture(textFont, int2(int(textSlot(code)), 2 * int(TextCellH))).rg * 255;
    return round(t.x) + round(t.y) / 256;
}

/// A line's height in pixels.
public float textHeight(float size) { return TextLineHeight * size / TextEm; }

public void textClear(inout Text t) { for (uint i = 0; i < 4; i++) t.chars[i] = uint4(0); t.count = 0; }

// What the strip has past ASCII, in its order: …—–·×÷°±→←↑↓▶◀└─│•§‘’“”≤≥≠²³µπéü
static const uint TextExtras[32] = {
    0x2026, 0x2014, 0x2013, 0xB7, 0xD7, 0xF7, 0xB0, 0xB1, 0x2192, 0x2190, 0x2191, 0x2193, 0x25B6, 0x25C0, 0x2514, 0x2500,
    0x2502, 0x2022, 0xA7, 0x2018, 0x2019, 0x201C, 0x201D, 0x2264, 0x2265, 0x2260, 0xB2, 0xB3, 0xB5, 0x3C0, 0xE9, 0xFC
};

/// One more character, by its code point: '?' for one the font lacks, nothing once the line is full.
public void textPut(inout Text t, uint point)
{
    if (t.count >= TextMost) return;
    uint code = point >= TextFirst && point < 127 ? point : 63;
    for (uint k = 0; k < 32 && point >= 127; k++)
        if (TextExtras[k] == point) code = 127 + k;
    uint i = t.count++;
    t.chars[i >> 4][(i >> 2) & 3] |= code << ((i & 3) * 8);
}

/// The characters of a string: textAdd(t, "COMBO ").
public void textAdd(inout Text t, Characters s) { for (uint i = 0; i < s.count; i++) textPut(t, s.points[i]); }

/// A whole number, with zeros before it until it is `digits` long: textAdd(t, p.combo).
public void textAdd(inout Text t, uint v, uint digits = 1)
{
    uint p = 1;
    for (uint n = 1; n < 10 && (n < digits || v / p >= 10); n++) p *= 10;
    for (; p > 0; p /= 10) textPut(t, 48 + (v / p) % 10);
}

public void textAdd(inout Text t, int v, uint digits = 1)
{
    if (v < 0) textPut(t, 45);
    textAdd(t, uint(abs(v)), digits);
}

/// A number with `decimals` digits after the point, rounded.
public void textFixed(inout Text t, float v, uint decimals)
{
    uint scale = 1;
    for (uint k = 0; k < decimals; k++) scale *= 10;
    uint whole = uint(round(abs(v) * float(scale)));
    if (v < 0 && whole != 0) textPut(t, 45);
    textAdd(t, whole / scale);
    if (decimals == 0) return;
    textPut(t, 46);
    textAdd(t, whole % scale, decimals);
}

void PlaceCharacters(ref Text t)
{
    uint n = min(t.count, TextMost), key = textFont * 31 + n * 2 + t.mono + asuint(t.size) * 16777619;
    for (uint k = 0; k < 4; k++)
        for (uint j = 0; j < 4; j++) key = (key ^ t.chars[k][j]) * 16777619 + (key >> 15);
    key |= 1;
    if (t.laid == key) return;
    t.laid = key;
    for (uint k = 0; k < 8; k++) t.pens[k] = uint4(0);
    float s = t.size / TextEm, pen = 0;
    for (uint i = 0; i < n; i++) {
        uint code = textAt(t, i);
        // A pen may be drawn half a pixel before the line's left, so a pixel is added to every one kept.
        uint kept = uint(clamp(round((textPen(pen * s, code, t.mono, t.size) + 1) * TextPenSteps), 0, 65535));
        t.pens[i >> 3][(i >> 1) & 3] |= kept << ((i & 1) * 16);
        pen += textAdvanceOf(code, t.mono);
    }
    t.width = pen * s;
}

uint charAtOf(Text* t, uint i) { return (t.chars[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF; }

float penAt(Text* t, uint i) { return float((t.pens[i >> 3][(i >> 1) & 3] >> ((i & 1) * 16)) & 0xFFFF) / TextPenSteps - 1; }

/// How much of a line laid in `rect` covers the point `at`, both in the same pixels: 0..1. It takes the Text where it is
/// (`at<Text>(e)`), for a pixel needs only the few characters near it.
public float textInk(Text* t, float4 rect, float2 at)
{
    uint n = min(t.count, TextMost);
    float left = round(rect.x + (rect.z - t.width) * 0.5 * float(t.align));
    at -= float2(left, textTop(rect.y + (rect.w - textHeight(t.size)) * 0.5, t.size));

    // The last character whose ink can have begun by this pixel, then back over those that can still reach it.
    float reach = TextInkReach * t.size / TextEm + 1, ink = 0;
    uint lo = 0, hi = n;
    while (lo < hi) {
        uint mid = (lo + hi) / 2;
        if (penAt(t, mid) <= at.x + reach) lo = mid + 1; else hi = mid;
    }
    for (uint i = lo; i > 0; i--) {
        float x = at.x - penAt(t, i - 1);
        uint code = charAtOf(t, i - 1);
        if (x > (TextCellW - 2 * TextSpread) * t.size / TextEm + reach) break;
        ink = max(ink, textGlyphInk(code, t.mono, float2(x, at.y), t.size));
    }
    return ink;
}

colour TextLook(Entity e, in Text t, in DrawRect r, Words, Pixel px)
{
    return float4(t.colour.rgb, t.colour.a * textInk(at<Text>(e), r.rect, r.rect.xy + r.rect.zw * 0.5 + px.local));
}
