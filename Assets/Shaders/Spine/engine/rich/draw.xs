module engine.rich.draw;
use engine.text;
use engine.rich.rich;
use engine.font.outline;
use engine.font.render;
use engine.font.bands;

// Doll 2 and 3 of rich text. Every glyph comes three times (layout.xs): its background (still, the line's height under
// its advance), its shadow and glow, and its ink. A glyph's corners are in its own space (pixels from its pen on the
// baseline, y down) and go to the fragment as `local`, so whatever moves a glyph (wave, shake, swing, the typewriter's
// pop) moves its whole shape, and the look reads the font strip where its own space says.

float richOutBack(float k) { float m = k - 1.0; return 1.0 + 2.70158 * m * m * m + 1.70158 * m * m; }

/// Seconds a glyph takes to show once revealed.
public const float RichRevealTime = 0.28;

// Doll 2: a glyph's quad for its layer, moved by its effects.
system rich_corners
    each corner c < 6 of RichGlyph g of entity e (in RichState rs)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    uint layer = (g.flags >> RichLayerShift) & 3u;
    float s = g.size / TextEm;
    bool icon = richIsIcon(g.code);
    bool outline = richIsOutline(g.code);
    bool space = (g.flags & RichSpace) != 0u;
    float2 lo, hi;
    bool need;
    if (layer == 0u) {
        need = g.back.a > 0.0 || g.link != 0u;
        lo = float2(0.0, g.lineTop - g.at.y);
        hi = float2(g.advance, g.lineTop + g.lineHeight - g.at.y);
    } else {
        lo = icon ? float2(g.advance * 0.5 - g.size * 0.55, -g.size * 0.9) : float2(-TextSpread, -TextBaseline - TextSpread) * s;
        hi = icon ? float2(g.advance * 0.5 + g.size * 0.55, g.size * 0.25) : lo + float2(TextCellW, TextCellH) * s;
        float edge = g.size * (0.12 + g.outline);
        if (outline) {
            // the outline's own box (font units, y up) once decoded; nothing until then
            FontSlot slot = font_cache.slots[min(g.code & 0xFFFFu, FontSlots - 1u)];
            float k = g.size / float(max(slot.upem, 1u));
            lo = float2(slot.box.x, -slot.box.w) * k;
            hi = float2(slot.box.z, -slot.box.y) * k;
            if (slot.ready == 0u || slot.count == 0u || (g.code & 0xFFFFu) >= FontSlots) { lo = float2(0.0, 0.0); hi = lo; space = true; }
            edge = g.size * (0.03 + g.outline) + ((g.flags & RichGlitch) != 0u ? g.size * 0.3 : 0.0);
        }
        if (space) { lo.x = 0.0; hi.x = g.advance; }
        float reach = layer == 1u ? max(abs(g.motion.z), abs(g.motion.w)) + g.size * 0.25 : edge;
        lo -= reach;
        hi += reach;
        need = layer == 1u ? (g.shadow.a > 0.0 || g.glow.a > 0.0) && !space
                           : !space || (g.flags & (RichUnder | RichStrike)) != 0u || g.link != 0u;
    }
    float2 l = lerp(lo, hi, uv);
    float2 spot = g.at + l;
    float reveal = rs.clock - g.revealAt;
    if (reveal < 0.0 || !need) {
        spot = g.at;
        l = float2(0.0, 0.0);
        lo = float2(0.0, 0.0);
        hi = float2(0.0, 0.0);
    } else if (layer != 0u) {
        float2 pivot = float2(g.advance * 0.5, -g.size * 0.32);
        float2 d = l - pivot;
        if ((g.flags & RichItalic) != 0u) d.x -= (l.y + g.size * 0.1) * 0.21;
        float idx = float(g.index);
        float amp = g.motion.x, freq = g.motion.y;
        float scale = 1.0, angle = 0.0;
        float2 move = float2(0.0, 0.0);
        uint f = g.flags;
        if ((f & RichWave) != 0u) move.y += sin(time * freq * 2.0 + idx * 0.55) * amp;
        if ((f & RichShake) != 0u) {
            uint tick = uint(time * 24.0);
            move += (float2(richHash(g.index, tick), richHash(g.index + 911u, tick)) - 0.5) * 2.0 * amp;
        }
        if ((f & RichTornado) != 0u) {
            float a = time * freq * 2.0 + idx * 0.6;
            move += float2(cos(a), sin(a)) * amp;
        }
        if ((f & RichPulse) != 0u) scale *= 1.0 + 0.16 * (0.5 + 0.5 * sin(time * freq * 2.0));
        if ((f & RichSwing) != 0u) angle += sin(time * freq * 1.5 + idx * 0.45) * 0.3;
        if ((f & RichBounce) != 0u) move.y -= abs(sin(time * freq * 1.5 + idx * 0.35)) * amp * 1.8;
        if ((f & RichSpin) != 0u) angle += time * freq * 1.2 + idx * 0.4;

        float k = saturate(reveal / RichRevealTime);
        uint mode = (f >> RichRevealShift) & 3u;
        if (mode == 0u) { scale *= richOutBack(k); angle += (1.0 - k) * 0.6; }
        else if (mode == 1u) move.y -= (1.0 - k) * (1.0 - k) * g.size * 0.9;

        float cs = cos(angle), sn = sin(angle);
        float2 turned = float2(d.x * cs - d.y * sn, d.x * sn + d.y * cs) * scale;
        spot = g.at + pivot + turned + move;
    }
    c.place(spot, uv, l, hi - lo);
}

