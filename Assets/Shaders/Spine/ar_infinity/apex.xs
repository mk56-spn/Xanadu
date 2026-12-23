module ar_infinity.apex;
using ar_infinity.shapes;

// A showcase skin built around what procedural XSlang shaders can do: smoked-obsidian circles with iridescent prismatic rims,
// sliders that erode away with a molten noise dissolve when they end (while ar_infinity/apex_particles sheds real gravity-driven
// embers from those exact curve points that bounce off the circles below), and an orbiting prism reticle cursor.
//
// ar_infinity/map calls these for its parts when Map.skin is Apex. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.34;
public const float MostGrown = 1.56;
public const float FollowSize = 2.22;

const float RimShare = 0.072;
const float TrackShare = 0.90;
const float TrackBorderShare = 0.060;

const float3 White = float3(1, 1, 1);
const float3 MoltenHot = float3(1.0, 0.94, 0.72);
const float3 MoltenGold = float3(1.0, 0.52, 0.14);
const float3 PrismCyan = float3(0.18, 0.95, 1.0);
const float3 PrismPink = float3(1.0, 0.24, 0.76);
const float3 Obsidian = float3(0.036, 0.032, 0.056);
const float3 Void = float3(0.010, 0.009, 0.020);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Smooth cosine palette for iridescent prism accents.
public float3 prism(float t)
{
    return 0.55 + 0.45 * cos(6.2831853 * (t + float3(0.0, 0.33, 0.67)));
}

float hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

/// Smooth 2D value noise for molten dissolve edges.
float noise2(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    float a = hash21(i), b = hash21(i + float2(1, 0));
    float c = hash21(i + float2(0, 1)), d = hash21(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

/// Two-octave organic noise used to erode dissolving sliders and circles.
public float dissolveNoise(float2 p)
{
    return 0.65 * noise2(p * 0.055) + 0.35 * noise2(p * 0.13 + float2(17.3, 9.1));
}

/// Approach circles cycle through iridescent cyan, molten amber, magenta and deep violet.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.24, 0.94, 1.0);
    if (pick == 1) return float3(1.0, 0.62, 0.22);
    if (pick == 2) return float3(0.96, 0.32, 0.78);
    return float3(0.42, 0.34, 0.88);
}

float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// A circle that waits: smoked obsidian glass with a subtle iridescent angular rim sheen and a crisp white reading ring.
public float4 circle(float2 d, float3 accent, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * RimShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    float angle = atan2(d.y, d.x) / 6.2831853;
    float3 sheen = prism(angle + 0.25 * at);

    float lift = saturate(0.5 - 0.5 * d.y / max(inside, 1));
    float3 core = lerp(Obsidian, accent * 0.22 + sheen * 0.08 + Obsidian * 0.70, 0.65 * lift + 0.22);
    core = lerp(core, Void, 0.40 * smoothstep(0.66, 0.99, at));
    // Crisp thin white inner guide ring so numbers always stay ultra-readable.
    core = lerp(core, lerp(White, sheen, 0.22), 0.72 * ring(r, inside, 2.8 * circleScale()));
    core = lerp(core, Void, 0.74 * shade * (1 - number));
    core = lerp(core, White, number);

    float3 rim = lerp(accent, sheen, 0.55);
    rim = lerp(rim, White, 0.28);
    float4 body = paint(lerp(core, rim, ring(r, radius, border)), disc(r, radius));
    if (!backing) return body;
    float halo = 0.42 * smoothstep(radius + 8 * circleScale(), radius - 1, r) * (1 - disc(r, radius));
    return body + light(rim, halo * 0.52);
}

/// The same circle `since` seconds after its hit: chromatic shockwave ring + molten noise breakup flash.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * RimShare * lerp(1, 0.45, share);
    float fade = left * left;
    float flash = saturate(1 - since / 0.11);

    float4 c = 0;
    if (backing) {
        // Subtle chromatic dissolve burst inside the hit circle.
        float n = dissolveNoise(d + float2(31.7, 11.4));
        float keep = smoothstep(share - 0.12, share + 0.06, n);
        float edge = smoothstep(0.18, 0.0, abs(n - share));
        c = paint(lerp(Obsidian, MoltenHot, edge), 0.55 * keep * disc(r, radius) * left);
    }
    c = over(paint(White, number * saturate(1 - since / 0.07) * 0.92), c);
    // Chromatic split ring: cyan slightly inside, magenta slightly outside.
    float split = 4.0 * circleScale() * share;
    c += light(PrismCyan, 0.55 * ring(r, expanded - split, border) * fade);
    c += light(PrismPink, 0.55 * ring(r, expanded + split, border) * fade);
    c = over(paint(lerp(White, MoltenGold, share * 0.55), ring(r, expanded, border * 0.72) * fade), c);
    float glow = saturate(1 - abs(r - expanded) / (0.30 * radius));
    return c + light(lerp(accent, MoltenHot, flash), 0.45 * glow * glow * left);
}

