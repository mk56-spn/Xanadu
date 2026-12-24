module engine.rich.effects;
using engine.rich.glyphs;
using engine.rich.sample;

// Built-in rich-text effects as ordinary public functions (Docs/xslang/reactive-ui.md §4 A3).
// Any module can add its own effect by exporting a public void function whose first two parameters are
// (inout Letter|Ink|Under, float amount) plus up to 6 float, uint or float4 parameters with defaults.

public const float RichRevealTime = 0.28;
public const float RichJellyFall = 0.1;
public const float RichJellyTime = 0.45;     // its fall and its wobble
/// How far a glow is seen from its letter, in ems.
public const float HaloReach = 0.34;

public float4 effectOver(float4 top, float4 under)
{
    float a = top.a + under.a * (1.0 - top.a);
    if (a <= 1e-5) return float4(0);
    return float4((top.rgb * top.a + under.rgb * under.a * (1.0 - top.a)) / a, a);
}

public float richOutBack(float k) { float m = k - 1.0; return 1.0 + 2.70158 * m * m * m + 1.70158 * m * m; }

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

public float2 richFireAt(float2 q, float idx, float t)
{
    float rise = t * 80.0;
    float n1 = richNoise(float2(q.x * 0.16 + idx * 3.7, (q.y + rise) * 0.05));
    float n2 = richNoise(float2(q.x * 0.11 - idx * 1.3, (q.y + rise * 1.3) * 0.09));
    float n3 = richNoise(float2(q.x * 0.35 + idx * 0.7, (q.y + rise * 1.8) * 0.2));
    float lift = saturate(-(q.y + 4.0) / 30.0);
    float sway = (n2 - 0.5) * 12.0 + (n3 - 0.5) * 3.0;
    return q + float2(sway * (0.3 + lift), 2.0 + (n1 * 0.75 + n3 * 0.25) * 16.0 * (0.4 + lift));
}

public float4 richFireColour(float f)
{
    float h = smoothstep(0.12, 0.62, f);
    float3 c = lerp(float3(0.62, 0.07, 0.02), float3(1.0, 0.38, 0.04), saturate(h * 1.8));
    c = lerp(c, float3(1.0, 0.78, 0.3), saturate(h * 2.5 - 1.5));
    return float4(c, smoothstep(0.0, 0.4, h) * 0.9);
}

public float3 richFireInk(float2 q, float idx, float t)
{
    float tt = saturate((q.y + 30.0) / 30.0);
    float flick = 0.9 + 0.1 * richNoise(float2(t * 9.0, idx * 1.7));
    return lerp(float3(1.0, 0.82, 0.38), float3(1.0, 0.99, 0.88), tt * tt) * flick;
}

public float richBevelHeight(float f, float th) { float x = saturate((f - th) / 0.26); return 1.0 - (1.0 - x) * (1.0 - x); }

public float3 richBevelNormal(float f0, float fx, float fy, float th, float step)
{
    float h = richBevelHeight(f0, th);
    float2 grad = float2(richBevelHeight(fx, th) - h, richBevelHeight(fy, th) - h) / step;
    return normalize(float3(-grad * 7.0, 1.0));
}

public float3 richChrome(float3 n, float2 q, float3 tint)
{
    float y = (q.y + 14.0) / 18.0 + n.y * 0.9;
    float3 c = y < 0.0 ? lerp(float3(0.96, 0.98, 1.0), float3(0.2, 0.38, 0.78), saturate(-y * 0.9))
                       : lerp(float3(0.16, 0.1, 0.08), float3(0.98, 0.8, 0.58), saturate(y * 0.8));
    c = lerp(c, float3(1.0, 1.0, 1.0), saturate(1.0 - abs(y) * 9.0) * step(y, 0.0) * 0.6);
    float sat = (max(tint.r, max(tint.g, tint.b)) - min(tint.r, min(tint.g, tint.b))) / max(max(tint.r, max(tint.g, tint.b)), 1e-3);
    c = lerp(c * tint, dot(c, float3(0.3, 0.59, 0.11)) * tint * 1.35, saturate(sat * 2.0));
    float spec = pow(saturate(dot(n, normalize(float3(-0.45, -0.6, 0.65)))), 40.0);
    return c * (0.7 + 0.3 * n.z) + spec * 0.9;
}

