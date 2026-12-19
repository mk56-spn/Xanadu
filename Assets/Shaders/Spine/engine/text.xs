module engine.text;

// Text on the Spine: a line of printable ASCII on an entity, drawn from the host's font strip.
// The strip holds two faces as distance fields, one cell per character from ' ': the sans face on its top row and the
// mono face below (Rendering/Text/SpineFont.cs bakes it and says these numbers again). A sans cell's red is that
// character's advance in quarter texels. A line is the `TextLine` component: up to 128 characters packed four to a
// uint, a size in pixels (the em), a colour and its face — sans unless `mono` is set, which is for code and columns.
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

/// One character placed on the target: the top-left of its line, its pen from there at TextEm, size, code and colour.
public struct TextGlyph {
    float2 at;
    float size;
    uint code;
    float4 colour;
    float pen;
    uint mono;
    uint pad1;
    uint pad2;
};

uint textAt(TextLine t, uint i) { return (t.chars[i >> 4u][(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu; }

uint textSlot(uint code) { return clamp(code, TextFirst, TextFirst + TextCount - 1u) - TextFirst; }

/// Where `q` (0..1 over a cell) of character `code`'s cell sits in the strip.
public float2 textStripUv(uint code, uint mono, float2 q)
{
    return float2((float(textSlot(code)) + q.x) / float(TextCount), (float(min(mono, 1u)) + q.y) * 0.5);
}

/// A character's advance at TextEm in the given face.
public float textAdvanceOf(uint code, uint mono)
{
    if (mono != 0u) return TextAdvance;
    if (textFont == 0u) return TextAdvance * 0.5;
    return loadTexture(textFont, int2(int(textSlot(code)) * int(TextCellW), 0)).r * 255.0 * 0.25;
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
    float top = r.rect.y + (r.rect.w - textHeight(t.size)) * 0.5;
    float pen = 0.0;
    for (uint i = 0u; i < n; i++) {
        TextGlyph g;
        g.at = float2(r.rect.x, top);
        g.size = t.size;
        g.code = textAt(t, i);
        g.colour = t.colour;
        g.pen = pen;
        g.mono = t.mono;
        g.pad1 = 0u; g.pad2 = 0u;
        glyphs[i] = g;
        pen += textAdvanceOf(g.code, t.mono);
    }
    add DynamicMesh(glyphs) to e;
}

// Doll 2: a glyph's cell, spread included, on the target, what its DrawRect's cut leaves of it; uv runs over its cell in
// the strip.
system text_corners
    each corner c < 6 of TextGlyph g of entity e (in TextLine t)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    float s = g.size / TextEm;
    float2 cell = float2(TextCellW, TextCellH) * s;
    float2 corner = g.at + float2(g.pen - TextSpread, -TextSpread) * s;
    float4 cut = get<DrawRect>(e).cut;
    float2 at = corner + uv * cell, kept = min(max(at, cut.xy), cut.zw);
    if (any(kept != at)) uv = (kept - corner) / max(cell, 1e-6);
    c.place(kept, textStripUv(g.code, g.mono, uv), (uv - float2(0.5, 0.5)) * cell, cell);
}

/// For a look that prints a few characters in its own pixels: line `t`'s ink at `p`, pixels from the line's top-left,
/// drawn `size` pixels to the em; 0..1, antialiased over a pixel from the field's spread, so it needs no derivatives and
/// may sit in a branch. 0 while the host has no font up.
public float textInk(TextLine t, float2 p, float size)
{
    if (textFont == 0u || t.count == 0u)
        return 0.0;
    float s = size / TextEm;
    float2 cell = float2(TextCellW, TextCellH) * s;
    // The field falls from 1 to 0 over twice the spread, in texels at the em; per pixel at this size.
    float edge = 0.75 * 0.5 / (TextSpread * s);
    float x = p.x / s;
    float pen = 0.0;
    float ink = 0.0;
    uint n = min(t.count, TextMost);
    // A glyph's cell reaches past its pen by the spread on the left and the widest advance on the right.
    for (uint k = 0u; k < n; k++)
    {
        uint code = textAt(t, k);
        if (x >= pen - TextSpread && x <= pen + TextCellW - TextSpread)
        {
            float2 q = (p - float2(pen - TextSpread, -TextSpread) * s) / cell;
            if (all(q >= 0.0) && all(q <= 1.0))
            {
                float field = sampleTextureLod(textFont, textStripUv(code, t.mono, q), 0.0).a;
                ink = max(ink, smoothstep(0.5 - edge, 0.5 + edge, field));
            }
        }
        pen += textAdvanceOf(code, t.mono);
        if (pen - TextSpread > x) break;
    }
    return ink;
}

/// For a look that draws cells of code: mono character `code`'s ink at `p`, pixels from its line's top-left, drawn `size`
/// pixels to the em, as `textInk` draws a line's.
public float textMonoInk(uint code, float2 p, float size)
{
    if (code <= TextFirst || textFont == 0u) return 0.0;
    float s = size / TextEm;
    float2 q = (p / s + TextSpread) / float2(TextCellW, TextCellH);
    if (any(q < 0.0) || any(q > 1.0)) return 0.0;
    float edge = 0.75 * 0.5 / (TextSpread * s);
    return smoothstep(0.5 - edge, 0.5 + edge, sampleTextureLod(textFont, textStripUv(code, 1u, q), 0.0).a);
}

// Doll 3: a glyph's distance field, edge at one half, antialiased over a screen pixel.
system text_look
    each fragment px of entity e (in TextLine t, in DynamicMesh mesh)
{
    TextGlyph g = mesh.at<TextGlyph>(px.primId);
    float field = sampleTexture(textFont, px.uv).a;
    float edge = max(fwidth(field) * 0.75, 1e-4);
    float ink = smoothstep(0.5 - edge, 0.5 + edge, field);
    merge float4(g.colour.rgb, g.colour.a * ink) into e.target with blend mix;
}
