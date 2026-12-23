module ar_infinity.rafis;
using ar_infinity.shapes;

// A monochrome skin after the famous Rafis black-and-white osu! skins, drawn as shapes: matte charcoal-black circles under a crisp
// thick white ring, near-black slider tracks in a bright white border, a sleek white-rimmed slider ball in a thin white follow circle,
// and a fast, clean hit pop. Approach circles, spinner and cursor stay strictly black, silver and white for high-contrast reading.
//
// ar_infinity/map calls these for its parts when Map.skin is Rafis. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.28;       // snappy clear so stacked AR-infinity piles stay readable
public const float MostGrown = 1.48;     // how far its ring expands after a hit, of the circle's radius
public const float FollowSize = 2.1;

const float BorderShare = 0.085;         // crisp Rafis hitcircleoverlay thickness, of the circle's radius
const float InnerRimShare = 0.028;       // subtle dark bevel just inside the white ring
const float TrackShare = 0.90;           // a slider body's half width, slightly tucked inside a circle
const float TrackBorderShare = 0.062;    // crisp slider border, thinner than the circle's overlay

const float3 White = float3(1, 1, 1);
const float3 Silver = float3(0.84, 0.85, 0.88);
const float3 Slate = float3(0.24, 0.25, 0.28);
const float3 Charcoal = float3(0.065, 0.068, 0.075);
const float3 Ink = float3(0.018, 0.020, 0.024);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
/// From 0 to 1, quickly at first.
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Approach circles stay strictly monochrome, stepping across four tones by combo so stacked AR-infinity rings keep visual depth.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.96, 0.97, 0.99);
    if (pick == 1) return float3(0.62, 0.63, 0.66);
    if (pick == 2) return float3(0.32, 0.33, 0.36);
    return float3(0.11, 0.115, 0.125);
}

/// A chevron that points along x, `size` from its middle to its tip and arms.
float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// A circle that waits, `d` from its centre. `number` is how much of the pixel its number covers, and `shade` its number's shadow.
/// A slider head leaves out the faint outer drop shadow so it sits flush with its track.
public float4 circle(float2 d, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * BorderShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    // Subtle vertical studio lift across the charcoal core, darkening toward the inner rim like classic Rafis hitcircles.
    float lift = saturate(0.5 - 0.5 * d.y / max(inside, 1));
    float3 core = lerp(Charcoal, float3(0.115, 0.118, 0.128), lift * (1 - 0.65 * at * at));
    core = lerp(core, Ink, 0.45 * smoothstep(0.68, 0.99, at));
    core = lerp(core, float3(0.16, 0.165, 0.18), 0.35 * ring(r, inside, radius * InnerRimShare));
    core = lerp(core, Ink, 0.72 * shade * (1 - number));
    core = lerp(core, White, number);

    float rim = ring(r, radius, border);
    float3 c = lerp(core, White, rim);
    float4 body = paint(c, disc(r, radius));
    if (!backing) return body;
    float halo = 0.42 * smoothstep(radius + 6 * circleScale(), radius - 0.5, r) * (1 - disc(r, radius));
    return over(body, paint(Ink, halo));
}

/// The same circle `since` seconds after its hit: expands smoothly, flashes bright white briefly, and clears out fast.
public float4 hitCircle(float2 d, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * BorderShare * lerp(1, 0.58, share);
    float fade = left * left;

    // Brief white flash inside the circle right as it is tapped.
    float flash = saturate(1 - since / 0.09);
    float4 c = 0;
    if (backing) {
        c = paint(lerp(Charcoal, White, 0.55 * flash), 0.45 * flash * flash * disc(r, expanded));
    }
    float3 numCol = White;
    c = over(paint(numCol, number * saturate(1 - since / 0.07) * 0.9), c);
    // Crisp expanding white ring.
    c = over(paint(lerp(White, Silver, share * 0.35), ring(r, expanded, border) * fade), c);
    // Subtle monochrome glow burst right on impact.
    float glow = saturate(1 - abs(r - expanded) / (0.28 * radius));
    return c + light(White, 0.32 * glow * glow * left * flash);
}

