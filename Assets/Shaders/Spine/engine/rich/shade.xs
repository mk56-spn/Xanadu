module engine.rich.shade;
using engine.rich.glyphs;
using engine.rich.effects;
using engine.rich.kinetic;
using engine.rich.pose;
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

/// What colouring a text's quads reads of the text, and of its optional parts.
public struct RichView {
    float clock;
    uint hover;
    uint clicked;
    float clickedAt;
    uint shown;
    bool typing;
    float4 rect;            // its DrawRect
    bool sung;
    RichSung karaoke;
    bool extruded;
    RichExtrude extrude;
};

/// The colour of one pixel of a quad: `glyph`'s layer (0 background, 1 shadow and glow, 2 ink) at `local`, pixels from its
/// pen in the glyph's own space. `bent`: the quad is the box round a bent glyph, so only its background's own box in it
/// is painted.
public float4 quadColour(RichGlyph g, uint layer, float2 local, bool bent, RichView v)
{
    float scale = g.size / FieldEm;
    float2 q = local / scale;
    float2 fw = fwidth(q);
    float texel = max(max(fw.x, fw.y), 1e-3);
    float edge = 0.75 * texel / (2 * FieldSpread);
    bool bold = (g.flags & RichBold) != 0;
    float reveal = v.clock - g.revealAt;
    uint mode = (g.flags >> RichRevealShift) & RichRevealMask;
    float k = saturate(reveal / RichRevealTime);
    float shownBy = mode == RevealType || mode == RevealDissolve || mode == RevealBurn || v.sung ? 1
        : mode == RevealFade ? k : saturate(k * 3);
    bool spoiler = (g.flags & RichSpoiler) != 0;
    bool hidden = spoiler && v.hover != g.link && v.clicked != g.link;
    bool linked = g.link != 0 && !spoiler;
    bool hovered = linked && v.hover == g.link;
    float flash = linked && v.clicked == g.link ? saturate(1 - (v.clock - v.clickedAt) / 0.5) : 0;
    float index = float(g.index);
    // a dissolve or burn reveal: what of the glyph shows yet, and how hot its front is
    float2 burn = mode == RevealDissolve || mode == RevealBurn ? richDissolve(q, index, saturate(reveal / 0.5)) : float2(1, 0);
    float blink = (g.flags & RichBlink) != 0 ? richBlink(g.motion.y, time) : 1;
    bool caret = (g.flags & RichCursor) != 0 && g.index + 1 == v.shown;
    float4 col = float4(0);

    if (layer == 0) {
        col = unpackColour(g.back);
        if (bent) {
            float4 back = backBox(g, caret);
            float2 step = max(fwidth(local), float2(1e-3, 1e-3));
            float2 inside = saturate(min(local - back.xy, back.zw - local) / step + 0.5);
            col.a *= inside.x * inside.y;
        }
        if ((g.flags & RichMark) != 0)
            col.a *= richMark(local, g.at.x + local.x, g.size, g.advance, (g.flags & RichSpanStart) != 0, (g.flags & RichSpanEnd) != 0);
        if (spoiler) {
            float2 lo = float2(0, g.lineTop - g.at.y);
            float4 cover = richSpoiler(local, lo, lo + float2(g.advance, g.lineHeight), v.rect.xy + g.at + local,
                (g.flags & RichSpanStart) != 0, (g.flags & RichSpanEnd) != 0, time);
            col = richOver(hidden ? cover : float4(cover.rgb, cover.a * 0.25), col);
        }
        if (hovered) col = richOver(float4(0.45, 0.78, 1, 0.18), col);
        if (flash > 0) col = richOver(float4(1, 1, 1, 0.45 * flash), col);
        if (caret) {
            // the caret, just past the last glyph typed: solid while typing, blinking once done
            float x0 = g.advance + g.size * 0.05, x1 = x0 + max(g.size * 0.08, 2);
            float on = v.typing ? 1 : smoothstep(-0.15, 0.15, sin(v.clock * 6));
            float bar = saturate(min(local.x - x0, x1 - local.x) + 0.5) * saturate(min(local.y + g.size * 0.8, g.size * 0.2 - local.y) + 0.5);
            float4 ink = unpackColour(g.colour);
            col = richOver(float4(ink.rgb, ink.a * bar * on), col);
            shownBy = 1;
        }
    } else if (layer == 1) {
        float4 glow = unpackColour(g.glow), shadow = unpackColour(g.shadow);
        float lift = (g.flags & RichNeon) != 0 ? 0.75 + 0.25 * sin(time * 7 + index * 0.3) * step(0.08, frac(time * 0.37 + index * 0.013)) : 1;
        float body = glyphField(g.slot, bold, q, fieldReach(0.02, 0.02));
        float halo = pow(smoothstep(0.02, 0.5, body), 2.2) * glow.a * lift;
        float shade = smoothstep(0.34, 0.54, glyphField(g.slot, bold, q - g.shadowOffset / scale, fieldReach(0.34, 0.54))) * shadow.a;
        col = richOver(float4(glow.rgb, halo), float4(shadow.rgb, shade));
        if (v.extruded) {
            // solid depth: the shape again back along its depth, near to far, over the shadow
            RichExtrude x = v.extrude;
            float4 solid = float4(0);
            uint steps = clamp(x.steps, 1, 32);
            for (uint n = steps; n >= 1; n--) {
                float f = float(n) / float(steps);
                float inside = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, q - x.depth * f / scale, fieldReach(0.5 - edge, 0.5 + edge)));
                float4 layerColour = lerp(x.near, x.far, f);
                solid = richOver(float4(layerColour.rgb, layerColour.a * inside), solid);
            }
            col = richOver(solid, col);
        }
        if ((g.flags & RichFire) != 0)
            col = richOver(richFireColour(glyphField(g.slot, bold, richFireAt(q, index, time), fieldReach(0.02, 0.6))), col);
        col.a *= burn.x * blink * (hidden ? 0 : 1);
    } else {
        float4 fill = unpackColour(g.colour);
        if ((g.flags & RichRainbow) != 0) fill.rgb = richHue(frac(index * 0.045 - time * 0.35)) * 0.8 + 0.25;
        if (v.sung) fill = richSungFill(v.karaoke, g, reveal, local.x, fill);
        if (hovered) fill.rgb = lerp(fill.rgb, float3(1), 0.45);
        float inkReach = fieldReach(0.5 - edge, 0.5 + edge);
        float ink;
        if ((g.flags & RichGlitch) != 0) {
            uint tick = uint(time * 14);
            float jolt = richHash(g.index, tick) > 0.82 ? (richHash(g.index + 7, tick) - 0.5) * 10 : 0;
            float band = floor((q.y + 60) / 7);
            float2 slip = float2((richHash(uint(band) + g.index * 13, tick) > 0.86 ? 6 : 0) + jolt, 0);
            float red = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, q - slip + float2(2.2, 0), inkReach));
            float green = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, q - slip, inkReach));
            float blue = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, q - slip - float2(2.2, 0), inkReach));
            ink = max(red, max(green, blue));
            fill.rgb = ink > 0 ? fill.rgb * float3(red, green, blue) / ink + float3(red - green, 0, blue - green) * 0.35 : fill.rgb;
        } else if ((g.flags & RichHologram) != 0) {
            // projected: rows that slip now and then, colour fringes, scanlines, a band rolling down the box, a flicker
            float y = g.at.y + local.y;
            uint tick = uint(time * 18);
            float row = floor(y / 5);
            float slip = richHash(uint(row) * 3 + 11, tick) > 0.94 ? (richHash(uint(row), tick + 5) - 0.5) * 14 : 0;
            float2 hq = q - float2(slip, 0);
            float middle = glyphField(g.slot, bold, hq, fieldReach(0.3, 0.75));
            float red = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, hq + float2(2, 0), inkReach));
            float blue = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, hq - float2(2, 0), inkReach));
            float body = smoothstep(0.5 - edge, 0.5 + edge, middle);
            ink = max(body, max(red, blue));
            float rim = body - smoothstep(0.56, 0.72, middle);
            float scan = 0.6 + 0.4 * (0.5 + 0.5 * sin(y * 2.0944));
            float rollAt = (frac(time * 0.35) * 1.4 - 0.2) * v.rect.w;
            float roll = exp(-pow((y - rollAt) / 10, 2));
            float flicker = richHash(tick, 4099) > 0.92 ? 0.6 : 1;
            float4 glow = unpackColour(g.glow);
            float3 tint = glow.a > 0 ? glow.rgb : float3(0.3, 0.85, 1);
            fill.rgb = tint * (0.7 + 0.6 * rim) + roll * 0.5 + float3(red - body, 0, blue - body) * 0.8;
            fill.a *= saturate((0.72 + 0.28 * rim) * scan * flicker + roll * 0.6);
        } else if ((g.flags & (RichChrome | RichEmboss)) != 0) {
            // chrome and emboss: the bevel's normal from the field here, a step right and a step down
            float step = max(texel, 1.2);
            float reach = fieldReach(0.5 - edge, 0.8);
            float here = glyphField(g.slot, bold, q, reach);
            float right = glyphField(g.slot, bold, q + float2(step, 0), reach);
            float down = glyphField(g.slot, bold, q + float2(0, step), reach);
            ink = smoothstep(0.5 - edge, 0.5 + edge, here);
            float3 n = richBevelNormal(here, right, down, 0.5, step);
            fill.rgb = (g.flags & RichChrome) != 0 ? richChrome(n, q, fill.rgb) : richEmboss(n, fill.rgb);
        } else
            ink = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, q, inkReach));
        if ((g.flags & RichFire) != 0) fill.rgb = richFireInk(q, index, time);
        if ((g.flags & RichInner) != 0) {
            float lit = smoothstep(0.44, 0.6, glyphField(g.slot, bold, q - g.shadowOffset / scale, fieldReach(0.44, 0.6)));
            float4 inner = unpackColour(g.inner);
            fill.rgb = lerp(fill.rgb, inner.rgb, inner.a * (1 - lit));
        }
        if (mode == RevealBurn) fill.rgb = lerp(fill.rgb, richEmber(burn.y), saturate(burn.y * 1.6));
        if ((g.flags & RichShimmer) != 0) {
            float sweep = frac(time * 0.45) * (v.rect.z + 400) - 200;
            float x = g.at.x + local.x - local.y * 0.5;
            fill.rgb = lerp(fill.rgb, float3(1), exp(-pow((x - sweep) / 26, 2)) * 0.85);
        }
        float wide = g.outline * FieldEm / (2 * FieldSpread);
        float rim = 0;
        if (g.outline > 0)
            rim = smoothstep(0.5 - wide - edge, 0.5 - wide + edge, glyphField(g.slot, bold, q, fieldReach(0.5 - wide - edge, 0.5 - wide + edge)));
        float4 accent = unpackColour(g.accent);
        col = richOver(float4(fill.rgb, fill.a * ink), float4(accent.rgb, accent.a * rim));

        float advance = g.advance / scale;
        float inX = step(-0.5, q.x) * step(q.x, advance + 0.5);
        float thick = max(2.6, texel);
        if ((g.flags & RichUnder) != 0 || hovered) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1 - abs(q.y - 7) / thick * 2 + 0.5)), col);
        if ((g.flags & RichStrike) != 0) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1 - abs(q.y + 12) / thick * 2 + 0.5)), col);
        if (flash > 0) col.rgb = lerp(col.rgb, float3(1), flash * 0.7);
        col.a *= burn.x * blink * (hidden ? 0 : 1);
    }
    return float4(col.rgb, col.a * shownBy);
}
