module ar_infinity.cyber;
using ar_infinity.shapes;

// A pure-shader neon wireframe skin: abyssal indigo-black circles inside glowing double-ring combo rims with subtle scanlines,
// smoked-glass slider tracks edged in neon, a holographic radar spinner, and a sharp cyan reticle cursor.
//
// ar_infinity/map calls these for its parts when Map.skin is Cyber. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.36;
public const float MostGrown = 1.62;
public const float FollowSize = 2.25;

const float RimShare = 0.068;
const float TrackShare = 0.90;
const float TrackBorderShare = 0.058;

const float3 White = float3(1, 1, 1);
const float3 NeonCyan = float3(0.18, 0.95, 1.0);
const float3 NeonPink = float3(1.0, 0.24, 0.68);
const float3 Indigo = float3(0.028, 0.026, 0.062);
const float3 Void = float3(0.009, 0.008, 0.022);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Vivid synthwave approach circles stepped across cyan, magenta, violet and dim indigo.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.18, 0.95, 1.0);
    if (pick == 1) return float3(1.0, 0.28, 0.70);
    if (pick == 2) return float3(0.62, 0.40, 1.0);
    return float3(0.18, 0.16, 0.36);
}

float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// A circle that waits: smoked indigo core with subtle horizontal scanlines, a delicate inner wireframe ring, and a glowing neon border.
public float4 circle(float2 d, float3 accent, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * RimShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    float scan = 0.5 + 0.5 * sin(d.y * 0.65);
    float3 core = lerp(Indigo, accent * 0.20 + Indigo * 0.80, 0.48 * (1 - at * 0.5));
    core += accent * (0.045 * scan * (1 - at * at));
    // Thin inner holographic ring.
    core = lerp(core, lerp(accent, White, 0.35), 0.55 * ring(r, inside * 0.86, 2.0 * circleScale()));
    core = lerp(core, Void, 0.72 * shade * (1 - number));
    core = lerp(core, lerp(White, accent, 0.18), number);

    float3 rim = lerp(accent, White, 0.42);
    float4 body = paint(lerp(core, rim, ring(r, radius, border)), disc(r, radius));
    if (!backing) return body;
    float bloom = 0.45 * smoothstep(radius + 9 * circleScale(), radius - 1, r) * (1 - disc(r, radius));
    return body + light(accent, bloom * 0.65);
}

/// The same circle `since` seconds after its hit: expanding dual shockwave rings with crisp additive neon bloom.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * RimShare * lerp(1, 0.45, share);
    float innerWave = radius * lerp(0.85, 1.32, easing(share));
    float fade = left * left;
    float flash = saturate(1 - since / 0.09);

    float4 c = backing ? paint(lerp(Indigo, accent, 0.5 * flash), 0.32 * flash * flash * disc(r, expanded)) : 0;
    c = over(paint(White, number * saturate(1 - since / 0.07) * 0.9), c);
    c = over(paint(lerp(accent, White, 0.45 * flash), ring(r, expanded, border) * fade), c);
    c += light(accent, 0.75 * ring(r, innerWave, 2.5 * circleScale()) * fade);
    float glow = saturate(1 - abs(r - expanded) / (0.34 * radius));
    return c + light(accent, 0.48 * glow * glow * left);
}

/// A slider's body: smoked-indigo translucent track with a crisp glowing neon border and a subtle centre spine.
public float4 body(float r, float3 accent)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float3 track = lerp(float3(0.032, 0.028, 0.068), float3(0.018, 0.016, 0.042), saturate(r / max(inside, 1)));
    track += accent * (0.14 * saturate(1 - r / max(radius * 0.14, 1)));
    float4 fill = paint(track, 0.86);
    float4 rim = paint(lerp(accent, White, 0.32), 0.96);
    return lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
}