public float3 richEmboss(float3 n, float3 fill)
{
    float3 light = normalize(float3(-0.55, -0.7, 0.55));
    float lit = dot(n, light);
    float spec = pow(saturate(dot(reflect(-light, n), float3(0.0, 0.0, 1.0))), 18.0);
    return fill * (0.35 + 0.95 * saturate(lit)) + spec * 0.35;
}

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

public float4 richSpoiler(float2 l, float2 lo, float2 hi, float2 screen, bool start, bool end, float t)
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
        float2 p = (screen + float2(t * (5.0 + float(k) * 4.0), -t * (3.0 + float(k) * 2.0))) / cell;
        float2 i = floor(p);
        uint2 ci = uint2(int2(i)) + uint2(k * 7919u, 0u);
        float2 at = float2(richHash(ci.x, ci.y), richHash(ci.y + 31u, ci.x)) * 0.7 + 0.15;
        float twinkle = 0.5 + 0.5 * sin(t * (2.0 + 3.0 * richHash(ci.x + 5u, ci.y)) + richHash(ci.y, ci.x + 9u) * 6.28);
        dust = max(dust, saturate(1.0 - length((p - i - at) * cell) / 0.9) * twinkle * step(0.35, richHash(ci.x + 77u, ci.y)));
    }
    float3 col = lerp(float3(0.17, 0.15, 0.26), float3(0.82, 0.8, 0.95), dust * 0.85);
    return float4(col, cover);
}

public float2 richDissolve(float2 q, float idx, float k)
{
    float n = richNoise(q * 0.22 + idx * 5.3) * 0.6 + richNoise(q * 0.6 - idx * 2.1) * 0.4;
    float t = k * 1.4 - 0.2;
    return float2(smoothstep(n - 0.05, n + 0.05, t), 1.0 - smoothstep(0.0, 0.3, t - n));
}

public float3 richEmber(float heat) { return lerp(float3(0.9, 0.18, 0.02), float3(1.0, 0.78, 0.25), heat * heat); }

public float2 richJelly(float t)
{
    float w = cos(t * 21.0) * exp(-t * 6.5) * 0.42 * step(0.0, t);
    return float2(1.0 + w, 1.0 - w);
}

public float richBlink(float freq, float t) { return smoothstep(-0.12, 0.12, sin(t * freq * 2.0) + 0.3); }

// --- Letter motion effects ---

public void wave(inout Letter l, float amount, float amp = 4.0, float freq = 3.0)
{
    l.move.y += amount * amp * sin(time * freq * 2.0 + float(l.index) * 0.55);
}

public void shake(inout Letter l, float amount, float amp = 2.0)
{
    uint tick = uint(time * 24.0);
    l.move += amount * (float2(richHash(l.index, tick), richHash(l.index + 911u, tick)) - 0.5) * 2.0 * amp;
}

public void tornado(inout Letter l, float amount, float amp = 4.0, float freq = 3.0)
{
    float a = time * freq * 2.0 + float(l.index) * 0.6;
    l.move += amount * float2(cos(a), sin(a)) * amp;
}

public void pulse(inout Letter l, float amount, float freq = 3.0)
{
    l.stretch *= 1.0 + amount * 0.16 * (0.5 + 0.5 * sin(time * freq * 2.0));
}

public void swing(inout Letter l, float amount, float freq = 3.0)
{
    l.turn += amount * sin(time * freq * 1.5 + float(l.index) * 0.45) * 0.3;
}

