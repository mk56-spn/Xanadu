module ar_infinity.frost;
using ar_infinity.shapes;

// A frosted-glass skin showcasing a real multi-pass 4-tap Kawase blur in draw.xs: circles drawn over other circles literally blur
// everything underneath them like thick optical glass, framed by a crisp crystalline rim and specular catchlight.
//
// ar_infinity/map calls these for its parts when Map.skin is Frost. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.30;
public const float MostGrown = 1.46;
public const float FollowSize = 2.15;

const float RimShare = 0.068;
const float TrackShare = 0.90;
const float TrackBorderShare = 0.056;

const float3 White = float3(1, 1, 1);
const float3 FrostBlue = float3(0.76, 0.92, 1.0);
const float3 DeepFrost = float3(0.10, 0.16, 0.24);
const float3 Abyss = float3(0.015, 0.022, 0.036);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Approach circles stay cool and airy across white, ice blue, slate and deep mist.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.96, 0.99, 1.0);
    if (pick == 1) return float3(0.68, 0.88, 1.0);
    if (pick == 2) return float3(0.38, 0.52, 0.68);
    return float3(0.16, 0.22, 0.32);
}

float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// A frosted-glass circle waiting to be hit: translucent tint (so the Kawase blur underneath shows right through!) with a crisp crystal rim.
public float4 circle(float2 d, float3 accent, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * RimShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    float2 n = d / max(inside, 1);
    float gloss = smoothstep(0.55, 0.0, length(n - float2(-0.34, -0.40))) * 0.28;
    float3 tint = lerp(DeepFrost, lerp(FrostBlue, accent, 0.30), 0.32 + 0.24 * at * at);
    // Keep alpha translucent inside (~0.42) so Kawase-blurred circles beneath shine right through the glass!
    float alpha = lerp(0.42, 0.62, at * at) + gloss * 0.4;
    float3 bodyCol = lerp(tint, White, gloss * 0.75);
    float4 inner = paint(bodyCol, saturate(alpha) * disc(r, inside));

    float rim = ring(r, radius, border);
    float3 rimCol = lerp(FrostBlue, White, saturate(0.6 - 0.4 * n.y));
    float4 result = over(paint(rimCol, 0.96 * rim), inner);
    // Crisp combo number on top of the glass.
    result = over(paint(Abyss, 0.62 * shade * (1 - number) * disc(r, inside)), result);
    result = over(paint(White, number), result);
    if (!backing) return result;
    float halo = 0.26 * smoothstep(radius + 7 * circleScale(), radius - 0.5, r) * (1 - disc(r, radius));
    return over(result, paint(Abyss, halo));
}

/// The same circle `since` seconds after its hit: expands smoothly like a shimmering ice ring clearing out.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * RimShare * lerp(1, 0.5, share);
    float fade = left * left;
    float flash = saturate(1 - since / 0.09);
    float4 c = backing ? paint(lerp(FrostBlue, White, 0.5 * flash), 0.28 * flash * flash * disc(r, expanded)) : 0;
    c = over(paint(White, number * saturate(1 - since / 0.07) * 0.9), c);
    c = over(paint(lerp(White, FrostBlue, share * 0.5), ring(r, expanded, border) * fade), c);
    float glow = saturate(1 - abs(r - expanded) / (0.28 * radius));
    return c + light(lerp(FrostBlue, accent, 0.2), 0.30 * glow * glow * left * flash);
}

/// Translucent frosted slider track in a crisp crystal border.
public float4 body(float r)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float edge = saturate(r / max(inside, 1));
    float3 track = lerp(float3(0.08, 0.12, 0.19), float3(0.04, 0.07, 0.12), edge * edge);
    // Semi-transparent so lower objects blur softly behind slider bodies too.
    float4 fill = paint(track, 0.58);
    float4 rim = paint(lerp(FrostBlue, White, 0.68), 0.92);
    return lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
}

/// Clean white reverse arrow with subtle cool shadow.
public float4 turnBack(float2 q)
{
    float s = circleScale();
    float arrow = chevron(q, float2(12, 20) * s, 4.4 * s);
    float back = chevron(q, float2(12, 20) * s, 7.2 * s);
    return over(paint(White, arrow), paint(Abyss, 0.52 * back));
}

/// Frosted crystal slider ball inside a luminous ice follow circle.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.15), gone = saturate(1 - after / 0.15);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.22) * gone);
    float4 follow = over(
        paint(lerp(FrostBlue, White, 0.55), ring(r, big, 3.6 * s) * show * 0.90),
        paint(FrostBlue, 0.08 * disc(r, big) * show)
    );

    float size = 0.78 * radius;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(DeepFrost, lerp(FrostBlue, accent, 0.25), 0.42 * saturate(0.5 - 0.5 * d.y / max(size, 1)));
        core = lerp(core, White, chevron(q, float2(6.5, 13.5) * s, 3.5 * s));
        orb = paint(lerp(core, White, ring(r, size, 5.4 * s)), disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// Minimalist frosted glass spinner with soft concentric rings and ice-white closing ring.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Abyss, 0.58 * disc(r, SpinnerRadius));
    float angle = atan2(d.y, d.x) - turn;
    float round = angle / 6.2831853;
    float tick = abs(frac(round * 20) - 0.5) * 6.2831853 / 20 * r;
    c = over(paint(FrostBlue, 0.48 * saturate(2.0 - tick) * ring(r, 0.94 * SpinnerRadius, 16)), c);
    c = over(paint(White, 0.90 * ring(r, SpinnerRadius, 4.8)), c);
    if (started) {
        float close = lerp(36, SpinnerRadius - 4, left);
        c = over(paint(FrostBlue, 0.94 * ring(r, close, 5.2)), c);
    }
    c = over(paint(White, 0.94 * ring(r, 32, 4.2)), c);
    return over(paint(White, 0.96 * disc(r, 7)), c);
}

/// Crystalline white cursor with a soft frosted halo and cool glassy trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), glow = saturate(1 - (r - radius) / (1.15 * radius));
    float3 c = lerp(below, FrostBlue, 0.72 * trail);
    c += FrostBlue * (0.24 * glow * glow);
    c = lerp(c, Abyss, 0.52 * saturate(1 - (r - radius - 1) / 5.5));
    c = lerp(c, White, disc(r, radius + 1.0));
    return lerp(c, lerp(FrostBlue, White, 0.65), disc(r, radius * 0.62));
}

/// Deep arctic midnight vignette so translucent frosted circles pop crisply.
public float3 background(float2 p)
{
    float2 q = (p - float2(960, 540)) / float2(960, 540);
    float v = saturate(dot(q, q));
    return lerp(float3(0.042, 0.062, 0.095), float3(0.012, 0.018, 0.032), v * 0.85);
}

/// Helper used by draw.xs during the Kawase frosted-glass composite pass: how much of the active top circle covers pixel `d`.
public float glassMask(float2 d)
{
    return disc(length(d), circleRadius());
}
