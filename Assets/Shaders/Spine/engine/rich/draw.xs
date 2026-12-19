module engine.rich.draw;
use engine.text;
use engine.rich.rich;
use engine.font.outline;
use engine.font.render;
use engine.font.bands;
use engine.rich.effects;
use engine.rich.path;
use engine.rich.kinetic;
use engine.rich.pose;

// Doll 2 and 3 of rich text. Every glyph comes three times (layout.xs): its background (still, the line's height under
// its advance), its shadow and glow, and its ink. A glyph's corners are in its own space (pixels from its pen on the
// baseline, y down) and go to the fragment as `local`, so whatever moves a glyph (wave, shake, swing, the typewriter's
// pop) moves its whole shape, and the look reads the font strip where its own space says.

// Doll 2: a glyph's quad for its layer, moved by its effects (its pose, pose.xs), then along a path or tilted. A bent
// text's quad is the box round its bent shape in target pixels, and `local` carries those pixels: the look unbends
// them (path.xs).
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
        bool caret = (g.fx & RichFxCursor) != 0u && g.index + 1u == rs.shown;
        need = g.back.a > 0.0 || g.link != 0u || caret;
        float4 back = richBackBox(g, caret);
        lo = back.xy;
        hi = back.zw;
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
        float2 deep = layer == 1u && has<RichExtrude>(e) ? get<RichExtrude>(e.id).depth : float2(0.0, 0.0);   // kinetic.xs
        lo -= reach + max(-deep, float2(0.0, 0.0));
        hi += reach + max(deep, float2(0.0, 0.0));
        bool fire = (g.fx & RichFxFire) != 0u;
        if (fire && layer == 1u) { lo.y -= g.size * 0.55; lo.x -= g.size * 0.1; hi.x += g.size * 0.1; }
        need = layer == 1u ? (g.shadow.a > 0.0 || g.glow.a > 0.0 || fire || any(deep != float2(0.0, 0.0))) && !space
                           : !space || (g.flags & (RichUnder | RichStrike)) != 0u || g.link != 0u;
    }
    float2 l = lerp(lo, hi, uv);
    float2 spot = g.at;
    float reveal = rs.clock - g.revealAt;
    bool sung = has<RichSung>(e);     // karaoke shows every glyph before it is sung (kinetic.xs)
    float4 box = get<DrawRect>(e.id).rect;
    if ((reveal < 0.0 && !sung) || !need) {
        l = float2(0.0, 0.0);
        lo = float2(0.0, 0.0);
        hi = float2(0.0, 0.0);
    } else {
        bool beat = has<RichBeat>(e);
        RichPose pose = richPose(g, reveal, layer == 0u, beat, beat ? get<RichBeat>(e.id) : RichBeat(), sung,
            sung ? get<RichSung>(e.id) : RichSung(), box);
        bool path = has<RichPath>(e);
        uint kind = has<RichOnArc>(e) ? 0u : has<RichOnQuadratic>(e) ? 1u : has<RichOnCubic>(e) ? 2u : has<RichOnSine>(e) ? 3u : 4u;
        if (path && has<RichPathBends>(e)) {
            // bent: a quad turned to the curve at the glyph's middle, round its corners and edges taken through the
            // curve, over by the bulge between them (a quarter of an edge's middle off its chord, for an arc)
            RichPath rp = get<RichPath>(e.id);
            bool loops = has<RichPathLoops>(e);
            float lens[RichPathSteps + 1u];
            if (kind != 0u) richPathTable(rp, kind, lens);
            float2 bent[9];
            for (uint k = 0u; k < 9u; k++)
                bent[k] = richPathBend(rp, kind, loops, lens, box, g, richPosed(pose, lerp(lo, hi, float2(float(k % 3u), float(k / 3u)) * 0.5)));
            float2 at = bent[4];
            float2 t = normalize(bent[5] - bent[3] + float2(1e-6, 0.0));
            float2 n = float2(-t.y, t.x);
            float2 mn = float2(1e9, 1e9), mx = float2(-1e9, -1e9);
            for (uint k = 0u; k < 9u; k++) {
                float2 f = float2(dot(bent[k] - at, t), dot(bent[k] - at, n));
                mn = min(mn, f);
                mx = max(mx, f);
            }
            float bulge = max(length(bent[1] - (bent[0] + bent[2]) * 0.5), length(bent[7] - (bent[6] + bent[8]) * 0.5));
            float pad = 1.5 + 0.3 * bulge;
            float2 f = lerp(mn - pad, mx + pad, uv);
            spot = at + t * f.x + n * f.y;
            l = spot;
            lo = mn - pad;
            hi = mx + pad;
        } else {
            spot = richPosed(pose, l);
            if (path) {
                // whole glyphs ride the path, each turned to its tangent at its middle
                float2 pen = g.at;
                if (beat) {
                    RichBeat b = get<RichBeat>(e.id);
                    pen = box.xy + box.zw * 0.5 + (pen - box.xy - box.zw * 0.5) * (1.0 + b.thump * richKick(b, 0u));
                }
                spot = richPathPlace(get<RichPath>(e.id), kind, has<RichPathLoops>(e), box, pen, g.advance, g.lineTop, spot);
            }
            if (has<RichTilt>(e)) spot = richTiltPlace(get<RichTilt>(e.id), box, spot);
        }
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
    return saturate(0.5 + textDistance(g.code, 1u, cell) / (2.0 * TextSpread));
}