public void bounce(inout Letter l, float amount, float amp = 4.0, float freq = 3.0)
{
    l.move.y -= amount * abs(sin(time * freq * 1.5 + float(l.index) * 0.35)) * amp * 1.8;
}

public void spin(inout Letter l, float amount, float freq = 3.0)
{
    float angle = time * freq * 1.2 + float(l.index) * 0.4;
    l.turn += amount * (angle - 6.2831853 * round(angle / 6.2831853)); // half a turn at most, or a small amount late in time is many
}

public void rotate(inout Letter l, float amount, float degrees = 0.0)
{
    l.turn += amount * degrees * 0.0174533;
}

public void skew(inout Letter l, float amount, float angle = 0.25)
{
    l.lean += amount * angle;
}

public void lift(inout Letter l, float amount, float height = 6.0)
{
    l.move.y -= amount * height;
}

public void kick(inout Letter l, float amount, float bpm = 120.0, float pop = 0.15, float hop = 10.0, float stagger = 0.04)
{
    float beat = time * bpm / 60.0 - float(l.index) * stagger;
    if (beat < 0.0) return;
    float strength = uint(floor(beat)) % 4u == 0u ? 1.5 : 1.0;
    float k = exp(-frac(beat) * 6.0) * strength * amount;
    l.stretch *= 1.0 + pop * k;
    l.move.y -= hop * k;
}

// --- Reveal effects (amount = 1 when starting to show, 0 once settled) ---

public void pop(inout Letter l, float amount)
{
    float k01 = 1.0 - saturate(amount);
    l.stretch *= richOutBack(k01);
    l.turn += amount * 0.6;
    l.alpha *= saturate(k01 * 3.0);
}

public void drop(inout Letter l, float amount)
{
    l.move.y -= amount * amount * l.size * 0.9;
    l.alpha *= saturate((1.0 - amount) * 3.0);
}

public void fade(inout Letter l, float amount)
{
    l.alpha *= 1.0 - saturate(amount);
}

public void type(inout Letter l, float amount) { }

public void jelly(inout Letter l, float amount)
{
    float t = (1.0 - saturate(amount)) * RichJellyTime;
    float fall = 1.0 - saturate(t / RichJellyFall);
    l.move.y -= fall * fall * l.size * 0.7;
    l.stretch *= richJelly(t - RichJellyFall);
    l.alpha *= saturate((1.0 - amount) * 3.0);
}

public void dissolve(inout Ink ink, float amount)
{
    float2 d = richDissolve(ink.q, float(ink.index), 1.0 - saturate(amount));
    ink.cover *= d.x;
}

public void burn(inout Ink ink, float amount)
{
    float2 d = richDissolve(ink.q, float(ink.index), 1.0 - saturate(amount));
    ink.colour.rgb = lerp(ink.colour.rgb, richEmber(d.y), saturate(d.y * 1.6));
    ink.cover *= d.x;
}

// --- Ink and Under effects ---

public void rainbow(inout Ink ink, float amount)
{
    float3 r = richHue(frac(float(ink.index) * 0.045 - time * 0.35)) * 0.8 + 0.25;
    ink.colour.rgb = lerp(ink.colour.rgb, r, amount);
}

public void shimmer(inout Ink ink, float amount)
{
    float sweep = frac(time * 0.45) * (ink.rectSize.x + 400.0) - 200.0;
    float x = ink.at.x + ink.local.x - ink.local.y * 0.5;
    ink.colour.rgb = lerp(ink.colour.rgb, float3(1.0), exp(-pow((x - sweep) / 26.0, 2.0)) * 0.85 * amount);
}

public void blink(inout Ink ink, float amount, float freq = 3.0)
{
    ink.cover *= lerp(1.0, richBlink(freq, time), amount);
}