float richSegment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba)));
}

/// An icon's distance in em texels (TextEm to the em), from its middle, y down.
float richIconDistance(uint icon, float2 p)
{
    if (icon == 0u) return length(p) - 6.0;
    if (icon == 1u) {
        float2 q = float2(abs(p.x), -p.y);
        const float2 k1 = float2(0.809016994375, -0.587785252292);
        const float2 k2 = float2(-k1.x, k1.y);
        q -= 2.0 * max(dot(k1, q), 0.0) * k1;
        q -= 2.0 * max(dot(k2, q), 0.0) * k2;
        q.x = abs(q.x);
        q.y -= 16.0;
        float2 ba = 0.45 * float2(-k1.y, k1.x) * 16.0 - float2(0.0, 16.0);
        float h = clamp(dot(q, ba) / dot(ba, ba), 0.0, 1.0);
        return length(q - ba * h) * sign(q.y * ba.x - q.x * ba.y);
    }
    if (icon == 2u) {
        float2 q = float2(abs(p.x), 8.0 - p.y) / 26.0 + float2(0.0, 0.1);
        float d;
        if (q.y + q.x > 1.0) d = length(q - float2(0.25, 0.75)) - 0.35355;
        else d = sqrt(min(dot(q - float2(0.0, 1.0), q - float2(0.0, 1.0)), dot(q - 0.5 * max(q.x + q.y, 0.0), q - 0.5 * max(q.x + q.y, 0.0)))) * sign(q.x - q.y);
        return d * 26.0;
    }
    if (icon == 3u) {
        float head = length((p - float2(-4.0, 9.0)) * float2(1.0, 1.35)) - 6.5;
        float stem = richSegment(p, float2(2.0, 9.0), float2(2.0, -16.0)) - 1.6;
        float flag = richSegment(p, float2(2.0, -16.0), float2(10.0, -8.0)) - 2.0;
        return min(head, min(stem, flag));
    }
    if (icon == 4u) return (abs(p.x) * 1.4 + abs(p.y) - 15.0) * 0.58;
    if (icon == 5u) return min(richSegment(p, float2(-12.0, 0.0), float2(11.0, 0.0)), min(richSegment(p, float2(2.0, -9.0), float2(12.0, 0.0)), richSegment(p, float2(2.0, 9.0), float2(12.0, 0.0)))) - 2.4;
    if (icon == 6u) return min(richSegment(p, float2(-11.0, 0.0), float2(-3.0, 9.0)), richSegment(p, float2(-3.0, 9.0), float2(12.0, -11.0))) - 2.6;
    return min(richSegment(p, float2(-9.0, -9.0), float2(9.0, 9.0)), richSegment(p, float2(-9.0, 9.0), float2(9.0, -9.0))) - 2.6;
}

