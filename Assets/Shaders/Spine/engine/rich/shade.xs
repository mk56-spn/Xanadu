module engine.rich.shade;
using engine.rich.glyphs;
using engine.rich.sample;
using engine.rich.effects;
using engine.rich.dispatch;
using engine.font.cache;

// How a text's quads are shaped and coloured.
// A4 splits colouring into two looks:
//   plainQuadColour  — no Ink/Under effects, no spoiler, no bent path: reads glyph, span's few words and the field once.
//   quadColour       — full look: dispatches Under/Ink effects from engine.rich.dispatch.

public float4 richOver(float4 top, float4 under)
{
    float a = top.a + under.a * (1.0 - top.a);
    if (a <= 1e-5) return float4(0);
    return float4((top.rgb * top.a + under.rgb * under.a * (1.0 - top.a)) / a, a);
}

public float4 backBox(RichGlyph g, RichSpan sp, bool caret)
{
    float adv = glyphAdvance(g);
    float lh = glyphLineHeight(g);
    uint gf = glyphFlags(g);
    float2 lo = float2(0, g.lineTop - g.at.y);
    float2 hi = float2(adv, g.lineTop + lh - g.at.y);
    if ((sp.flags & RichSpanHasUnder) != 0) {
        if ((gf & GlyphSpanStart) != 0) lo.x -= sp.size * 0.4;
        if ((gf & GlyphSpanEnd) != 0) hi.x += sp.size * 0.4;
    }
    if (caret) hi.x += sp.size * 0.2;
    return float4(lo, hi);
}

/// Computes the extra padding (in ems) requested by a span's Under effects for tight quad sizing (A4).
public float underGrow(RichSpan sp, uint effectBase)
{
    if ((sp.flags & RichSpanHasUnder) == 0) return 0.0;
    Under u = {};
    u.sizing = true;
    u.size = sp.size;
    uint fxCount = spanEffectCount(sp);
    uint fxStart = effectBase + spanEffectOffset(sp);
    for (uint k = 0u; k < fxCount; k++) {
        RichEffect fx = richEffects[fxStart + k];
        _richApplyUnder(fx.id, u, 1.0, fx.args);
    }
    return u.grow;
}

public float4 inkBox(RichGlyph g, RichSpan sp, uint effectBase, uint layer)
{
    float adv = glyphAdvance(g);
    float2 lo = float2(0, -sp.size * 0.6), hi = float2(adv, sp.size * 0.25);
    bool lined = (sp.flags & (RichUnder | RichStrike)) != 0 || sp.link != 0;
    if (g.slot != NoGlyph) {
        GlyphSlot* s = glyphSlots.slot(0) + g.slot;
        float k = sp.size / float(max(s->upem, 1));
        float4 box = s->count == 0 ? float4(0) : float4(float2(s->box.x, -s->box.w) * k, float2(s->box.z, -s->box.y) * k);
        lo = lined ? min(lo, box.xy) : box.xy;
        hi = lined ? max(hi, box.zw) : box.zw;
    }
    float2 shOff = unpackHalf2(sp.shadowOffset);
    float reach = 1.0;
    if (layer == 1) {
        if ((sp.shadow >> 24) != 0) reach = max(reach, max(abs(shOff.x), abs(shOff.y)) + sp.size * 0.15);
        if ((sp.glow >> 24) != 0) reach = max(reach, sp.size * 0.25);
    } else {
        reach = sp.size * (0.03 + sp.outline) + 1.0;
    }
    lo -= reach;
    hi += reach;
    if (layer == 1 && (sp.flags & RichSpanHasUnder) != 0) {
        float grow = underGrow(sp, effectBase) * sp.size;
        lo.y -= grow;
        lo.x -= grow * 0.2;
        hi.x += grow * 0.2;
    }
    return float4(lo, hi);
}

public struct RichView {
    float clock;
    uint hover;
    uint clicked;
    float clickedAt;
    uint shown;
    bool typing;
    bool alwaysShown;
    uint effectBase;
    float4 rect;
};