/// `richField` without the sharp corners of the strip's glyphs, whose creases a bevel's slope would show.
float richSmoothField(RichGlyph g, float2 q, FontSlot* slots, FontCurve* curves, uint* bandAt, uint* bandRefs, float reach)
{
    if (richIsOutline(g.code) || g.code >= RichIconBase) return richField(g, q, slots, curves, bandAt, bandRefs, reach);
    float2 cell = q + float2(TextSpread, TextBaseline + TextSpread);
    if (any(cell < 0.0) || cell.x > TextCellW || cell.y > TextCellH) return 0.0;
    return saturate(0.5 + textSmoothDistance(g.code, 1u, cell) / (2.0 * TextSpread));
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
    float2 on = px.screenUv * screenSize;
    if (any(on < r.cut.xy) || any(on >= r.cut.zw)) discard;
    RichGlyph g = mesh.at<RichGlyph>(px.primId);
    FontSlot* fs = font_cache.slots;
    FontCurve* fc = font_cache.curves;
    uint* ba = font_bands.bandAt;
    uint* br = font_bands.bandRefs;
    float sc = max(g.size / TextEm, 1e-4);
    float reveal = s.clock - g.revealAt;
    // the pixel in the glyph's own space: as laid, or for a bent text, unbent off its path and out of its pose
    float2 local = px.local;
    uint layer = (g.flags >> RichLayerShift) & 3u;
    bool bent = has<RichPath>(e) && has<RichPathBends>(e);
    if (bent) {
        RichPath rp = get<RichPath>(e.id);
        uint kind = has<RichOnArc>(e) ? 0u : has<RichOnQuadratic>(e) ? 1u : has<RichOnCubic>(e) ? 2u : has<RichOnSine>(e) ? 3u : 4u;
        float lens[RichPathSteps + 1u];
        if (kind != 0u) richPathTable(rp, kind, lens);
        bool beat = has<RichBeat>(e), sung = has<RichSung>(e);
        RichPose pose = richPose(g, reveal, layer == 0u, beat, beat ? get<RichBeat>(e.id) : RichBeat(), sung,
            sung ? get<RichSung>(e.id) : RichSung(), r.rect);
        float middle = richPosed(pose, float2(g.advance * 0.5, -g.size * 0.35)).x;
        local = richUnposed(pose, richPathFlat(rp, kind, has<RichPathLoops>(e), lens, r.rect, g, middle,
            g.advance * 0.5 + g.size, px.local));
    }
    float2 q = local / sc;
    float2 fw2 = fwidth(q);
    float texel = max(max(fw2.x, fw2.y), 1e-3);
    float edge = 0.75 * texel / (2.0 * TextSpread);
    uint mode = (g.flags >> RichRevealShift) & RichRevealMask;
    float k = saturate(reveal / RichRevealTime);
    float shownBy = mode == 3u || mode == 4u || mode == 5u || has<RichSung>(e) ? 1.0 : mode == 2u ? k : saturate(k * 3.0);
    bool spoiler = (g.fx & RichFxSpoiler) != 0u;
    bool hidden = spoiler && s.hover != g.link && s.clicked != g.link;
    bool linked = g.link != 0u && !spoiler;
    bool hovered = linked && s.hover == g.link;
    float flash = (linked && s.clicked == g.link) ? saturate(1.0 - (s.clock - s.clickedAt) / 0.5) : 0.0;
    float idx = float(g.index);
    float th = 0.5 - ((g.flags & RichBold) != 0u && !richIsOutline(g.code) ? 0.075 : 0.0);   // an outline face carries its own weight
    float4 col = float4(0.0, 0.0, 0.0, 0.0);
    // a dissolve or burn reveal: what of the glyph shows yet, and how hot its front is
    float2 burn = mode == 4u || mode == 5u ? richDissolve(q, idx, saturate((s.clock - g.revealAt) / 0.5)) : float2(1.0, 0.0);
    float blink = (g.fx & RichFxBlink) != 0u ? richBlink(g.motion.y, time) : 1.0;

    if (layer == 0u) {
        col = g.back;
        if (bent) {
            // the quad is the bent shape's box: only the background's own box inside it is painted
            float4 back = richBackBox(g, (g.fx & RichFxCursor) != 0u && g.index + 1u == s.shown);
            float2 fw = max(fwidth(local), float2(1e-3, 1e-3));
            float2 inside = saturate((min(local - back.xy, back.zw - local)) / fw + 0.5);
            col.a *= inside.x * inside.y;
        }
        if ((g.fx & RichFxMark) != 0u)
            col.a *= richMark(local, g.at.x + local.x, g.size, g.advance, (g.fx & RichFxStart) != 0u, (g.fx & RichFxEnd) != 0u);
        if (spoiler) {
            float2 lo = float2(0.0, g.lineTop - g.at.y);
            float4 cover = richSpoiler(local, lo, lo + float2(g.advance, g.lineHeight), g.at + local,
                (g.fx & RichFxStart) != 0u, (g.fx & RichFxEnd) != 0u, time);
            col = richOver(hidden ? cover : float4(cover.rgb, cover.a * 0.25), col);
        }
        if (hovered) col = richOver(float4(0.45, 0.78, 1.0, 0.18), col);
        if (flash > 0.0) col = richOver(float4(1.0, 1.0, 1.0, 0.45 * flash), col);
        if ((g.fx & RichFxCursor) != 0u && g.index + 1u == s.shown) {
            // the caret, just past the last glyph typed: solid while typing, blinking once done
            float x0 = g.advance + g.size * 0.05, x1 = x0 + max(g.size * 0.08, 2.0);
            float on = s.typing != 0u ? 1.0 : smoothstep(-0.15, 0.15, sin(s.clock * 6.0));
            float bar = saturate(min(local.x - x0, x1 - local.x) + 0.5) * saturate(min(local.y + g.size * 0.8, g.size * 0.2 - local.y) + 0.5);
            col = richOver(float4(g.colour.rgb, g.colour.a * bar * on), col);
            shownBy = 1.0;
        }
    } else if (layer == 1u) {
        float lift = (g.flags & RichNeon) != 0u ? 0.75 + 0.25 * sin(time * 7.0 + idx * 0.3) * step(0.08, frac(time * 0.37 + idx * 0.013)) : 1.0;
        float body = richField(g, q, fs, fc, ba, br, richReach(0.02, 0.02));
        float glow = pow(smoothstep(0.02, th, body), 2.2) * g.glow.a * lift;
        float shade = smoothstep(th - 0.16, th + 0.04, richField(g, q - g.motion.zw / sc, fs, fc, ba, br, richReach(th - 0.16, th + 0.04))) * g.shadow.a;
        col = richOver(float4(g.glow.rgb, glow), float4(g.shadow.rgb, shade));
        if (has<RichExtrude>(e)) {
            // solid depth (kinetic.xs): the shape again back along its depth, near to far, over the shadow
            RichExtrude x = get<RichExtrude>(e.id);
            float4 solid = float4(0.0, 0.0, 0.0, 0.0);
            uint steps = clamp(x.steps, 1u, 32u);
            for (uint n = steps; n >= 1u; n--) {
                float f = float(n) / float(steps);
                float inside = smoothstep(th - edge, th + edge, richField(g, q - x.depth * f / sc, fs, fc, ba, br, richReach(th - edge, th + edge)));
                solid = richOver(float4(lerp(x.near, x.far, f).rgb, lerp(x.near, x.far, f).a * inside), solid);
            }
            col = richOver(solid, col);
        }
        if ((g.fx & RichFxFire) != 0u)
            col = richOver(richFireColour(richField(g, richFireAt(q, idx, time), fs, fc, ba, br, richReach(0.02, 0.6))), col);
        col.a *= burn.x * blink * (hidden ? 0.0 : 1.0);
    } else {
        float4 fill = g.colour;
        if ((g.flags & RichRainbow) != 0u) fill.rgb = richHue(frac(idx * 0.045 - time * 0.35)) * 0.8 + 0.25;
        if (has<RichSung>(e)) fill = richSungFill(get<RichSung>(e.id), g, s.clock - g.revealAt, local.x, fill);    // karaoke (kinetic.xs)
        if (hovered) fill.rgb = lerp(fill.rgb, float3(1.0, 1.0, 1.0), 0.45);
        float ink;
        float inkReach = richReach(th - edge, th + edge);
        bool bevel = (g.fx & (RichFxChrome | RichFxEmboss)) != 0u;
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
        } else if ((g.fx & RichFxHolo) != 0u) {
            // projected: rows that slip now and then, colour fringes, scanlines, a band rolling down the box, a flicker
            float y = g.at.y + local.y;
            uint tick = uint(time * 18.0);
            float row = floor(y / 5.0);
            float slip = richHash(uint(row) * 3u + 11u, tick) > 0.94 ? (richHash(uint(row), tick + 5u) - 0.5) * 14.0 : 0.0;
            float2 hq = q - float2(slip, 0.0);
            float fm = richField(g, hq, fs, fc, ba, br, richReach(th - 0.2, th + 0.25));
            float fr = smoothstep(th - edge, th + edge, richField(g, hq + float2(2.0, 0.0), fs, fc, ba, br, inkReach));
            float fb = smoothstep(th - edge, th + edge, richField(g, hq - float2(2.0, 0.0), fs, fc, ba, br, inkReach));
            float body = smoothstep(th - edge, th + edge, fm);
            ink = max(body, max(fr, fb));
            float rim = body - smoothstep(th + 0.06, th + 0.22, fm);
            float scan = 0.6 + 0.4 * (0.5 + 0.5 * sin(y * 2.0944));
            float rollAt = r.rect.y + (frac(time * 0.35) * 1.4 - 0.2) * r.rect.w;
            float roll = exp(-pow((y - rollAt) / 10.0, 2.0));
            float flick = richHash(tick, 4099u) > 0.92 ? 0.6 : 1.0;
            float3 tint = g.glow.a > 0.0 ? g.glow.rgb : float3(0.3, 0.85, 1.0);
            fill.rgb = tint * (0.7 + 0.6 * rim) + roll * 0.5 + float3(fr - body, 0.0, fb - body) * 0.8;
            fill.a *= saturate((0.72 + 0.28 * rim) * scan * flick + roll * 0.6);
        } else if (bevel) {
            // chrome and emboss: the bevel's normal from the field here, a step right and a step down
            float step = max(texel, 1.2);
            float bevelReach = richReach(th - edge, th + 0.3);
            float f0 = richSmoothField(g, q, fs, fc, ba, br, bevelReach);
            float fx = richSmoothField(g, q + float2(step, 0.0), fs, fc, ba, br, bevelReach);
            float fy = richSmoothField(g, q + float2(0.0, step), fs, fc, ba, br, bevelReach);
            ink = smoothstep(th - edge, th + edge, richField(g, q, fs, fc, ba, br, inkReach));
            float3 n = richBevelNormal(f0, fx, fy, th, step);
            fill.rgb = (g.fx & RichFxChrome) != 0u ? richChrome(n, q, fill.rgb) : richEmboss(n, fill.rgb);
        } else
            ink = smoothstep(th - edge, th + edge, richField(g, q, fs, fc, ba, br, inkReach));
        if ((g.fx & RichFxFire) != 0u) fill.rgb = richFireInk(q, idx, time);
        if ((g.fx & RichFxInner) != 0u) {
            float lit = smoothstep(th - 0.06, th + 0.1, richField(g, q - g.motion.zw / sc, fs, fc, ba, br, richReach(th - 0.06, th + 0.1)));
            fill.rgb = lerp(fill.rgb, g.inner.rgb, g.inner.a * (1.0 - lit));
        }
        if (mode == 5u) fill.rgb = lerp(fill.rgb, richEmber(burn.y), saturate(burn.y * 1.6));
        if ((g.flags & RichShimmer) != 0u) {
            float sweep = frac(time * 0.45) * (r.rect.z + 400.0) - 200.0;
            float x = g.at.x - r.rect.x + local.x - local.y * 0.5;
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
        col.a *= burn.x * blink * (hidden ? 0.0 : 1.0);
    }
    merge float4(col.rgb, col.a * shownBy) into e.target with blend mix;
}
