module ar_infinity.whitecat;
using ar_infinity.shapes;

// A sleek modern skin after WhiteCat / CK esports osu! skins, drawn as shapes: obsidian-matte circles with subtle combo-tinted cores
// inside a razor-sharp thin white border, near-black slider tracks, a refined white-and-gold cursor, and crisp minimal hit pops.
//
// ar_infinity/map calls these for its parts when Map.skin is WhiteCat. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.26;       // ultra-snappy modern clear
public const float MostGrown = 1.42;
public const float FollowSize = 2.08;

const float RimShare = 0.064;            // sleek thin modern hitcircleoverlay
const float TrackShare = 0.89;
const float TrackBorderShare = 0.052;    // razor-clean thin slider border

const float3 White = float3(1, 1, 1);
const float3 Gold = float3(1.0, 0.84, 0.42);
const float3 WarmSilver = float3(0.92, 0.90, 0.86);
const float3 Obsidian = float3(0.052, 0.052, 0.058);
const float3 Ink = float3(0.014, 0.014, 0.018);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Muted high-contrast approach circles in warm white, champagne gold, cool slate and charcoal for clean AR-infinity layering.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.98, 0.96, 0.92);
    if (pick == 1) return float3(0.96, 0.80, 0.44);
    if (pick == 2) return float3(0.50, 0.50, 0.54);
    return float3(0.16, 0.16, 0.19);
}

float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// A circle that waits: deep matte obsidian tinted crisply by its combo colour, framed by a razor-sharp thin white rim.
public float4 circle(float2 d, float3 accent, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * RimShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    float lift = saturate(0.5 - 0.5 * d.y / max(inside, 1));
    // Rich CK-style matte interior: darker center so numbers pop, subtle coloured rim sheen inside the white ring.
    float3 core = lerp(Obsidian, accent * 0.28 + Obsidian * 0.72, 0.65);
    core = lerp(core * 0.85, core * 1.25 + accent * 0.08, lift * (1 - 0.6 * at * at));
    core = lerp(core, accent * 0.78, 0.34 * smoothstep(0.65, 0.99, at));
    core = lerp(core, Ink, 0.70 * shade * (1 - number));
    core = lerp(core, White, number);

    float4 body = paint(lerp(core, WarmSilver, ring(r, radius, border)), disc(r, radius));
    if (!backing) return body;
    float halo = 0.40 * smoothstep(radius + 5.5 * circleScale(), radius - 0.5, r) * (1 - disc(r, radius));
    return over(body, paint(Ink, halo));
}

/// The same circle `since` seconds after its hit: tight ring expansion with a delicate combo-tinted shockwave.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * RimShare * lerp(1, 0.50, share);
    float fade = left * left;
    float flash = saturate(1 - since / 0.08);

    float4 c = 0;
    if (backing) {
        c = paint(lerp(Obsidian, accent, 0.45 * flash), 0.36 * flash * flash * disc(r, expanded));
    }
    c = over(paint(White, number * saturate(1 - since / 0.065) * 0.92), c);
    c = over(paint(lerp(White, Gold, share * 0.3), ring(r, expanded, border) * fade), c);
    float glow = saturate(1 - abs(r - expanded) / (0.24 * radius));
    return c + light(lerp(White, accent, 0.5), 0.28 * glow * glow * left * flash);
}

/// A slider's body: near-black matte track with a clean thin white-silver border.
public float4 body(float r)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float edge = saturate(r / max(inside, 1));
    float3 track = lerp(float3(0.048, 0.048, 0.054), float3(0.026, 0.026, 0.030), edge * edge);
    float4 fill = paint(track, 0.88);
    float4 rim = paint(WarmSilver, 0.94);
    return lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
}

/// Where a slider's ball turns back: sharp white chevron with a compact dark outline.
public float4 turnBack(float2 q)
{
    float s = circleScale();
    float arrow = chevron(q, float2(12, 19) * s, 4.0 * s);
    float back = chevron(q, float2(12, 19) * s, 6.8 * s);
    return over(paint(White, arrow), paint(Ink, 0.58 * back));
}

/// A slider's ball: sleek dark orb in a thin white rim with a gold directional chevron, framed by a razor-thin follow circle.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.14), gone = saturate(1 - after / 0.14);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.20) * gone);
    float4 follow = over(
        paint(WarmSilver, ring(r, big, 3.2 * s) * show * 0.90),
        paint(Gold, 0.045 * disc(r, big) * show)
    );

    float size = 0.76 * radius, rimWidth = 5.2 * s;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(Obsidian, accent * 0.22 + Obsidian, saturate(0.5 - 0.5 * d.y / max(size, 1)));
        core = lerp(core, Gold, chevron(q, float2(6.5, 13) * s, 3.4 * s));
        orb = paint(lerp(core, White, ring(r, size, rimWidth)), disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// A sleek dark esports spinner with fine radial ticks and a champagne-gold closing ring.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Ink, 0.68 * disc(r, SpinnerRadius));
    float round = (atan2(d.y, d.x) - turn) / 6.2831853;
    float tick = abs(frac(round * 32) - 0.5) * 6.2831853 / 32 * r;
    c = over(paint(WarmSilver, 0.45 * saturate(1.8 - tick) * ring(r, 0.94 * SpinnerRadius, 14)), c);
    c = over(paint(WarmSilver, 0.90 * ring(r, SpinnerRadius, 4.5)), c);
    if (started) {
        float close = lerp(36, SpinnerRadius - 4, left);
        c = over(paint(Gold, 0.95 * ring(r, close, 5)), c);
    }
    c = over(paint(White, 0.95 * ring(r, 32, 4)), c);
    return over(paint(Gold, 0.95 * disc(r, 7)), c);
}

/// WhiteCat-inspired crisp white cursor with a champagne-gold ring and smooth minimal trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d);
    float3 c = lerp(below, lerp(WarmSilver, Gold, 0.35), 0.72 * trail);
    c = lerp(c, Ink, 0.68 * saturate(1 - (r - radius - 1.5) / 5.5));
    c = lerp(c, Gold, disc(r, radius + 1.8));
    c = lerp(c, Ink, disc(r, radius - 1.6));
    return lerp(c, White, disc(r, radius - 3.6));
}

/// Ultra-clean deep obsidian vignette.
public float3 background(float2 p)
{
    float2 q = (p - float2(960, 540)) / float2(960, 540);
    float v = saturate(dot(q, q));
    return lerp(float3(0.030, 0.029, 0.034), float3(0.010, 0.010, 0.013), v * 0.85);
}
