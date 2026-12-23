module ar_infinity.cookiezi;
using ar_infinity.shapes;

// A clean, icy-blue and white skin after the classic Cookiezi / Seoul osu! skins, drawn as shapes: deep navy-charcoal circles tinted
// subtly toward their combo colour under a crisp white rim, smooth smoked-slate slider tracks, an electric cyan-white cursor and trail,
// and a fast, uncluttered hit animation.
//
// ar_infinity/map calls these for its parts when Map.skin is Cookiezi. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.30;       // clean, quick fade for reading dense streams and AR-infinity stacks
public const float MostGrown = 1.45;     // how far its ring grows after a hit, of the circle's radius
public const float FollowSize = 2.15;

const float RimShare = 0.072;            // crisp classic Seoul white ring
const float TrackShare = 0.90;           // slider body half width
const float TrackBorderShare = 0.056;    // thin silver-white slider border

const float3 White = float3(1, 1, 1);
const float3 Ice = float3(0.56, 0.88, 1.0);
const float3 DeepIce = float3(0.18, 0.56, 0.86);
const float3 Navy = float3(0.032, 0.048, 0.078);
const float3 Abyss = float3(0.012, 0.018, 0.032);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Approach circles stay in a cohesive cool blue-white palette stepped by combo so stacked AR-infinity rings stay readable.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.92, 0.97, 1.0);
    if (pick == 1) return float3(0.46, 0.80, 0.98);
    if (pick == 2) return float3(0.24, 0.44, 0.68);
    return float3(0.11, 0.17, 0.28);
}

float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// A circle that waits, `d` from its centre. `accent` softly tints the deep navy core so combos separate gently without loud colour.
public float4 circle(float2 d, float3 accent, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * RimShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    float lift = saturate(0.5 - 0.5 * d.y / max(inside, 1));
    float3 tinted = lerp(Navy, accent * 0.30 + Navy * 0.70, 0.52);
    float3 core = lerp(tinted * 0.72, tinted * 1.38 + float3(0.03, 0.05, 0.08), lift * (1 - 0.55 * at * at));
    // Soft inner ice glow just inside the white rim gives the signature translucent Cookiezi circle look.
    core = lerp(core, lerp(Ice, accent, 0.35), 0.18 * smoothstep(0.62, 0.98, at));
    core = lerp(core, Abyss, 0.68 * shade * (1 - number));
    core = lerp(core, White, number);

    float3 rim = lerp(float3(0.88, 0.95, 1.0), White, saturate(0.55 - 0.45 * d.y / max(radius, 1)));
    float4 body = paint(lerp(core, rim, ring(r, radius, border)), disc(r, radius));
    if (!backing) return body;
    float halo = 0.36 * smoothstep(radius + 6.5 * circleScale(), radius - 0.5, r) * (1 - disc(r, radius));
    return over(body, paint(Abyss, halo));
}

/// The same circle `since` seconds after its hit: the rim glides outward with an icy flash and clears smoothly.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * RimShare * lerp(1, 0.52, share);
    float fade = left * left;
    float flash = saturate(1 - since / 0.10);

    float4 c = 0;
    if (backing) {
        c = paint(lerp(Navy, Ice, 0.55 * flash), 0.40 * flash * flash * disc(r, expanded));
    }
    c = over(paint(White, number * saturate(1 - since / 0.075) * 0.9), c);
    c = over(paint(lerp(White, Ice, share * 0.55), ring(r, expanded, border) * fade), c);
    float glow = saturate(1 - abs(r - expanded) / (0.30 * radius));
    return c + light(lerp(Ice, accent, 0.25), 0.36 * glow * glow * left * flash);
}

/// A slider's body, `r` from its middle line: smoked midnight-blue translucent track in a crisp silver-white border.
public float4 body(float r)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float edge = saturate(r / max(inside, 1));
    float3 track = lerp(float3(0.042, 0.062, 0.098), float3(0.022, 0.032, 0.056), edge * edge);
    float4 fill = paint(track, 0.84);
    float4 rim = paint(float3(0.90, 0.95, 1.0), 0.95);
    float inner = ring(r, inside, radius * 0.025);
    fill.rgb = lerp(fill.rgb, DeepIce * 0.45 * fill.a, 0.35 * inner);
    return lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
}

/// Where a slider's ball turns back: clean white chevron with a soft dark navy backing.
public float4 turnBack(float2 q)
{
    float s = circleScale();
    float arrow = chevron(q, float2(12, 20) * s, 4.4 * s);
    float back = chevron(q, float2(12, 20) * s, 7.2 * s);
    return over(paint(White, arrow), paint(Abyss, 0.55 * back));
}

/// A slider's ball in an icy translucent follow ring.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.16), gone = saturate(1 - after / 0.16);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.22) * gone);
    float4 follow = over(
        paint(lerp(White, Ice, 0.45), ring(r, big, 3.8 * s) * show * 0.88),
        paint(Ice, 0.06 * disc(r, big) * show)
    );

    float size = 0.78 * radius, rimWidth = 5.8 * s;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(Navy, accent * 0.25 + DeepIce * 0.25, saturate(0.5 - 0.5 * d.y / max(size, 1)));
        core = lerp(core, White, chevron(q, float2(6.5, 13.5) * s, 3.5 * s));
        orb = paint(lerp(core, float3(0.92, 0.98, 1.0), ring(r, size, rimWidth)), disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// A minimalist midnight spinner with rotating cyan arcs and a crisp white closing ring.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Abyss, 0.66 * disc(r, SpinnerRadius));
    float angle = atan2(d.y, d.x) - turn;
    float arcs = smoothstep(0.35, 0.65, 0.5 + 0.5 * cos(angle * 4));
    c = over(paint(Ice, 0.24 * arcs * ring(r, 0.88 * SpinnerRadius, 12)), c);
    float round = angle / 6.2831853;
    float tick = abs(frac(round * 20) - 0.5) * 6.2831853 / 20 * r;
    c = over(paint(White, 0.5 * saturate(2.2 - tick) * ring(r, 0.95 * SpinnerRadius, 16)), c);
    c = over(paint(float3(0.88, 0.95, 1.0), 0.92 * ring(r, SpinnerRadius, 5)), c);
    if (started) {
        float close = lerp(38, SpinnerRadius - 4, left);
        c = over(paint(Ice, 0.94 * ring(r, close, 5.5)), c);
    }
    c = over(paint(White, 0.92 * ring(r, 34, 4.5)), c);
    return over(paint(White, 0.95 * disc(r, 8)), c);
}

/// The iconic icy cyan-white Cookiezi cursor with a smooth electric blue trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), glow = saturate(1 - (r - radius) / (1.15 * radius));
    float3 c = lerp(below, lerp(DeepIce, Ice, 0.72), 0.82 * trail);
    c += Ice * (0.28 * glow * glow);
    c = lerp(c, Abyss, 0.58 * saturate(1 - (r - radius - 1) / 6));
    c = lerp(c, Ice, disc(r, radius + 1.5));
    return lerp(c, White, disc(r, radius * 0.72));
}

/// Deep midnight navy vignette so crisp white rims and cyan glow read effortlessly.
public float3 background(float2 p)
{
    float2 q = (p - float2(960, 540)) / float2(960, 540);
    float v = saturate(dot(q, q));
    return lerp(float3(0.032, 0.044, 0.068), float3(0.010, 0.014, 0.024), v * 0.85);
}