/// A slider's body that dissolves into glowing molten embers after `o.end` (`dissolve` goes 0 -> 1).
public float4 body(float r, float3 accent, float2 p, float dissolve)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float edge = saturate(r / max(inside, 1));
    float3 irid = prism(0.0012 * (p.x + p.y));
    float3 track = lerp(float3(0.042, 0.036, 0.064), float3(0.020, 0.018, 0.034), edge * edge);
    float4 fill = paint(track, 0.88);
    float4 rim = paint(lerp(lerp(accent, irid, 0.45), White, 0.30), 0.96);
    float4 base = lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
    if (dissolve <= 0.001) return base;

    // Procedural molten noise dissolve! As `dissolve` rises from 0 to 1, chunks burn away leaving a white-hot amber rim.
    float n = dissolveNoise(p);
    float thresh = dissolve * 1.18 - 0.06;
    float keep = smoothstep(thresh - 0.04, thresh + 0.05, n);
    float ember = smoothstep(0.14, 0.0, abs(n - thresh)) * saturate(1 - dissolve * 0.45);
    float3 burn = lerp(MoltenGold, MoltenHot, smoothstep(0.05, 0.0, abs(n - thresh)));
    return base * keep + light(burn, ember * 1.35 * disc(r, half_));
}

/// Where a slider's ball turns back: hot white chevron with an amber-gold glow halo.
public float4 turnBack(float2 q)
{
    float s = circleScale();
    float arrow = chevron(q, float2(13, 20) * s, 4.2 * s);
    float halo = chevron(q, float2(13, 20) * s, 7.8 * s);
    return over(paint(White, arrow), light(MoltenGold, 0.65 * halo));
}

/// A slider's ball: glowing molten-core orb inside an iridescent follow ring.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.15), gone = saturate(1 - after / 0.15);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.22) * gone);
    float angle = atan2(d.y, d.x) / 6.2831853;
    float3 irid = prism(angle);
    float4 follow = over(
        paint(lerp(irid, White, 0.35), ring(r, big, 3.8 * s) * show * 0.92),
        light(accent, 0.07 * disc(r, big) * show)
    );

    float size = 0.78 * radius;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(MoltenGold, Obsidian, saturate(r / max(size * 0.85, 1)));
        core = lerp(core, White, chevron(q, float2(6.5, 13.5) * s, 3.6 * s));
        orb = paint(lerp(core, White, ring(r, size, 5.2 * s)), disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// A prismatic vortex spinner with molten-gold closing ring and delicate radial ticks.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Void, 0.70 * disc(r, SpinnerRadius));
    float angle = atan2(d.y, d.x) - turn;
    float3 irid = prism(angle / 6.2831853);
    float spiral = 0.5 + 0.5 * cos(angle * 6 + r * 0.025);
    c += light(irid, 0.20 * spiral * disc(r, SpinnerRadius) * saturate(1 - r / SpinnerRadius));
    float round = angle / 6.2831853;
    float tick = abs(frac(round * 24) - 0.5) * 6.2831853 / 24 * r;
    c = over(paint(White, 0.52 * saturate(2.0 - tick) * ring(r, 0.94 * SpinnerRadius, 16)), c);
    c = over(paint(lerp(irid, White, 0.35), 0.94 * ring(r, SpinnerRadius, 5)), c);
    if (started) {
        float close = lerp(38, SpinnerRadius - 4, left);
        c = over(paint(lerp(MoltenGold, MoltenHot, 0.35), 0.96 * ring(r, close, 5.5)), c);
    }
    c = over(paint(White, 0.95 * ring(r, 32, 4)), c);
    return over(paint(MoltenHot, 0.96 * disc(r, 7)), c);
}

/// An iridescent pinpoint reticle cursor with a warm molten-gold / cyan additive trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), glow = saturate(1 - (r - radius) / (1.25 * radius));
    float3 irid = prism(atan2(d.y, d.x) / 6.2831853);
    float3 c = lerp(below, lerp(MoltenGold, PrismCyan, 0.45), 0.80 * trail);
    c += lerp(MoltenGold, PrismCyan, 0.5) * (0.30 * glow * glow);
    c = lerp(c, Void, 0.62 * saturate(1 - (r - radius - 1) / 6));
    c = lerp(c, lerp(irid, White, 0.35), ring(r, radius, 3.0));
    return lerp(c, White, disc(r, radius * 0.45));
}

/// Deep obsidian background with a very subtle dark aurora vignette.
public float3 background(float2 p)
{
    float2 q = (p - float2(960, 540)) / float2(960, 540);
    float v = saturate(dot(q, q));
    float3 aurora = prism(0.0004 * p.x + 0.0002 * p.y + 0.15);
    float3 base = lerp(float3(0.028, 0.024, 0.044), float3(0.009, 0.008, 0.016), v * 0.88);
    return base + aurora * (0.028 * (1 - 0.65 * v));
}
