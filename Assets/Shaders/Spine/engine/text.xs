module engine.text;

// Text on the Spine: a line of printable ASCII on an entity, drawn from the host's font strip.
// The font is the mono face as distance fields, one cell per character from ' ' (Rendering/Text/SpineFont.cs bakes
// it and says these numbers again). A line is the `TextLine` component: up to 128 characters packed four to a uint,
// a size in pixels (the em) and a colour. It draws inside the entity's `DrawRect`, from the left, centred on the line.
// `text_glyphs` (Doll 1) lays each line's characters out as `TextGlyph` primitives in a `DynamicMesh`,
// `text_corners` (Doll 2) places each glyph's cell and `text_look` shades the field.
// Writers fill a line on the GPU with `textClear`, `textPut`, `textUint`, `textHex` and `textPad`.

public const uint TextFirst = 32u;              // ' '
public const uint TextCount = 95u;              // printable ASCII
public const uint TextMost = 128u;              // characters a line holds
public const float TextEm = 40.0;               // texels the font was drawn at
public const float TextAdvance = 24.0;          // a character's advance at TextEm
public const float TextLineHeight = 53.0;       // a line at TextEm
public const float TextBaseline = 41.0;         // baseline from the line's top at TextEm
public const float TextSpread = 16.0;           // field reach past the ink, texels
public const float TextCellW = 56.0;            // TextAdvance + 2 * TextSpread
public const float TextCellH = 85.0;            // TextLineHeight + 2 * TextSpread

[Default(0)] uniform uint textFont;             // the strip's bindless index; 0 until the host has uploaded it

/// One line of text and how it looks.
public component TextLine {
    uint4 chars[8];     // four characters a uint, low byte first; TextMost in all
    uint count;
    float size;         // em in pixels
    float4 colour;
}

/// One character placed on the target: the top-left of its line, its column, size, code and colour.
public struct TextGlyph {
    float2 at;
    float size;
    uint code;
    float4 colour;
    uint column;
    uint pad0;
    uint pad1;
    uint pad2;
};

/// A line's width in pixels.
public float textWidth(uint count, float size) { return float(count) * TextAdvance * size / TextEm; }

/// A line's height in pixels.
public float textHeight(float size) { return TextLineHeight * size / TextEm; }

uint textAt(TextLine t, uint i) { return (t.chars[i >> 4u][(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu; }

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
void textHex(inout TextLine t, uint v, uint digits)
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
    for (uint i = 0u; i < n; i++) {
        TextGlyph g;
        g.at = float2(r.rect.x, top);
        g.size = t.size;
        g.code = textAt(t, i);
        g.colour = t.colour;
        g.column = i;
        g.pad0 = 0u; g.pad1 = 0u; g.pad2 = 0u;
        glyphs[i] = g;
    }
    add DynamicMesh(glyphs) to e;
}

// Doll 2: a glyph's cell, spread included, on the target; uv runs over its cell in the strip.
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
    float2 corner = g.at + float2(float(g.column) * TextAdvance - TextSpread, -TextSpread) * s;
    uint slot = clamp(g.code, TextFirst, TextFirst + TextCount - 1u) - TextFirst;
    float2 strip = float2((float(slot) + uv.x) / float(TextCount), uv.y);
    c.place(corner + uv * cell, strip, (uv - float2(0.5, 0.5)) * cell, cell);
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
    int column = int(floor(p.x / (TextAdvance * s)));
    float ink = 0.0;
    // A glyph's cell reaches into its neighbours' columns by the spread.
    for (int k = column - 1; k <= column + 1; k++)
    {
        if (k < 0 || k >= int(min(t.count, TextMost)))
            continue;
        float2 q = (p - float2(float(k) * TextAdvance - TextSpread, -TextSpread) * s) / cell;
        if (any(q < 0.0) || any(q > 1.0))
            continue;
        uint slot = clamp(textAt(t, uint(k)), TextFirst, TextFirst + TextCount - 1u) - TextFirst;
        float field = sampleTextureLod(textFont, float2((float(slot) + q.x) / float(TextCount), q.y), 0.0).a;
        ink = max(ink, smoothstep(0.5 - edge, 0.5 + edge, field));
    }
    return ink;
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