public void glitch(inout Ink ink, float amount)
{
    ink.grow = max(ink.grow, float4(0.35, 0, 0.35, 0));
    if (ink.sizing) return;
    uint tick = uint(time * 14.0);
    float jolt = richHash(ink.index, tick) > 0.82 ? (richHash(ink.index + 7u, tick) - 0.5) * 10.0 : 0.0;
    float band = floor((ink.q.y + 60.0) / 7.0);
    float2 slip = float2((richHash(uint(band) + ink.index * 13u, tick) > 0.86 ? 6.0 : 0.0) + jolt, 0.0) * amount;
    float red = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, fieldInk(ink, -slip + float2(2.2 * amount, 0.0)));
    float green = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, fieldInk(ink, -slip));
    float blue = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, fieldInk(ink, -slip - float2(2.2 * amount, 0.0)));
    float cover = max(red, max(green, blue));
    ink.colour.rgb = cover > 0.0 ? ink.colour.rgb * float3(red, green, blue) / cover + float3(red - green, 0.0, blue - green) * 0.35 : ink.colour.rgb;
    ink.cover = cover;
}

public void hologram(inout Ink ink, float amount)
{
    ink.grow = max(ink.grow, float4(0.25, 0, 0.25, 0));
    if (ink.sizing) return;
    float y = ink.at.y + ink.local.y;
    uint tick = uint(time * 18.0);
    float row = floor(y / 5.0);
    float slip = richHash(uint(row) * 3u + 11u, tick) > 0.94 ? (richHash(uint(row), tick + 5u) - 0.5) * 14.0 : 0.0;
    float2 hq = float2(-slip, 0.0);
    float middle = field(ink, hq);
    float red = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, fieldInk(ink, hq + float2(2.0, 0.0)));
    float blue = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, fieldInk(ink, hq - float2(2.0, 0.0)));
    float body = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, middle);
    float cover = max(body, max(red, blue));
    float rim = body - smoothstep(0.56, 0.72, middle);
    float scan = 0.6 + 0.4 * (0.5 + 0.5 * sin(y * 2.0944));
    float rollAt = (frac(time * 0.35) * 1.4 - 0.2) * ink.rectSize.y;
    float roll = exp(-pow((y - rollAt) / 10.0, 2.0));
    float flicker = richHash(tick, 4099u) > 0.92 ? 0.6 : 1.0;
    float3 tint = ink.glow.a > 0.0 ? ink.glow.rgb : float3(0.3, 0.85, 1.0);
    ink.colour.rgb = lerp(ink.colour.rgb, tint * (0.7 + 0.6 * rim) + roll * 0.5 + float3(red - body, 0.0, blue - body) * 0.8, amount);
    ink.colour.a *= lerp(1.0, saturate((0.72 + 0.28 * rim) * scan * flicker + roll * 0.6), saturate(amount));
    ink.cover = lerp(ink.cover, cover, saturate(amount));
}

public void chrome(inout Ink ink, float amount, float4 tint = float4(1, 1, 1, 1))
{
    float step = max(ink.texel, 1.2);
    float here = field(ink, float2(0.0, 0.0));
    float right = field(ink, float2(step, 0.0));
    float down = field(ink, float2(0.0, step));
    float3 n = richBevelNormal(here, right, down, 0.5, step);
    ink.colour.rgb = lerp(ink.colour.rgb, richChrome(n, ink.q, tint.rgb), amount);
    ink.cover = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, here);
}

public void emboss(inout Ink ink, float amount, float4 tint = float4(0.4, 0.67, 0.8, 1))
{
    float step = max(ink.texel, 1.2);
    float here = field(ink, float2(0.0, 0.0));
    float right = field(ink, float2(step, 0.0));
    float down = field(ink, float2(0.0, step));
    float3 n = richBevelNormal(here, right, down, 0.5, step);
    ink.colour.rgb = lerp(ink.colour.rgb, richEmboss(n, tint.rgb), amount);
    ink.cover = smoothstep(0.5 - ink.edge, 0.5 + ink.edge, here);
}