/// Where a slider's ball turns back: neon-lit white chevron.
public float4 turnBack(float2 q, float3 accent)
{
    float s = circleScale();
    float arrow = chevron(q, float2(13, 20) * s, 4.2 * s);
    float halo = chevron(q, float2(13, 20) * s, 7.6 * s);
    return over(paint(White, arrow), light(accent, 0.65 * halo));
}

/// A slider's ball: glowing plasma orb inside a segmented neon follow ring.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.15), gone = saturate(1 - after / 0.15);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.22) * gone);
    float seg = smoothstep(0.18, 0.32, abs(frac(atan2(d.y, d.x) / 6.2831853 * 6) - 0.5));
    float4 follow = over(
        paint(lerp(accent, White, 0.38), ring(r, big, 4.0 * s) * (0.45 + 0.55 * seg) * show),
        light(accent, 0.08 * disc(r, big) * show)
    );

    float size = 0.78 * radius;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(Indigo, accent * 0.42, saturate(1 - r / max(size, 1)));
        core = lerp(core, White, chevron(q, float2(6.5, 13.5) * s, 3.6 * s));
        orb = paint(lerp(core, lerp(accent, White, 0.5), ring(r, size, 5.4 * s)), disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// A holographic radar spinner with concentric rings, sweeping highlight and glowing closing ring.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Void, 0.70 * disc(r, SpinnerRadius));
    float angle = atan2(d.y, d.x) - turn;
    float sweep = pow(saturate(0.5 + 0.5 * cos(angle)), 6);
    c += light(NeonCyan, 0.22 * sweep * disc(r, SpinnerRadius));
    c = over(paint(NeonCyan, 0.26 * ring(r, 0.33 * SpinnerRadius, 2.5)), c);
    c = over(paint(NeonCyan, 0.32 * ring(r, 0.66 * SpinnerRadius, 2.5)), c);
    float round = angle / 6.2831853;
    float tick = abs(frac(round * 24) - 0.5) * 6.2831853 / 24 * r;
    c = over(paint(NeonPink, 0.6 * saturate(2.0 - tick) * ring(r, 0.94 * SpinnerRadius, 18)), c);
    c = over(paint(NeonCyan, 0.94 * ring(r, SpinnerRadius, 5)), c);
    if (started) {
        float close = lerp(38, SpinnerRadius - 4, left);
        c = over(paint(NeonPink, 0.96 * ring(r, close, 5.5)), c);
    }
    c = over(paint(White, 0.95 * ring(r, 32, 4)), c);
    return over(paint(NeonCyan, 0.95 * disc(r, 7)), c);
}

/// A neon cyan/magenta reticle cursor with crisp cross-ticks and electric trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), glow = saturate(1 - (r - radius) / (1.2 * radius));
    float3 c = lerp(below, lerp(NeonCyan, NeonPink, 0.35), 0.78 * trail);
    c += NeonCyan * (0.30 * glow * glow);
    float cross = saturate(2.2 - min(abs(d.x), abs(d.y))) * saturate(r - radius * 0.45) * saturate(radius * 1.15 - r);
    c = lerp(c, Void, 0.6 * saturate(1 - (r - radius - 1) / 6));
    c = lerp(c, NeonPink, ring(r, radius, 2.8));
    c = lerp(c, NeonCyan, cross * 0.85);
    return lerp(c, White, disc(r, 0.28 * radius));
}

/// Deep midnight indigo background with a faint synthwave grid so gameplay always stays high-contrast.
public float3 background(float2 p)
{
    float2 q = (p - float2(960, 540)) / float2(960, 540);
    float v = saturate(dot(q, q));
    float2 cell = abs(frac(p / 96.0) - 0.5) * 96.0;
    float grid = saturate(1.2 - min(cell.x, cell.y));
    float3 base = lerp(float3(0.032, 0.024, 0.068), float3(0.008, 0.006, 0.022), v * 0.85);
    return base + NeonCyan * (0.022 * grid * (1 - 0.55 * v));
}
