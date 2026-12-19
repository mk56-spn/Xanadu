module engine.text;

// Text on the Spine: a line of printable ASCII on an entity, drawn from the host's font strip.
// The strip holds two faces as multi-channel distance fields, one cell per character from ' ': the sans face on its top
// row and the mono face below, then a row of texels a face with advances and stems (Rendering/Text/SpineFont.cs bakes it
// and says these numbers again). The median of a cell's RGB is the distance near the edge, its corners kept; alpha is the
// plain distance, which reaches further, for glows and outlines. Text is fitted to the pixel grid (`textUp`): baselines,
// x-heights, capitals and each letter's stem (`textPen`) start on whole pixels, so small text is sharp.
// A line is the `TextLine` component: up to 128 characters packed four to a uint, a size in pixels (the em), a colour and its face — sans unless `mono` is set, which is for code and columns.
// It draws inside the entity's `DrawRect`, from the left, centred on the line, as far as its `cut` lets it.
// `text_glyphs` (Doll 1) lays each line's characters out as `TextGlyph` primitives in a `DynamicMesh`,
// `text_corners` (Doll 2) places each glyph's cell and `text_look` shades the field.
// Writers fill a line on the GPU with `textClear`, `textPut`, `textUint`, `textHex` and `textPad`.

public const uint TextFirst = 32u;              // ' '
public const uint TextCount = 127u;             // printable ASCII, then the mono face's extras (SpineFontStrip.Extras: 127..158)
public const uint TextMost = 128u;              // characters a line holds
public const float TextEm = 40.0;               // texels the font was drawn at
public const float TextAdvance = 24.0;          // a mono character's advance at TextEm
public const float TextLineHeight = 53.0;       // a line at TextEm
public const float TextBaseline = 41.0;         // baseline from the line's top at TextEm
public const float TextSpread = 16.0;           // field reach past the ink, texels
public const float TextInkReach = 4.0;          // reach of the RGB field either side of the edge, texels
public const float TextCellW = 76.0;            // the widest advance (44) + 2 * TextSpread
public const float TextCellH = 85.0;            // TextLineHeight + 2 * TextSpread

[Default(0)] uniform uint textFont;             // the strip's bindless index; 0 until the host has uploaded it

/// One line of text and how it looks.
public component TextLine {
    uint4 chars[8];     // four characters a uint, low byte first; TextMost in all
    uint count;
    float size;         // em in pixels
    float4 colour;
    uint mono = 0u;     // 1 draws the mono face (code, aligned columns); 0 the sans face
}

/// One character placed on the target: its drawn pen on its line's top, then its size, code and colour.
public struct TextGlyph {
    float2 at;
    float size;
    uint code;
    float4 colour;
    uint mono;
    uint pad0;
    uint pad1;
    uint pad2;
};