/// How far (em texels) a field must be exact for a look reading it between `lo` and `hi`: farther it is past both.
float richReach(float lo, float hi) { return max(abs(0.5 - lo), abs(0.5 - hi)) * 2.0 * TextSpread + 1.0; }

/// A glyph's field at `q` (em texels from its pen on the baseline): one half on its edge, as the font strip has it.
/// An outline's is exact only within `reach` texels of its edge (richReach); past it, it reads as fully in or out.
float richField(RichGlyph g, float2 q, FontSlot* slots, FontCurve* curves, uint* bandAt, uint* bandRefs, float reach)
{
    if (richIsOutline(g.code)) {
        uint at = g.code & 0xFFFFu;
        if (at >= FontSlots) return 0.0;
        FontSlot s = slots[at];
        if (s.ready == 0u) return 0.0;
        float units = float(s.upem) / TextEm;
        float2 p = float2(q.x, -q.y) * units;
        float far = min(reach, 2.0 * TextSpread) * units;
        if (any(p < s.box.xy - far) || any(p > s.box.zw + far)) return 0.0;
        return saturate(0.5 - fontField(curves, bandAt, bandRefs, at, s, p, far) / units / (2.0 * TextSpread));
    }
    if (g.code >= RichIconBase) {
        float2 middle = float2(g.advance / (g.size / TextEm) * 0.5, -13.0);
        return saturate(0.5 - richIconDistance(g.code - RichIconBase, q - middle) / (2.0 * TextSpread));
    }
    float2 cell = q + float2(TextSpread, TextBaseline + TextSpread);
    if (any(cell < 0.0) || cell.x > TextCellW || cell.y > TextCellH) return 0.0;
    uint slot = clamp(g.code, TextFirst, TextFirst + TextCount - 1u) - TextFirst;
    return sampleTextureLod(textFont, float2((float(slot) + cell.x / TextCellW) / float(TextCount), cell.y / TextCellH), 0.0).a;
}

float4 richOver(float4 top, float4 under)
{
    float a = top.a + under.a * (1.0 - top.a);
    if (a <= 1e-5) return float4(0.0, 0.0, 0.0, 0.0);
    return float4((top.rgb * top.a + under.rgb * under.a * (1.0 - top.a)) / a, a);
}

