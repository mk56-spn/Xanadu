module engine.text;

// A line of text on an entity. The characters are in Text; the line is drawn in the entity's DrawRect.
//
//     prefab Title : TextLine { DrawRect(float4(0, 0, 600, 60)); DrawOrder(2); }
//     void UpdateCombo(ref Text t, Combo) { textClear(t); textAdd(t, "COMBO "); textAdd(t, Play.combo); }
//     void Frame() { …; text.Layout(); }
//
// makeText gives a Text its words where the entity is made: `cmd.Spawn(TextLine, makeText("Songs", 56))`, or in a prefab,
// `prefab Heading : TextLine { makeText("Songs", 56); }`. setText replaces the words of an entity's Text.
//
// Layout computes the position of each character. The pixel shader finds the characters near a pixel by binary search, so a
// line is a single rect of any length. Glyphs come from the host's font strip: multi-channel distance fields, one cell per
// character from ' ' and a row of cells per face (Sans, Mono, …), then one row of texels per face with advances and stems.
// Rendering/Text/SpineFont.cs bakes the strip and must use the same constants as below. Baselines, x-heights, capitals and
// stems are snapped to whole pixels.

public const uint MaxTextChars = 64;       // characters per line
/// Values of Text.face. Mono is for source code only.
public const uint Sans = 0, Mono = 1, SansLight = 2, SansSemibold = 3, SansBold = 4;
const uint TextFaces = 5;
public const uint TextLeft = 0, TextCentre = 1, TextRight = 2;

const uint TextFirst = 32;             // ' '
const uint TextCount = 127;            // printable ASCII, then SpineFontStrip.Extras: 127..158
public const float TextEm = 40;              // texels per em in the strip
public const float TextAdvance = 24;         // a mono character's advance at TextEm
const float TextLineHeight = 53;      // a line at TextEm
const float TextBaseline = 41;        // baseline from the line's top at TextEm
const float TextSpread = 16;          // distance field range outside the glyph, texels
const float TextEdgeReach = 4;         // RGB field range on either side of the edge, texels
const float TextCellW = 76;           // the widest advance (44) + 2 * TextSpread
const float TextCellH = 85;           // TextLineHeight + 2 * TextSpread
const float TextPenSteps = 16;        // stored pen positions per pixel

[Default(0)] uniform uint textFont;     // bindless index of the strip; 0 until the host uploads it

/// One line of text. Fill it with textClear, textAdd, textAddChar and textAddFixed. `size` is the em in pixels, `align` is
/// TextLeft, TextCentre or TextRight, `face` is Sans, Mono, SansLight, SansSemibold or SansBold, and `tracking` is extra space after
/// each character, as a share of the em. Layout writes `pens`, `width` (pixels) and
/// `layoutKey`.
public component Text {
    uint4 chars[4];     // four characters per uint, low byte first
    uint4 pens[8];      // x position of each character from the line's left, two per uint
    uint count;
    float width;
    uint layoutKey;     // hash of the text the pens were computed from
    float size = 32;
    float4 colour = float4(1, 1, 1, 1);
    uint align = 0;
    uint face = 0;
    float tracking = 0;
}

/// An entity that draws its Text. An entity without the TextLine prefab has to draw its Text in its own look (textCoverage).
public prefab TextLine { Text; DrawRect; DrawOrder; }

/// Computes the character positions and width of every Text that changed.
public void Layout() { LayoutText(); }