/// A slider's body, `r` from its middle line: near-black translucent track with a crisp bright white border.
public float4 body(float r)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float edge = saturate(r / max(inside, 1));
    // Slight darkening toward the outer wall of the track keeps overlapping sliders legible.
    float3 track = lerp(float3(0.055, 0.058, 0.064), float3(0.032, 0.034, 0.038), edge * edge);
    float4 fill = paint(track, 0.86);
    float4 rim = paint(lerp(Silver, White, 0.82), 0.96);
    float bevel = ring(r, inside, radius * 0.022);
    fill.rgb = lerp(fill.rgb, Slate * 0.55 * fill.a, 0.38 * bevel);
    return lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
}

/// Where a slider's ball turns back, in a frame whose x goes back along it: crisp white chevron with a tight dark backing.
public float4 turnBack(float2 q)
{
    float s = circleScale();
    float arrow = chevron(q, float2(13, 21) * s, 4.6 * s);
    float back = chevron(q, float2(13, 21) * s, 7.6 * s);
    return over(paint(White, arrow), paint(Ink, 0.55 * back));
}

/// A slider's ball going along `way`, in a crisp thin white follow circle, `since` seconds after the slider's start and `after` its end.
public float4 ball(float2 d, float2 way, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.16), gone = saturate(1 - after / 0.16);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.22) * gone);
    float followAlpha = show * 0.9;
    float4 follow = over(
        paint(White, ring(r, big, 3.6 * s) * followAlpha),
        paint(White, 0.065 * disc(r, big) * followAlpha)
    );

    float size = 0.78 * radius, rimWidth = 6.2 * s;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(Charcoal, float3(0.14, 0.145, 0.16), saturate(0.5 - 0.5 * d.y / max(size, 1)));
        core = lerp(core, White, chevron(q, float2(6.5, 13.5) * s, 3.6 * s));
        float3 col = lerp(core, White, ring(r, size, rimWidth));
        orb = paint(col, disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// A minimalist monochrome spinner: dark translucent disc, crisp white rim, thin rotating crosshair ticks, and a white closing ring.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Ink, 0.62 * disc(r, SpinnerRadius));
    float2 q = float2(d.x * cos(turn) + d.y * sin(turn), d.y * cos(turn) - d.x * sin(turn));
    float cross = saturate(2.5 - min(abs(q.x), abs(q.y))) * saturate(r - 58) * saturate(0.86 * SpinnerRadius - r);
    float round = (atan2(d.y, d.x) - turn) / 6.2831853;
    float tick = abs(frac(round * 16) - 0.5) * 6.2831853 / 16 * r;
    c = over(paint(Silver, 0.36 * cross), c);
    c = over(paint(White, 0.55 * saturate(2.2 - tick) * ring(r, 0.94 * SpinnerRadius, 18)), c);
    c = over(paint(White, 0.92 * ring(r, SpinnerRadius, 5.5)), c);
    if (started) {
        float close = lerp(38, SpinnerRadius - 4, left);
        c = over(paint(White, 0.92 * ring(r, close, 5.5)), c);
    }
    c = over(paint(White, 0.95 * ring(r, 34, 4.5)), c);
    return over(paint(White, 0.92 * disc(r, 8)), c);
}

/// Autoplay's cursor over a colour, `d` from its middle: the iconic crisp Rafis white cursor with a dark outline and smooth white trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d);
    float3 c = lerp(below, float3(0.95, 0.96, 0.98), 0.78 * trail);
    // Thin crisp dark halo so the white cursor never disappears over white sliders or overlapping rings.
    c = lerp(c, Ink, 0.75 * saturate(1 - (r - radius - 1.5) / 6));
    c = lerp(c, float3(0.08, 0.08, 0.10), disc(r, radius + 2.2));
    return lerp(c, White, disc(r, radius - 0.8));
}

/// What is behind the map: deep matte near-black charcoal with a very subtle studio vignette so pure white rings pop effortlessly.
public float3 background(float2 p)
{
    float2 q = (p - float2(960, 540)) / float2(960, 540);
    float v = saturate(dot(q, q));
    return lerp(float3(0.036, 0.037, 0.042), float3(0.011, 0.012, 0.015), v * 0.82);
}