/// Fast look for plain rich text (A4): no Ink/Under effect dispatch, no spoiler, no bent path.
public float4 plainQuadColour(RichGlyph g, RichSpan sp, uint idx, uint layer, float2 local, RichView v)
{
    float scale = sp.size / FieldEm;
    float2 q = local / scale;
    float2 fw = fwidth(q);
    float texel = max(max(fw.x, fw.y), 1e-3);
    float edge = 0.75 * texel / (2 * FieldSpread);
    bool bakedInk = texel >= FieldEm / BakedInkPx;
    float adv = glyphAdvance(g);
    bool bold = (sp.flags & RichBold) != 0;
    float reveal = v.clock - g.revealAt;
    float shownBy = v.alwaysShown ? 1.0 : saturate((reveal / RichRevealTime) * 3.0);
    bool linked = sp.link != 0;
    bool hovered = linked && v.hover == sp.link;
    float flash = linked && v.clicked == sp.link ? saturate(1.0 - (v.clock - v.clickedAt) / 0.5) : 0.0;
    bool caret = (sp.flags & RichCursor) != 0 && idx + 1 == v.shown;
    float4 col = float4(0);

    if (layer == 0) {
        col = unpackColour(sp.back);
        if (hovered) col = richOver(float4(0.45, 0.78, 1, 0.18), col);
        if (flash > 0) col = richOver(float4(1, 1, 1, 0.45 * flash), col);
        if (caret) {
            float x0 = adv + sp.size * 0.05, x1 = x0 + max(sp.size * 0.08, 2);
            float on = v.typing ? 1 : smoothstep(-0.15, 0.15, sin(v.clock * 6));
            float bar = saturate(min(local.x - x0, x1 - local.x) + 0.5) * saturate(min(local.y + sp.size * 0.8, sp.size * 0.2 - local.y) + 0.5);
            float4 ink = unpackColour(g.colour);
            col = richOver(float4(ink.rgb, ink.a * bar * on), col);
            shownBy = 1;
        }
    } else if (layer == 1) {
        float4 glow = unpackColour(sp.glow), shadow = unpackColour(sp.shadow);
        float halo = glow.a > 0 ? pow(smoothstep(0.02, 0.5, glyphFieldBaked(g.slot, bold, q)), 2.2) * glow.a : 0;
        float2 shOff = unpackHalf2(sp.shadowOffset);
        float shade = shadow.a > 0 ? smoothstep(0.34, 0.54, glyphFieldBaked(g.slot, bold, q - shOff / scale)) * shadow.a : 0;
        col = richOver(float4(glow.rgb, halo), float4(shadow.rgb, shade));
    } else {
        float4 fill = unpackColour(g.colour);
        if (hovered) fill.rgb = lerp(fill.rgb, float3(1), 0.45);
        float f = glyphFieldPick(g.slot, bold, q, fieldReach(0.5 - edge, 0.5 + edge), bakedInk);
        float ink = smoothstep(0.5 - edge, 0.5 + edge, f);
        float wide = sp.outline * FieldEm / (2 * FieldSpread);
        float rim = sp.outline > 0 ? smoothstep(0.5 - wide - edge, 0.5 - wide + edge, f) : 0;
        float4 accent = unpackColour(sp.accent);
        col = richOver(float4(fill.rgb, fill.a * ink), float4(accent.rgb, accent.a * rim));
        float advance = adv / scale;
        float inX = step(-0.5, q.x) * step(q.x, advance + 0.5);
        float thick = max(2.6, texel);
        if ((sp.flags & RichUnder) != 0 || hovered) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1 - abs(q.y - 7) / thick * 2 + 0.5)), col);
        if ((sp.flags & RichStrike) != 0) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1 - abs(q.y + 12) / thick * 2 + 0.5)), col);
        if (flash > 0) col.rgb = lerp(col.rgb, float3(1), flash * 0.7);
    }
    return float4(col.rgb, col.a * shownBy);
}