uint charAtIndex(Text t, uint i) { return (t.chars[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF; }

uint textSlot(uint code) { return clamp(code, TextFirst, TextFirst + TextCount - 1) - TextFirst; }

/// The strip UV of point `q` (0..1) in the cell of character `code`.
float2 textStripUv(uint code, uint face, float2 q)
{
    return float2((float(textSlot(code)) + q.x) / float(TextCount), (float(face) + q.y) * TextCellH / (float(TextFaces) * (TextCellH + 1)));
}

/// Signed distance from point `at` in the cell of character `code` to the glyph's edge, in texels at TextEm. Positive is inside.
public float textDistance(uint code, uint face, float2 at)
{
    float4 t = sampleTextureLod(textFont, textStripUv(code, face, at / float2(TextCellW, TextCellH)), 0);
    float sharp = (max(min(t.r, t.g), min(max(t.r, t.g), t.b)) - 0.5) * 2 * TextEdgeReach;
    float wide = (t.a - 128.0 / 255) * 2 * TextSpread;
    return lerp(sharp, wide, smoothstep(0.6 * TextEdgeReach, 0.9 * TextEdgeReach, abs(wide)));
}

/// Distance from the top of a line to its baseline, rounded to whole pixels.
float snappedBaseline(float size) { return round(TextBaseline * size / TextEm); }

/// The top of a line, moved so that its baseline is on the nearest whole pixel.
public float snappedTop(float top, float size) { return round(top + TextBaseline * size / TextEm) - snappedBaseline(size); }

/// Converts a height above the baseline from pixels to texels at TextEm, with x-height and capital height snapped to whole
/// pixels. Snapping fades out between 32 and 48 pixels.
float snapGlyphHeight(float above, uint face, float size)
{
    float s = size / TextEm, plain = above / s;
    if (above <= 0 || size >= 48) return plain;
    float2 font = face == Mono ? float2(22, 29.2) : float2(19.12, 26.4);    // x-height, capitals
    float x = max(round(font.x * s), 1), capital = max(round(font.y * s), x + 1);
    float up = above < x ? above * font.x / x
        : above < capital ? font.x + (above - x) * (font.y - font.x) / (capital - x)
        : font.y + (above - capital) / s;
    return lerp(up, plain, saturate((size - 32) / 16));
}

/// Moves the pen position of character `code` by up to half a pixel so that its stem starts on a whole pixel. Snapping fades
/// out between 32 and 48 pixels.
public float snapPen(float pen, uint code, uint face, float size)
{
    if (textFont == 0 || size >= 48) return pen;
    float stem = round(loadTexture(textFont, int2(int(textSlot(code)), int(TextFaces) * int(TextCellH) + int(face))).b * 255) * 0.2 * size / TextEm;
    return lerp(round(pen + stem) - stem, pen, saturate((size - 32) / 16));
}

/// Coverage (0..1, antialiased) of character `code` at `p`, in pixels from its snapped pen position (snapPen) and the line's
/// snapped top (snappedTop). It uses no derivatives, so it can be called inside a branch.
public float glyphCoverage(uint code, uint face, float2 p, float size)
{
    float s = size / TextEm;
    float2 at = float2(p.x / s, TextBaseline - snapGlyphHeight(snappedBaseline(size) - p.y, face, size)) + TextSpread;
    if (any(at < 0) || at.x > TextCellW || at.y > TextCellH) return 0;
    return saturate(textDistance(code, face, at) * s + 0.5);
}

/// Advance of a character in texels at TextEm.
float textAdvanceOf(uint code, uint face)
{
    if (face == Mono) return TextAdvance;
    if (textFont == 0) return TextAdvance * 0.5;
    float2 t = loadTexture(textFont, int2(int(textSlot(code)), int(TextFaces) * int(TextCellH) + int(face))).rg * 255;
    return round(t.x) + round(t.y) / 256;
}

/// How far a character moves the pen, in pixels.
public float textAdvance(uint code, uint face, float size) { return textAdvanceOf(code, face) * size / TextEm; }

/// A line's height in pixels.
public float textHeight(float size) { return TextLineHeight * size / TextEm; }

public void textClear(inout Text t) { for (uint i = 0; i < 4; i++) t.chars[i] = uint4(0); t.count = 0; }

// Characters in the strip after ASCII, in order: …—–·×÷°±→←↑↓▶◀└─│•§‘’“”≤≥≠²³µπéü
static const uint TextExtras[32] = {
    0x2026, 0x2014, 0x2013, 0xB7, 0xD7, 0xF7, 0xB0, 0xB1, 0x2192, 0x2190, 0x2191, 0x2193, 0x25B6, 0x25C0, 0x2514, 0x2500,
    0x2502, 0x2022, 0xA7, 0x2018, 0x2019, 0x201C, 0x201D, 0x2264, 0x2265, 0x2260, 0xB2, 0xB3, 0xB5, 0x3C0, 0xE9, 0xFC
};

/// Appends a character by code point. Characters missing from the font become '?'. Does nothing if the line is full.
public void textAddChar(inout Text t, uint point)
{
    if (t.count >= MaxTextChars) return;
    uint code = point >= TextFirst && point < 127 ? point : '?';
    for (uint k = 0; k < 32 && point >= 127; k++)
        if (TextExtras[k] == point) code = 127 + k;
    uint i = t.count++;
    t.chars[i >> 4][(i >> 2) & 3] |= code << ((i & 3) * 8);
}

/// The code point of character `i`.
public uint textGetChar(Text t, uint i)
{
    uint code = charAtIndex(t, i);
    return code >= 127 && code < 159 ? TextExtras[code - 127] : code;
}

/// Removes `count` characters, starting at character `first`.
public void textRemove(inout Text t, uint first, uint count)
{
    Text old = t;
    textClear(t);
    for (uint i = 0; i < old.count; i++)
        if (i < first || i >= first + count) textAddChar(t, textGetChar(old, i));
}

/// Inserts a character by code point before character `at`. Does nothing if the line is full.
public void textInsertChar(inout Text t, uint at, uint point)
{
    if (t.count >= MaxTextChars) return;
    Text old = t;
    textClear(t);
    for (uint i = 0; i <= old.count; i++) {
        if (i == at) textAddChar(t, point);
        if (i < old.count) textAddChar(t, textGetChar(old, i));
    }
}

/// Appends a string: textAdd(t, "COMBO ").
public void textAdd(inout Text t, Characters s) { for (uint i = 0; i < s.count; i++) textAddChar(t, s.points[i]); }

/// A slice of code points in an inbox or buffer: `count` points starting at `at`.
public struct TextRange { uint at; uint count; };

/// Appends `r.count` code points from `points` starting at `r.at`, cutting to `most` characters with `…` when longer.
public void textAdd(inout Text t, uint* points, TextRange r, uint most = MaxTextChars)
{
    uint limit = min(most, MaxTextChars - t.count);
    if (r.count <= limit) {
        for (uint i = 0; i < r.count; i++) textAddChar(t, points[r.at + i]);
        return;
    }
    if (limit == 0) return;
    for (uint i = 0; i + 1 < limit; i++) textAddChar(t, points[r.at + i]);
    textAddChar(t, '…');
}

/// Appends up to 16 packed bytes from `row` (four bytes per uint, low byte first), stopping at the first 0.
public void textAddPacked(inout Text t, uint4 row)
{
    for (uint i = 0; i < 16; i++) {
        uint c = (row[i >> 2] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        textAddChar(t, c);
    }
}

/// Appends packed bytes from `words` starting at byte `first` for up to `count` characters, stopping at the first 0.
public void textAddPacked(inout Text t, uint* words, uint first, uint count)
{
    for (uint i = 0; i < count; i++) {
        uint k = first + i;
        uint c = (words[k >> 2] >> ((k & 3) * 8)) & 0xFF;
        if (c == 0) return;
        textAddChar(t, c);
    }
}

/// Appends an integer, zero-padded to at least `digits` digits: textAdd(t, p.combo).
public void textAdd(inout Text t, uint v, uint digits = 1)
{
    uint p = 1;
    for (uint n = 1; n < 10 && (n < digits || v / p >= 10); n++) p *= 10;
    for (; p > 0; p /= 10) textAddChar(t, '0' + (v / p) % 10);
}

public void textAdd(inout Text t, int v, uint digits = 1)
{
    if (v < 0) textAddChar(t, '-');
    textAdd(t, uint(abs(v)), digits);
}

/// Appends a number rounded to `decimals` decimal places.
public void textAddFixed(inout Text t, float v, uint decimals)
{
    uint scale = 1;
    for (uint k = 0; k < decimals; k++) scale *= 10;
    uint whole = uint(round(abs(v) * float(scale)));
    if (v < 0 && whole != 0) textAddChar(t, '-');
    textAdd(t, whole / scale);
    if (decimals == 0) return;
    textAddChar(t, '.');
    textAdd(t, whole % scale, decimals);
}

/// A Text with these words. `align` is TextLeft, TextCentre or TextRight.
public Text makeText(Characters words, float size = 32, uint align = TextLeft, uint face = Sans, float tracking = 0)
{
    Text t = {};
    t.size = size;
    t.align = align;
    t.face = face;
    t.tracking = tracking;
    textAdd(t, words);
    return t;
}

/// Replaces the words of an entity's Text, and keeps its size, colour and alignment.
public void setText(Entity e, Characters words) { Text* t = at<Text>(e); textClear(*t); textAdd(*t, words); }
public void setText(Entity e, uint number) { Text* t = at<Text>(e); textClear(*t); textAdd(*t, number); }
public void setText(Entity e, int number) { Text* t = at<Text>(e); textClear(*t); textAdd(*t, number); }

/// What is added to a space in small text, in texels at TextEm: snapping the letters to whole pixels takes from a narrow space.
float smallSpace(float size) { return 0.06 * TextEm * saturate((20 - size) / 6); }

void LayoutText(ref Text t) { layoutText(t); }

/// Computes a line's character positions and width, if its text has changed. Layout does this for every Text; call it only
/// to use the positions earlier in the frame.
public void layoutText(inout Text t)
{
    uint n = min(t.count, MaxTextChars), key = textFont * 31 + n * 2 + t.face * 7919 + asuint(t.size) * 16777619 + asuint(t.tracking) * 31;
    for (uint k = 0; k < 4; k++)
        for (uint j = 0; j < 4; j++) key = (key ^ t.chars[k][j]) * 16777619 + (key >> 15);
    key |= 1;
    if (t.layoutKey == key) return;
    t.layoutKey = key;
    for (uint k = 0; k < 8; k++) t.pens[k] = uint4(0);
    float s = t.size / TextEm, pen = 0;
    for (uint i = 0; i < n; i++) {
        uint code = charAtIndex(t, i);
        // Snapping can move a pen half a pixel left of the line, so pens are stored with 1 added.
        uint stored = uint(clamp(round((snapPen(pen * s, code, t.face, t.size) + 1) * TextPenSteps), 0, 65535));
        t.pens[i >> 3][(i >> 1) & 3] |= stored << ((i & 1) * 16);
        pen += textAdvanceOf(code, t.face) + t.tracking * TextEm + (code == ' ' && t.face != Mono ? smallSpace(t.size) : 0);
    }
    t.width = n == 0 ? 0 : (pen - t.tracking * TextEm) * s;
}

/// The font strip's code of character `i`, for textDistance.
public uint charAt(Text* t, uint i) { return (t.chars[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF; }

float penAt(Text* t, uint i) { return float((t.pens[i >> 3][(i >> 1) & 3] >> ((i & 1) * 16)) & 0xFFFF) / TextPenSteps - 1; }

/// The x position of the gap before character `i`, in pixels from the line's left. The gap after the last character is at
/// `i` = count.
public float textGapAt(Text* t, uint i) { return i < t.count ? max(penAt(t, i), 0) : t.width; }

/// The gap between characters that is closest to `x`, in pixels from the line's left.
public uint textGapNear(Text* t, float x)
{
    uint i = 0;
    while (i < t.count && x > 0.5 * (textGapAt(t, i) + textGapAt(t, i + 1))) i++;
    return i;
}

/// Coverage (0..1) of a line of text in `rect` at the point `at`, both in target pixels. Pass a pointer or a look's `in Text`
/// so that a pixel reads only the characters near it.
public float textCoverage(Text* t, float4 rect, float2 at)
{
    uint n = min(t.count, MaxTextChars);
    float left = round(rect.x + (rect.z - t.width) * 0.5 * float(t.align));
    at -= float2(left, snappedTop(rect.y + (rect.w - textHeight(t.size)) * 0.5, t.size));

    // Find the last character that can start before this pixel, then go back over the ones that can still reach it.
    float reach = TextEdgeReach * t.size / TextEm + 1, coverage = 0;
    // Most pixels of a widget with a line of text are nowhere near it.
    if (at.y < -reach || at.y > textHeight(t.size) + reach || at.x < -reach || at.x > t.width + reach) return 0;
    uint lo = 0, hi = n;
    while (lo < hi) {
        uint mid = (lo + hi) / 2;
        if (penAt(t, mid) <= at.x + reach) lo = mid + 1; else hi = mid;
    }
    for (uint i = lo; i > 0; i--) {
        float x = at.x - penAt(t, i - 1);
        uint code = charAt(t, i - 1);
        if (x > (TextCellW - 2 * TextSpread) * t.size / TextEm + reach) break;
        coverage = max(coverage, glyphCoverage(code, t.face, float2(x, at.y), t.size));
    }
    return coverage;
}

colour TextLook(in Text t, in DrawRect r, TextLine, Pixel px)
{
    return float4(t.colour.rgb, t.colour.a * textCoverage(t, r.rect, r.rect.xy + r.rect.zw * 0.5 + px.local));
}