// Doll 3: a glyph's background, its shadow and glow, or its ink.
system rich_look
    each fragment px of entity e (in RichState s, in DrawRect r, in DynamicMesh mesh)
{
    RichGlyph g = mesh.at<RichGlyph>(px.primId);
    FontSlot* fs = font_cache.slots;
    FontCurve* fc = font_cache.curves;
    uint* ba = font_bands.bandAt;
    uint* br = font_bands.bandRefs;
    float sc = max(g.size / TextEm, 1e-4);
    float2 q = px.local / sc;
    float2 fw2 = fwidth(q);
    float texel = max(max(fw2.x, fw2.y), 1e-3);
    float edge = 0.75 * texel / (2.0 * TextSpread);
    uint layer = (g.flags >> RichLayerShift) & 3u;
    uint mode = (g.flags >> RichRevealShift) & 3u;
    float k = saturate((s.clock - g.revealAt) / RichRevealTime);
    float shownBy = mode == 3u ? 1.0 : mode == 2u ? k : saturate(k * 3.0);
    bool hovered = g.link != 0u && s.hover == g.link;
    float flash = (g.link != 0u && s.clicked == g.link) ? saturate(1.0 - (s.clock - s.clickedAt) / 0.5) : 0.0;
    float idx = float(g.index);
    float th = 0.5 - ((g.flags & RichBold) != 0u && !richIsOutline(g.code) ? 0.075 : 0.0);   // an outline face carries its own weight
    float4 col = float4(0.0, 0.0, 0.0, 0.0);

    if (layer == 0u) {
        col = g.back;
        if (hovered) col = richOver(float4(0.45, 0.78, 1.0, 0.18), col);
        if (flash > 0.0) col = richOver(float4(1.0, 1.0, 1.0, 0.45 * flash), col);
    } else if (layer == 1u) {
        float lift = (g.flags & RichNeon) != 0u ? 0.75 + 0.25 * sin(time * 7.0 + idx * 0.3) * step(0.08, frac(time * 0.37 + idx * 0.013)) : 1.0;
        float body = richField(g, q, fs, fc, ba, br, richReach(0.02, 0.02));
        float glow = pow(smoothstep(0.02, th, body), 2.2) * g.glow.a * lift;
        float shade = smoothstep(th - 0.16, th + 0.04, richField(g, q - g.motion.zw / sc, fs, fc, ba, br, richReach(th - 0.16, th + 0.04))) * g.shadow.a;
        col = richOver(float4(g.glow.rgb, glow), float4(g.shadow.rgb, shade));
    } else {
        float4 fill = g.colour;
        if ((g.flags & RichRainbow) != 0u) fill.rgb = richHue(frac(idx * 0.045 - time * 0.35)) * 0.8 + 0.25;
        if (hovered) fill.rgb = lerp(fill.rgb, float3(1.0, 1.0, 1.0), 0.45);
        float ink;
        float inkReach = richReach(th - edge, th + edge);
        if ((g.flags & RichGlitch) != 0u) {
            uint tick = uint(time * 14.0);
            float jolt = richHash(g.index, tick) > 0.82 ? (richHash(g.index + 7u, tick) - 0.5) * 10.0 : 0.0;
            float band = floor((q.y + 60.0) / 7.0);
            float2 slip = float2((richHash(uint(band) + g.index * 13u, tick) > 0.86 ? 6.0 : 0.0) + jolt, 0.0);
            float fr = smoothstep(th - edge, th + edge, richField(g, q - slip + float2(2.2, 0.0), fs, fc, ba, br, inkReach));
            float fg = smoothstep(th - edge, th + edge, richField(g, q - slip, fs, fc, ba, br, inkReach));
            float fb = smoothstep(th - edge, th + edge, richField(g, q - slip - float2(2.2, 0.0), fs, fc, ba, br, inkReach));
            ink = max(fr, max(fg, fb));
            fill.rgb = ink > 0.0 ? fill.rgb * float3(fr, fg, fb) / ink + float3(fr - fg, 0.0, fb - fg) * 0.35 : fill.rgb;
        } else
            ink = smoothstep(th - edge, th + edge, richField(g, q, fs, fc, ba, br, inkReach));
        if ((g.flags & RichShimmer) != 0u) {
            float sweep = frac(time * 0.45) * (r.rect.z + 400.0) - 200.0;
            float x = g.at.x - r.rect.x + px.local.x - px.local.y * 0.5;
            fill.rgb = lerp(fill.rgb, float3(1.0, 1.0, 1.0), exp(-pow((x - sweep) / 26.0, 2.0)) * 0.85);
        }
        float wide = g.outline * TextEm / (2.0 * TextSpread);
        float rim = g.outline > 0.0 ? smoothstep(th - wide - edge, th - wide + edge, richField(g, q, fs, fc, ba, br, richReach(th - wide - edge, th - wide + edge))) : 0.0;
        col = richOver(float4(fill.rgb, fill.a * ink), float4(g.accent.rgb, g.accent.a * rim));

        float adv = g.advance / sc;
        float inX = step(-0.5, q.x) * step(q.x, adv + 0.5);
        bool under = (g.flags & RichUnder) != 0u || hovered;
        float lineW = max(2.6, texel);
        if (under) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1.0 - abs(q.y - 7.0) / lineW * 2.0 + 0.5)), col);
        if ((g.flags & RichStrike) != 0u) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1.0 - abs(q.y + 12.0) / lineW * 2.0 + 0.5)), col);
        if (flash > 0.0) col.rgb = lerp(col.rgb, float3(1.0, 1.0, 1.0), flash * 0.7);
    }
    merge float4(col.rgb, col.a * shownBy) into e.target with blend mix;
}
