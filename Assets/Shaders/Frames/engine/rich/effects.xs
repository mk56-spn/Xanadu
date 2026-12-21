module engine.rich.effects;
using engine.rich.glyphs;

// The rich look's later effects as plain functions of a glyph's field and its own space (em texels from its pen on the
// baseline, y down; TextEm to the em), so the look reads the field and these say what it looks like: fire, the bevel
// under chrome and emboss, the highlighter, the spoiler's dust, the dissolve and burn reveals, the jelly landing.

/// Smooth value noise, about 0..1, one lattice cell a unit.
public float richNoise(float2 p)
{
    float2 i = floor(p), f = p - i;
    float2 u = f * f * (3.0 - 2.0 * f);
    uint2 c = uint2(int2(i));
    float a = richHash(c.x, c.y), b = richHash(c.x + 1u, c.y);
    float d = richHash(c.x, c.y + 1u), e = richHash(c.x + 1u, c.y + 1u);
    return lerp(lerp(a, b, u.x), lerp(d, e, u.x), u.y);
}

/// Where a flame at `q` reads the glyph's field: below it by a turbulent amount that scrolls up, so the field's top
/// edge rises in tongues that lean and flicker.
public float2 richFireAt(float2 q, float idx, float time)
{
    float rise = time * 80.0;
    float n1 = richNoise(float2(q.x * 0.16 + idx * 3.7, (q.y + rise) * 0.05));
    float n2 = richNoise(float2(q.x * 0.11 - idx * 1.3, (q.y + rise * 1.3) * 0.09));
    float n3 = richNoise(float2(q.x * 0.35 + idx * 0.7, (q.y + rise * 1.8) * 0.2));
    float lift = saturate(-(q.y + 4.0) / 30.0);
    float sway = (n2 - 0.5) * 16.0 + (n3 - 0.5) * 3.0;
    return q + float2(sway * (0.3 + lift), 2.0 + (n1 * 0.75 + n3 * 0.25) * 20.0 * (0.4 + lift));
}

/// A flame's colour and cover from the field read where richFireAt said: hot yellow by the letters, orange, then a
/// dark red at the tips, fading out.
public float4 richFireColour(float f)
{
    float h = smoothstep(0.12, 0.62, f);
    float3 c = lerp(float3(0.62, 0.07, 0.02), float3(1.0, 0.38, 0.04), saturate(h * 1.8));
    c = lerp(c, float3(1.0, 0.78, 0.3), saturate(h * 2.5 - 1.5));
    return float4(c, smoothstep(0.0, 0.4, h) * 0.9);
}

/// Burning ink: white-hot at its root on the baseline, orange towards its top, with a quick flicker.
public float3 richFireInk(float2 q, float idx, float time)
{
    float t = saturate((q.y + 30.0) / 30.0);
    float flick = 0.9 + 0.1 * richNoise(float2(time * 9.0, idx * 1.7));
    return lerp(float3(1.0, 0.82, 0.38), float3(1.0, 0.99, 0.88), t * t) * flick;
}

/// A bevel's height from the field: 0 on the glyph's edge, rising (quickly, then flattening) to 1 a few texels in.
public float richBevelHeight(float f, float th) { float x = saturate((f - th) / 0.26); return 1.0 - (1.0 - x) * (1.0 - x); }

/// The bevel's normal (y down, z towards the viewer) from the field at q, a step right and a step down.
public float3 richBevelNormal(float f0, float fx, float fy, float th, float step)
{
    float h = richBevelHeight(f0, th);
    float2 grad = float2(richBevelHeight(fx, th) - h, richBevelHeight(fy, th) - h) / step;
    return normalize(float3(-grad * 7.0, 1.0));
}

/// Mirror chrome: the view reflected off the bevel into a sky that whitens to a hard horizon over dark, warming
/// ground; tinted, with a sharp highlight from the top left.
public float3 richChrome(float3 n, float2 q, float3 tint)
{
    float y = (q.y + 14.0) / 18.0 + n.y * 0.9;
    float3 c = y < 0.0 ? lerp(float3(0.96, 0.98, 1.0), float3(0.2, 0.38, 0.78), saturate(-y * 0.9))
                       : lerp(float3(0.16, 0.1, 0.08), float3(0.98, 0.8, 0.58), saturate(y * 0.8));
    c = lerp(c, float3(1.0, 1.0, 1.0), saturate(1.0 - abs(y) * 9.0) * step(y, 0.0) * 0.6);
    // a coloured metal reflects in its own colour: the scene's brightness, tinted
    float sat = (max(tint.r, max(tint.g, tint.b)) - min(tint.r, min(tint.g, tint.b))) / max(max(tint.r, max(tint.g, tint.b)), 1e-3);
    c = lerp(c * tint, dot(c, float3(0.3, 0.59, 0.11)) * tint * 1.35, saturate(sat * 2.0));
    float spec = pow(saturate(dot(n, normalize(float3(-0.45, -0.6, 0.65)))), 40.0);
    return c * (0.7 + 0.3 * n.z) + spec * 0.9;
}