public void inner(inout Ink ink, float amount, float4 tint = float4(0, 0, 0, 0.75), float x = 3.0, float y = 4.0)
{
    float lit = smoothstep(0.44, 0.6, field(ink, -float2(x, y) / ink.scale));
    ink.colour.rgb = lerp(ink.colour.rgb, tint.rgb, tint.a * (1.0 - lit) * amount);
}

public void fire(inout Under u, float amount)
{
    // The farthest richFireAt moves a flame, and the 10 units past a letter that its colour can be seen. Every pixel here costs.
    u.grow = max(u.grow, float4(0.49, 0.86, 0.49, 0.2));
    if (u.sizing) return;
    float f = field(u, richFireAt(u.q, float(u.index), time) - u.q);
    float4 flame = richFireColour(f);
    flame.a *= amount;
    u.colour = effectOver(flame, u.colour);
}

public void fire(inout Ink ink, float amount)
{
    ink.colour.rgb = lerp(ink.colour.rgb, richFireInk(ink.q, float(ink.index), time), amount);
}

public void neon(inout Under u, float amount, float4 tint = float4(1, 0.2, 0.8, 1))
{
    u.grow = max(u.grow, HaloReach);
    if (u.sizing) return;
    float lift = 0.75 + 0.25 * sin(time * 7.0 + float(u.index) * 0.3) * step(0.08, frac(time * 0.37 + float(u.index) * 0.013));
    float halo = pow(smoothstep(0.02, 0.5, field(u, float2(0.0, 0.0))), 2.2) * tint.a * lift * amount;
    u.colour = effectOver(float4(tint.rgb, halo), u.colour);
}

public void mark(inout Under u, float amount, float4 tint = float4(1, 0.86, 0.1, 0.55))
{
    bool first = (u.glyphFlags & GlyphSpanStart) != 0, last = (u.glyphFlags & GlyphSpanEnd) != 0;
    u.cell = true;
    u.grow = max(u.grow, float4(first ? 0.4 : 0, 0.15, last ? 0.4 : 0, 0.15));
    if (u.sizing) return;
    // Letters side by side share an edge and neither draws past it, or the marker is twice as dark there.
    if (!first && u.local.x < 0 || !last && u.local.x >= u.advance) return;
    float m = richMark(u.local, u.at.x + u.local.x, u.size, u.advance, first, last);
    u.colour = effectOver(float4(tint.rgb, tint.a * m * amount), u.colour);
}

public void karaoke(inout Ink ink, float amount, float4 colour = float4(1, 0.85, 0.3, 1), float sweep = 0.1)
{
    if (ink.age < 0.0) return;
    float t = saturate(ink.age / max(sweep, 1e-3));
    float front = t >= 1.0 ? 1e6 : t * ink.advance;
    float done = saturate(front - ink.local.x + 0.5);
    ink.colour = lerp(ink.colour, colour, done * amount);
    float glow = t < 1.0 ? exp(-pow((ink.local.x - front) / 5.0, 2.0)) * 0.9 * amount : 0.0;
    ink.colour.rgb = lerp(ink.colour.rgb, float3(1.0), glow);
}

public void extrude(inout Under u, float amount, float dx = 4.0, float dy = 10.0, float4 near = float4(0.45, 0.16, 0.55, 1), float4 far = float4(0.08, 0.03, 0.14, 1))
{
    u.grow = max(u.grow, max(float4(-dx, -dy, dx, dy), 0) / max(u.size, 1.0) + 0.05);
    if (u.sizing) return;
    float2 depth = float2(dx, dy);
    float4 solid = float4(0);
    uint steps = 14u;
    for (uint n = steps; n >= 1u; n--) {
        float f = float(n) / float(steps);
        float inside = smoothstep(0.5 - u.edge, 0.5 + u.edge, field(u, -depth * f / u.scale));
        float4 lc = lerp(near, far, f);
        solid = effectOver(float4(lc.rgb, lc.a * inside * amount), solid);
    }
    u.colour = effectOver(solid, u.colour);
}
