module engine.rich.sample;
using engine.font.files;
using engine.font.cache;
using engine.font.field;
using engine.rich.glyphs;

// Sampling a cached glyph's distance field: baked grid for small ink and soft reads, exact outline curves for large ink.

public const float BakedInkPx = 24;

/// How far a field must be exact for a look that reads it between `lo` and `hi`: farther it is past both.
public float fieldReach(float lo, float hi) { return max(abs(0.5 - lo), abs(0.5 - hi)) * 2 * FieldSpread + 1; }

float glyphFieldExact(GlyphSlot* s, bool bold, float2 q, float reach)
{
    float units = float(s->upem) / FieldEm;
    float2 p = float2(q.x, -q.y) * units;
    float fatten = bold && (s->key >> 26) != FontSans ? 0.8 : 0;
    float far = min(reach + fatten, 2 * FieldSpread) * units;
    if (any(p < s->box.xy - far) || any(p > s->box.zw + far)) return 0;
    float d = glyphDistance(glyphCurves.slot(0), glyphBands.slot(0), s, p, far) / units - fatten;
    return saturate(0.5 - d / (2 * FieldSpread));
}

float glyphFieldGrid(GlyphSlot* s, bool bold, float2 q)
{
    float2 f = float2(q.x, -q.y) - fieldOrigin(s->box, s->upem);
    uint w = s->fieldSize & 0xFFFF;
    uint h = s->fieldSize >> 16;
    if (f.x < 0 || f.y < 0 || f.x >= float(w) || f.y >= float(h)) return 0;
    uint ix = uint(f.x);
    uint iy = uint(f.y);
    float tx = f.x - float(ix);
    float ty = f.y - float(iy);
    uint packed = glyphFields[s->fieldAt + iy * w + ix];
    float v00 = float(packed & 0xFF);
    float v10 = float((packed >> 8) & 0xFF);
    float v01 = float((packed >> 16) & 0xFF);
    float v11 = float(packed >> 24);
    float v = lerp(lerp(v00, v10, tx), lerp(v01, v11, tx), ty) * (1.0 / 255.0);
    float bias = bold && (s->key >> 26) != FontSans ? 0.8 / (2 * FieldSpread) : 0;
    return v > 0 ? saturate(v + bias) : 0;
}

public float glyphFieldPick(uint slot, bool bold, float2 q, float reach, bool baked)
{
    if (slot == NoGlyph) return 0;
    GlyphSlot* s = glyphSlots.slot(0) + slot;
    if (s->count == 0) return 0;
    if (baked && s->fieldSize != 0) return glyphFieldGrid(s, bold, q);
    return glyphFieldExact(s, bold, q, reach);
}

/// A glyph's field at `q`, exact within `reach` units of its edge.
public float glyphField(uint slot, bool bold, float2 q, float reach)
{
    return glyphFieldPick(slot, bold, q, reach, false);
}

/// A glyph's field at `q` from the baked grid when ready, falling back to exact until baked.
public float glyphFieldBaked(uint slot, bool bold, float2 q)
{
    return glyphFieldPick(slot, bold, q, 2 * FieldSpread, true);
}

/// Reads the glyph's field at `ink.q + offset` (soft read: baked grid).
public float field(Ink ink, float2 offset)
{
    return glyphFieldBaked(ink.slot, ink.bold, ink.q + offset);
}

/// Reads the glyph's field at `ink.q + offset` using the ink edge threshold (exact when large).
public float fieldInk(Ink ink, float2 offset)
{
    return glyphFieldPick(ink.slot, ink.bold, ink.q + offset, fieldReach(0.5 - ink.edge, 0.5 + ink.edge), ink.texel >= FieldEm / BakedInkPx);
}

/// Reads the glyph's field at `u.q + offset` (soft read: baked grid).
public float field(Under u, float2 offset)
{
    return glyphFieldBaked(u.slot, u.bold, u.q + offset);
}
