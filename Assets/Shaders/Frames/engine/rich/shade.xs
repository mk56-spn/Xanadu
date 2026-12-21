module engine.rich.shade;
using engine.rich.glyphs;
using engine.font.files;
using engine.font.cache;
using engine.font.field;

// How a text's quads are shaped and coloured. A glyph is read through its field: one half on its edge, 1 in, 0 out,
// changing over FieldSpread units either side; lengths here are in units of FieldEm to the em, y down from the pen.

public const float FieldEm = 40;
public const float FieldSpread = 16;

/// A glyph's field at `q`, exact within `reach` units of its edge; past it, it reads as fully in or out. `bold` thickens a
/// font that has no weights.
public float glyphField(uint slot, bool bold, float2 q, float reach)
{
    if (slot == NoGlyph) return 0;
    GlyphSlot* s = glyphSlots.slot(0) + slot;
    if (s->count == 0) return 0;
    float units = float(s->upem) / FieldEm;
    float2 p = float2(q.x, -q.y) * units;
    float fatten = bold && (s->key >> 26) != FontSans ? 0.8 : 0;
    float far = min(reach + fatten, 2 * FieldSpread) * units;
    if (any(p < s->box.xy - far) || any(p > s->box.zw + far)) return 0;
    float d = glyphDistance(glyphCurves.slot(0), glyphBands.slot(0), s, p, far) / units - fatten;
    return saturate(0.5 - d / (2 * FieldSpread));
}

/// How far a field must be exact for a look that reads it between `lo` and `hi`: farther it is past both.
public float fieldReach(float lo, float hi) { return max(abs(0.5 - lo), abs(0.5 - hi)) * 2 * FieldSpread + 1; }

public float4 richOver(float4 top, float4 under)
{
    float a = top.a + under.a * (1 - top.a);
    if (a <= 1e-5) return float4(0);
    return float4((top.rgb * top.a + under.rgb * under.a * (1 - top.a)) / a, a);
}

/// A glyph's background box in pixels from its pen: the line's height under its advance, a highlighter's rounded ends
/// past it, and room for the [cursor] caret when it stands after this glyph.
public float4 backBox(RichGlyph g, bool caret)
{
    float2 lo = float2(0, g.lineTop - g.at.y);
    float2 hi = float2(g.advance, g.lineTop + g.lineHeight - g.at.y);
    if ((g.flags & RichMark) != 0) {
        if ((g.flags & RichSpanStart) != 0) lo.x -= g.size * 0.4;
        if ((g.flags & RichSpanEnd) != 0) hi.x += g.size * 0.4;
    }
    if (caret) hi.x += g.size * 0.2;
    return float4(lo, hi);
}

/// The box (lo, hi, pixels from the pen) a glyph's shadow or ink quad covers: its outline's, with room for what its
/// layer draws round it. A space or a glyph with an underline covers its advance.
public float4 inkBox(RichGlyph g, uint layer)
{
    float2 lo = float2(0, -g.size * 0.6), hi = float2(g.advance, g.size * 0.25);
    bool lined = (g.flags & (RichUnder | RichStrike)) != 0 || g.link != 0;
    if (g.slot != NoGlyph) {
        GlyphSlot* s = glyphSlots.slot(0) + g.slot;
        float k = g.size / float(max(s->upem, 1));
        float4 box = s->count == 0 ? float4(0) : float4(float2(s->box.x, -s->box.w) * k, float2(s->box.z, -s->box.y) * k);
        lo = lined ? min(lo, box.xy) : box.xy;
        hi = lined ? max(hi, box.zw) : box.zw;
    }
    float reach = layer == 1 ? max(abs(g.shadowOffset.x), abs(g.shadowOffset.y)) + g.size * 0.25 : g.size * (0.03 + g.outline) + 1;
    if ((g.flags & RichGlitch) != 0 && layer == 2) reach += g.size * 0.3;
    lo -= reach;
    hi += reach;
    if ((g.flags & RichFire) != 0 && layer == 1) {
        lo.y -= g.size * 0.55;
        lo.x -= g.size * 0.1;
        hi.x += g.size * 0.1;
    }
    return float4(lo, hi);
}