uint textAt(TextLine t, uint i) { return (t.chars[i >> 4u][(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu; }

uint textSlot(uint code) { return clamp(code, TextFirst, TextFirst + TextCount - 1u) - TextFirst; }

/// Where `q` (0..1 over a cell) of character `code`'s cell sits in the strip.
public float2 textStripUv(uint code, uint mono, float2 q)
{
    return float2((float(textSlot(code)) + q.x) / float(TextCount), (float(min(mono, 1u)) + q.y) * TextCellH / (2.0 * TextCellH + 2.0));
}

/// How far inside character `code`'s edge the point `at` of its cell is, in texels at TextEm: negative outside.
public float textDistance(uint code, uint mono, float2 at)
{
    float4 t = sampleTextureLod(textFont, textStripUv(code, mono, at / float2(TextCellW, TextCellH)), 0.0);
    float sharp = (max(min(t.r, t.g), min(max(t.r, t.g), t.b)) - 0.5) * 2.0 * TextInkReach;
    float wide = (t.a - 128.0 / 255.0) * 2.0 * TextSpread;
    return lerp(sharp, wide, smoothstep(0.6 * TextInkReach, 0.9 * TextInkReach, abs(wide)));
}

/// `textDistance` with its corners rounded: smooth all over, for a look that takes the field's slope.
public float textSmoothDistance(uint code, uint mono, float2 at)
{
    float a = sampleTextureLod(textFont, textStripUv(code, mono, at / float2(TextCellW, TextCellH)), 0.0).a;
    return (a - 128.0 / 255.0) * 2.0 * TextSpread;
}

/// How far below its line's top a line's baseline is drawn: whole pixels.
public float textBase(float size) { return round(TextBaseline * size / TextEm); }

/// The whole pixel a line whose top is at `top` is drawn from, so its baseline is on the pixel nearest its true place.
public float textTop(float top, float size) { return round(top + TextBaseline * size / TextEm) - textBase(size); }

/// Where `above` pixels over the baseline is in the font, in texels at TextEm: x-heights and capitals are stretched to
/// whole pixels, less and less as text grows past 32 pixels.
float textUp(float above, uint mono, float size)
{
    float s = size / TextEm, plain = above / s;
    if (above <= 0.0 || size >= 48.0) return plain;
    float2 font = mono != 0u ? float2(22.0, 29.2) : float2(19.12, 26.4);    // x-height, capitals
    float x = max(round(font.x * s), 1.0), capital = max(round(font.y * s), x + 1.0);
    float up = above < x ? above * font.x / x
        : above < capital ? font.x + (above - x) * (font.y - font.x) / (capital - x)
        : font.y + (above - capital) / s;
    return lerp(up, plain, saturate((size - 32.0) / 16.0));
}

/// Where character `code`'s pen is drawn for a pen at `pen` pixels along its line: moved, by half a pixel at most, so its
/// stem starts on a whole pixel; less and less as text grows past 32 pixels.
public float textPen(float pen, uint code, uint mono, float size)
{
    if (textFont == 0u || size >= 48.0) return pen;
    float stem = round(loadTexture(textFont, int2(int(textSlot(code)), 2 * int(TextCellH) + int(min(mono, 1u)))).b * 255.0) * 0.2 * size / TextEm;
    return lerp(round(pen + stem) - stem, pen, saturate((size - 32.0) / 16.0));
}

/// Character `code`'s ink at `p`, pixels from its drawn pen (textPen) on its line's top (textTop), drawn `size` pixels
/// to the em: 0..1, antialiased over one pixel. It needs no derivatives, so it may sit in a branch.
public float textGlyphInk(uint code, uint mono, float2 p, float size)
{
    float s = size / TextEm;
    float2 at = float2(p.x / s, TextBaseline - textUp(textBase(size) - p.y, mono, size)) + TextSpread;
    if (any(at < 0.0) || at.x > TextCellW || at.y > TextCellH) return 0.0;
    return saturate(textDistance(code, mono, at) * s + 0.5);
}

/// A character's advance at TextEm in the given face.
public float textAdvanceOf(uint code, uint mono)
{
    if (mono != 0u) return TextAdvance;
    if (textFont == 0u) return TextAdvance * 0.5;
    float2 t = loadTexture(textFont, int2(int(textSlot(code)), 2 * int(TextCellH))).rg * 255.0;
    return round(t.x) + round(t.y) / 256.0;
}

/// A mono line's width in pixels.
public float textWidth(uint count, float size) { return float(count) * TextAdvance * size / TextEm; }

/// A line's width in pixels, in its own face.
public float textLineWidth(TextLine t)
{
    if (t.mono != 0u) return textWidth(t.count, t.size);
    float pen = 0.0;
    uint n = min(t.count, TextMost);
    for (uint i = 0u; i < n; i++) pen += textAdvanceOf(textAt(t, i), 0u);
    return pen * t.size / TextEm;
}

/// A line's height in pixels.
public float textHeight(float size) { return TextLineHeight * size / TextEm; }

public void textClear(inout TextLine t) { for (uint i = 0u; i < 8u; i++) t.chars[i] = uint4(0u); t.count = 0u; }

public void textPut(inout TextLine t, uint c)
{
    if (t.count >= TextMost) return;
    uint i = t.count;
    t.chars[i >> 4u][(i >> 2u) & 3u] |= (c & 0xFFu) << ((i & 3u) * 8u);
    t.count = i + 1u;
}

/// Spaces until the line is `column` characters long.
public void textPad(inout TextLine t, uint column) { while (t.count < min(column, TextMost)) textPut(t, 32u); }

/// A number in decimal.
public void textUint(inout TextLine t, uint v)
{
    uint digits = 1u;
    for (uint p = v; p >= 10u; p /= 10u) digits++;
    for (uint d = digits; d > 0u; d--)
    {
        uint p = 1u;
        for (uint k = 1u; k < d; k++) p *= 10u;
        textPut(t, 48u + (v / p) % 10u);
    }
}

/// A number in hex, `digits` long.
public void textHex(inout TextLine t, uint v, uint digits)
{
    for (uint d = digits; d > 0u; d--)
    {
        uint n = (v >> ((d - 1u) * 4u)) & 15u;
        textPut(t, n < 10u ? 48u + n : 87u + n);
    }
}

/// A number with `decimals` digits after the point (rounded; a negative one gets its sign).
public void textFixed(inout TextLine t, float v, uint decimals)
{
    if (v < 0.0) { textPut(t, 45u); v = -v; }
    uint scale = 1u;
    for (uint k = 0u; k < decimals; k++) scale *= 10u;
    uint whole = uint(round(v * float(scale)));
    textUint(t, whole / scale);
    if (decimals == 0u) return;
    textPut(t, 46u);
    uint rest = whole % scale;
    for (uint d = decimals; d > 0u; d--)
    {
        uint p = 1u;
        for (uint k = 1u; k < d; k++) p *= 10u;
        textPut(t, 48u + (rest / p) % 10u);
    }
}

// Doll 1: each line's characters as glyph primitives, a frame slice an entity. A line that stops drawing (its DrawRect
// gone: hidden, off the stage) drops its glyphs, or its mesh would go on pointing at a slice of an old frame.
system text_glyphs
    each entity e (in TextLine t)
{
    if (t.count == 0u || textFont == 0u || !has<DrawRect>(e)) {
        remove DynamicMesh from e;
        return;
    }
    DrawRect r = get<DrawRect>(e);
    uint n = min(t.count, TextMost);
    FrameSlice<TextGlyph> glyphs = frameArena.alloc<TextGlyph>(n);
    float top = textTop(r.rect.y + (r.rect.w - textHeight(t.size)) * 0.5, t.size);
    float left = round(r.rect.x), s = t.size / TextEm;
    float pen = 0.0;
    for (uint i = 0u; i < n; i++) {
        TextGlyph g;
        g.code = textAt(t, i);
        g.at = float2(left + textPen(pen * s, g.code, t.mono, t.size), top);
        g.size = t.size;
        g.colour = t.colour;
        g.mono = t.mono;
        g.pad0 = 0u; g.pad1 = 0u; g.pad2 = 0u;
        glyphs[i] = g;
        pen += textAdvanceOf(g.code, t.mono);
    }
    add DynamicMesh(glyphs) to e;
}

// Doll 2: the part of a glyph's cell that can hold ink, on the target, what its DrawRect's cut leaves of it. `local` is
// pixels from the glyph's pen on its line's top.
system text_corners
    each corner c < 6 of TextGlyph g of entity e (in TextLine t)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    float s = g.size / TextEm;
    float2 lo = float2(-TextInkReach, -TextInkReach) * s - 1.0;
    float2 size = float2(TextCellW - 2.0 * TextSpread, TextLineHeight) * s - 2.0 * lo;
    float2 corner = g.at + lo;
    float4 cut = get<DrawRect>(e).cut;
    float2 kept = min(max(corner + uv * size, cut.xy), cut.zw);
    c.place(kept, (kept - corner) / max(size, 1e-6), kept - g.at, size);
}

/// For a look that prints a few characters in its own pixels: line `t`'s ink at `p`, pixels from the line's top-left (a
/// whole pixel: textTop), drawn `size` pixels to the em; 0..1. 0 while the host has no font up.
public float textInk(TextLine t, float2 p, float size)
{
    if (textFont == 0u || t.count == 0u)
        return 0.0;
    float s = size / TextEm;
    float pen = 0.0;
    float ink = 0.0;
    uint n = min(t.count, TextMost);
    // A glyph's ink is within its cell, which reaches past its pen by the spread on the left.
    for (uint k = 0u; k < n; k++)
    {
        uint code = textAt(t, k);
        float x = p.x - textPen(pen * s, code, t.mono, size);
        if (x < -TextSpread * s - 1.0) break;
        ink = max(ink, textGlyphInk(code, t.mono, float2(x, p.y), size));
        pen += textAdvanceOf(code, t.mono);
    }
    return ink;
}

/// For a look that draws cells of code: mono character `code`'s ink at `p`, pixels from its drawn pen (textPen) on its line's
/// top, drawn `size` pixels to the em, as `textInk` draws a line's.
public float textMonoInk(uint code, float2 p, float size)
{
    return code <= TextFirst || textFont == 0u ? 0.0 : textGlyphInk(code, 1u, p, size);
}

// Doll 3: a glyph's ink.
system text_look
    each fragment px of entity e (in TextLine t, in DynamicMesh mesh)
{
    TextGlyph g = mesh.at<TextGlyph>(px.primId);
    merge float4(g.colour.rgb, g.colour.a * textGlyphInk(g.code, g.mono, px.local, g.size)) into e.target with blend mix;
}