/// Full look: runs built-in layers plus dispatched Under and Ink effects from engine.rich.dispatch.
public float4 quadColour(RichGlyph g, RichSpan sp, uint idx, uint layer, float2 local, bool bent, RichView v)
{
    float scale = sp.size / FieldEm;
    float2 q = local / scale;
    float2 fw = fwidth(q);
    float texel = max(max(fw.x, fw.y), 1e-3);
    float edge = 0.75 * texel / (2 * FieldSpread);
    bool bakedInk = texel >= FieldEm / BakedInkPx;
    uint gf = glyphFlags(g);
    float adv = glyphAdvance(g);
    float lh = glyphLineHeight(g);
    float2 shOff = unpackHalf2(sp.shadowOffset);
    bool bold = (sp.flags & RichBold) != 0;
    float reveal = v.clock - g.revealAt;
    float k01 = saturate(reveal / RichRevealTime);
    float shownBy = v.alwaysShown || (sp.flags & RichAlwaysShown) != 0 ? 1.0 : saturate(k01 * 3.0);
    bool spoiler = (sp.flags & RichSpoiler) != 0;
    bool hidden = spoiler && v.hover != sp.link && v.clicked != sp.link;
    bool linked = sp.link != 0 && !spoiler;
    bool hovered = linked && v.hover == sp.link;
    float flash = linked && v.clicked == sp.link ? saturate(1 - (v.clock - v.clickedAt) / 0.5) : 0;
    bool caret = (sp.flags & RichCursor) != 0 && idx + 1 == v.shown;
    uint fxCount = spanEffectCount(sp);
    uint fxStart = v.effectBase + spanEffectOffset(sp);
    float4 col = float4(0);

    if (layer == 0) {
        col = unpackColour(sp.back);
        if (bent) {
            float4 back = backBox(g, sp, caret);
            float2 step = max(fwidth(local), float2(1e-3, 1e-3));
            float2 inside = saturate(min(local - back.xy, back.zw - local) / step + 0.5);
            col.a *= inside.x * inside.y;
        }
        if (spoiler) {
            float2 lo = float2(0, g.lineTop - g.at.y);
            float4 cover = richSpoiler(local, lo, lo + float2(adv, lh), v.rect.xy + g.at + local,
                (gf & GlyphSpanStart) != 0, (gf & GlyphSpanEnd) != 0, time);
            col = richOver(hidden ? cover : float4(cover.rgb, cover.a * 0.25), col);
        }
        if (hovered) col = richOver(float4(0.45, 0.78, 1, 0.18), col);
        if (flash > 0) col = richOver(float4(1, 1, 1, 0.45 * flash), col);
        if (caret) {
            float x0 = adv + sp.size * 0.05, x1 = x0 + max(sp.size * 0.08, 2);
            float on = v.typing ? 1 : smoothstep(-0.15, 0.15, sin(v.clock * 6));
            float bar = saturate(min(local.x - x0, x1 - local.x) + 0.5) * saturate(min(local.y + sp.size * 0.8, sp.size * 0.2 - local.y) + 0.5);
            float4 ink = unpackColour(g.colour);
            col = richOver(float4(ink.rgb, ink.a * bar * on), col);
            shownBy = 1;
        }
    } else if (layer == 1) {
        float4 glow = unpackColour(sp.glow), shadow = unpackColour(sp.shadow);
        float halo = glow.a > 0 ? pow(smoothstep(0.02, 0.5, glyphFieldBaked(g.slot, bold, q)), 2.2) * glow.a : 0;
        float shade = shadow.a > 0 ? smoothstep(0.34, 0.54, glyphFieldBaked(g.slot, bold, q - shOff / scale)) * shadow.a : 0;
        col = richOver(float4(glow.rgb, halo), float4(shadow.rgb, shade));
        if ((sp.flags & RichSpanHasUnder) != 0) {
            Under u = {};
            u.colour = col;
            u.sizing = false;
            u.q = q;
            u.local = local;
            u.at = g.at;
            u.rectSize = v.rect.zw;
            u.glow = glow;
            u.shadow = shadow;
            u.shadowOffset = shOff;
            u.scale = scale;
            u.texel = texel;
            u.edge = edge;
            u.advance = adv;
            u.slot = g.slot;
            u.index = idx;
            u.glyphFlags = gf;
            u.size = sp.size;
            u.bold = bold;
            u.age = reveal;
            for (uint k = 0u; k < fxCount; k++) {
                RichEffect fx = richEffects[fxStart + k];
                _richApplyUnder(fx.id, u, 1.0, fx.args);
            }
            col = u.colour;
        }
        col.a *= hidden ? 0 : 1;
    } else {
        float4 fill = unpackColour(g.colour);
        if (hovered) fill.rgb = lerp(fill.rgb, float3(1), 0.45);
        float inkReach = fieldReach(0.5 - edge, 0.5 + edge);
        float f = glyphFieldPick(g.slot, bold, q, inkReach, bakedInk);
        float cover = smoothstep(0.5 - edge, 0.5 + edge, f);

        Ink ink = {};
        ink.colour = fill;
        ink.cover = cover;
        ink.field = f;
        ink.q = q;
        ink.local = local;
        ink.at = g.at;
        ink.rectSize = v.rect.zw;
        ink.glow = unpackColour(sp.glow);
        ink.accent = unpackColour(sp.accent);
        ink.shadowOffset = shOff;
        ink.scale = scale;
        ink.texel = texel;
        ink.edge = edge;
        ink.advance = adv;
        ink.slot = g.slot;
        ink.index = idx;
        ink.flags = gf;
        ink.bold = bold;
        ink.age = reveal;

        if ((sp.flags & RichSpanHasInk) != 0) {
            for (uint k = 0u; k < fxCount; k++) {
                RichEffect fx = richEffects[fxStart + k];
                _richApplyInk(fx.id, ink, 1.0, fx.args);
            }
        }
        if (sp.reveal != 0u) {
            uint noArgs[6] = { 0u, 0u, 0u, 0u, 0u, 0u };
            float revAmount = 1.0 - saturate(reveal / RichRevealTime);
            _richApplyInk(sp.reveal, ink, revAmount, noArgs);
        }

        float wide = sp.outline * FieldEm / (2 * FieldSpread);
        float rim = sp.outline > 0 ? smoothstep(0.5 - wide - edge, 0.5 - wide + edge, f) : 0;
        float4 accent = unpackColour(sp.accent);
        col = richOver(float4(ink.colour.rgb, ink.colour.a * ink.cover), float4(accent.rgb, accent.a * rim));

        float advance = adv / scale;
        float inX = step(-0.5, q.x) * step(q.x, advance + 0.5);
        float thick = max(2.6, texel);
        if ((sp.flags & RichUnder) != 0 || hovered) col = richOver(float4(ink.colour.rgb, ink.colour.a * inX * saturate(1 - abs(q.y - 7) / thick * 2 + 0.5)), col);
        if ((sp.flags & RichStrike) != 0) col = richOver(float4(ink.colour.rgb, ink.colour.a * inX * saturate(1 - abs(q.y + 12) / thick * 2 + 0.5)), col);
        if (flash > 0) col.rgb = lerp(col.rgb, float3(1), flash * 0.7);
        col.a *= hidden ? 0 : 1;
    }
    return float4(col.rgb, col.a * shownBy);
}