/// Emboss: the bevel lit from the top left in the text's own colour.
public float3 richEmboss(float3 n, float3 fill)
{
    float3 light = normalize(float3(-0.55, -0.7, 0.55));
    float lit = dot(n, light);
    float spec = pow(saturate(dot(reflect(-light, n), float3(0.0, 0.0, 1.0))), 18.0);
    return fill * (0.35 + 0.95 * saturate(lit)) + spec * 0.35;
}

/// A highlighter's cover at `l` (pixels from the pen on the baseline): a band from above the x-height to under the
/// baseline whose edges wander with `gx` (its x on screen, so neighbours meet), chisel-cut at the span's ends, the
/// ink pooling darker at its edges and streaked along the stroke.
public float richMark(float2 l, float gx, float size, float advance, bool start, bool end)
{
    float top = -size * 0.7 + (richNoise(float2(gx * 0.04, 3.0)) - 0.5) * size * 0.12;
    float bottom = size * 0.16 + (richNoise(float2(gx * 0.035, 9.0)) - 0.5) * size * 0.12;
    float mid = (top + bottom) * 0.5;
    float d = abs(l.y - mid) - (bottom - top) * 0.5;
    float slant = (l.y - mid) * 0.35;
    if (start) d = max(d, (-size * 0.12 + slant) - l.x);
    if (end) d = max(d, l.x - (advance + size * 0.12 + slant));
    float cover = saturate(0.5 - d);
    float streak = 0.86 + 0.14 * richNoise(float2(gx * 0.015, l.y * 0.5));
    return cover * streak * (1.0 + 0.35 * smoothstep(-size * 0.08, 0.0, d));
}

/// A spoiler's cover: a rounded slab over the line (rounded only at the span's ends) under drifting, twinkling dust.
/// `l` pixels from the pen, `lo`..`hi` the line's box under the glyph, `screen` the pixel on screen.
public float4 richSpoiler(float2 l, float2 lo, float2 hi, float2 screen, bool start, bool end, float time)
{
    float pad = (hi.y - lo.y) * 0.1;
    float r = (hi.y - lo.y) * 0.5 - pad;
    float y = l.y - (lo.y + hi.y) * 0.5;
    float d = abs(y) - r;
    if (start && l.x < lo.x + pad + r) d = length(float2(l.x - (lo.x + pad + r), y)) - r;
    if (end && l.x > hi.x - pad - r) d = length(float2(l.x - (hi.x - pad - r), y)) - r;
    float cover = saturate(0.5 - d);
    float dust = 0.0;
    for (uint k = 0u; k < 2u; k++) {
        float cell = 4.0 + float(k) * 2.0;
        float2 p = (screen + float2(time * (5.0 + float(k) * 4.0), -time * (3.0 + float(k) * 2.0))) / cell;
        float2 i = floor(p);
        uint2 ci = uint2(int2(i)) + uint2(k * 7919u, 0u);
        float2 at = float2(richHash(ci.x, ci.y), richHash(ci.y + 31u, ci.x)) * 0.7 + 0.15;
        float twinkle = 0.5 + 0.5 * sin(time * (2.0 + 3.0 * richHash(ci.x + 5u, ci.y)) + richHash(ci.y, ci.x + 9u) * 6.28);
        dust = max(dust, saturate(1.0 - length((p - i - at) * cell) / 0.9) * twinkle * step(0.35, richHash(ci.x + 77u, ci.y)));
    }
    float3 col = lerp(float3(0.17, 0.15, 0.26), float3(0.82, 0.8, 0.95), dust * 0.85);
    return float4(col, cover);
}

/// How much of a glyph a dissolve or burn reveal shows at `q` and how hot its front is there (cover, heat), `k` the
/// reveal's progress 0..1: a noise threshold sweeps through the glyph and the pixels just past it glow.
public float2 richDissolve(float2 q, float idx, float k)
{
    float n = richNoise(q * 0.22 + idx * 5.3) * 0.6 + richNoise(q * 0.6 - idx * 2.1) * 0.4;
    float t = k * 1.4 - 0.2;
    return float2(smoothstep(n - 0.05, n + 0.05, t), 1.0 - smoothstep(0.0, 0.3, t - n));
}

/// A burning front's colour at `heat` (1 the front itself, 0 cooled to the ink).
public float3 richEmber(float heat) { return lerp(float3(0.9, 0.18, 0.02), float3(1.0, 0.78, 0.25), heat * heat); }

public const float RichJellyFall = 0.1;

/// Jelly's squash and stretch (x, y scale) `t` seconds after a glyph lands: flat and wide, then a damped wobble.
/// It falls for RichJellyFall seconds before that.
public float2 richJelly(float t)
{
    float w = cos(t * 21.0) * exp(-t * 6.5) * 0.42 * step(0.0, t);
    return float2(1.0 + w, 1.0 - w);
}

/// A soft on/off at `freq`: on about three fifths of the time.
public float richBlink(float freq, float time) { return smoothstep(-0.12, 0.12, sin(time * freq * 2.0) + 0.3); }
