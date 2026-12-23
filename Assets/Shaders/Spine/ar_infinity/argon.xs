module ar_infinity.argon;
using ar_infinity.shapes;

// A skin after Argon, osu!lazer's own: its sizes, colours and hit animation, drawn as shapes. Dark circles in two bands of the combo's
// colour under a white ring, slider bodies nearly black in a coloured rim, a white-rimmed ball with an arrow, and a flash at each hit.
//
// ar_infinity/map calls these for its parts when Map.skin is Argon. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.5;        // seconds a hit circle takes to go; osu!lazer's 0.8 keeps too many over the pile
public const float MostGrown = 1.7;      // how far its flash reaches, of the circle's radius
public const float FollowSize = 2.4;

// The ring's width, that of the two bands in it, and the radii of the circles in each other.
float border() { return circleRadius() * (4.0 / 58); }
float band() { return circleRadius() * (10.0 / 58); }
float outer() { return circleRadius() * (50.0 / 58); }
float inner() { return circleRadius() * (40.0 / 58); }
float middle() { return circleRadius() * (30.0 / 58); }
const float Dark = 0.2;                  // of the combo's colour, where the skin is nearly black
const float3 White = float3(1, 1, 1);
const float3 Pink = float3(0.988, 0.380, 0.561);
const float3 DeepPink = float3(0.733, 0.102, 0.255);
const float3 Ice = float3(0.67, 1, 1);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
/// 0 at the top of a circle to 1 at its bottom.
float down(float y, float radius) { return saturate(0.5 + 0.5 * y / radius); }
/// What is left of 1 when something goes from 1 to 0, quickly at first.
float leaving(float seconds, float whole) { float left = saturate(1 - seconds / whole), two = left * left; return two * two * left; }
/// From 0 to 1, with a small swing past it.
float swing(float share) { share = saturate(share); return 1 + exp2(-10 * share) * sin((0.5 * share - 0.075) * 20.943951); }

/// A circle that waits, `d` from its centre. `number` is how much of the pixel its number covers. A slider's has no dark `backing`.
public float4 circle(float2 d, float3 accent, float number, bool backing)
{
    float r = length(d), rim = ring(r, circleRadius(), border());
    float3 c = accent * Dark;
    c = lerp(c, accent * lerp(1, 0.909, down(d.y, outer())), disc(r, outer()));
    c = lerp(c, accent * lerp(0.667, 0.625, down(d.y, inner())), disc(r, inner()));
    c = lerp(c, accent * Dark, disc(r, middle()));
    return paint(lerp(c, White, max(number, rim)), backing ? disc(r, circleRadius()) : max(disc(r, outer()), rim));
}

/// The same circle `since` seconds after its hit: the ring snaps in, the bands go white, and light spreads from the middle.
public float4 hitCircle(float2 d, float3 accent, float number, bool backing, float since)
{
    float r = length(d), fills = leaving(since, 0.15), later = max(since - 0.0125, 0);
    float spread = outer() * lerp(1, 0.8, swing(later / 0.4)), edge = lerp(circleRadius(), 0.8 * circleRadius() + 0.5 * border(), swing(since / 0.4));
    float4 c = backing ? paint(accent * Dark, fills * disc(r, circleRadius())) : 0;
    c = over(paint(lerp(accent, White, saturate(later / 0.08)), disc(r, spread) * saturate(1 - (later - 0.08) / 0.15)), c);
    c = over(paint(accent * 0.65, fills * disc(r, inner())), c);
    c = over(paint(accent * Dark, fills * disc(r, middle())), c);
    c = over(paint(White, number * saturate(1 - since / 0.075)), c);
    float turned = saturate(since / 0.8);
    c = over(paint(lerp(White, accent, turned), ring(r, edge, border()) * lerp(1, 0.5 * (1 - down(d.y, edge)), turned)), c);
    float glow = saturate(1 - (r / circleRadius() - 0.5) / 1.2), left = saturate(1 - since / HitTime);
    return (c + light(accent, glow * glow * (1 - fills))) * (left * left);
}

/// A slider's body, `r` from its middle line.
public float4 body(float r, float3 accent)
{
    return lerp(paint(accent * Dark, 0.98), paint(accent, 1), saturate(r - inner() + 0.5)) * disc(r, outer());
}

/// A chevron that points along x, `size` from its middle to its tip and arms.
float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// Where a slider's ball turns back, in a frame whose x goes back along it: a white pill with two arrows, and an edge at the end.
public float4 turnBack(float2 q, float3 accent)
{
    float s = circleScale();
    float2 out = max(abs(q) - float2(13 * s, 0), 0);
    float4 c = paint(White, saturate(13 * s + 0.5 - length(out)));
    c = over(paint(accent * Dark, max(chevron(q + float2(5 * s, 0), float2(3.2, 6) * s, 1.6 * s), chevron(q - float2(5 * s, 0), float2(3.2, 6) * s, 1.6 * s))), c);
    float r = length(q);
    return over(paint(White, ring(r, outer(), 0.6 * border()) * saturate((-q.x / max(r, 1) - 0.62) * 40)), c);
}

/// A slider's ball going along `way`, with the circle around it, `since` seconds after the slider's start and `after` its end.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float r = length(d), come = 1 - leaving(since, 0.2), big = lerp(1, FollowSize, (1 - leaving(since, 0.3)) * leaving(after, 0.3)), round = circleRadius() * big;
    float3 tint = accent * lerp(1, 0.667, down(d.y, round));
    float follow = max(ring(r, round, 0.7 * border() * big), 0.3 * disc(r, round)) * leaving(after, 0.15) * (1 - leaving(since, 0.3));
    float4 c = paint(accent * lerp(1, 0.667, down(d.y, outer())), disc(r, outer()));
    float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
    c = over(paint(White, max(ring(r, outer(), band()), chevron(q / max(come, 0.01), float2(6.5, 15) * circleScale(), 4 * circleScale()))), c);
    return over(c * (come * leaving(after, 0.1)), light(tint, follow));
}

/// A spinner: a dark disc that glows at its edge, with ticks that turn, and a ring that closes in until it ends. `left` goes from 1 to 0.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d), at = r / SpinnerRadius;
    float4 c = paint(float3(0.03, 0.02, 0.04), 0.72 * disc(r, SpinnerRadius));
    c += light(Pink, 0.35 * pow(saturate(at), 6) * disc(r, SpinnerRadius));
    float round = (atan2(d.y, d.x) - turn) / 6.2831853;
    float tick = abs(frac(round * 24) - 0.5) * 6.2831853 / 24 * r;
    c = over(paint(White, 0.7 * saturate(3 - tick) * ring(r, 0.93 * SpinnerRadius, 26)), c);
    c = over(paint(White, 0.9 * ring(r, SpinnerRadius, 5) * saturate((abs(frac(round * 2) - 0.5) - 0.12) * 60)), c);
    c = over(paint(White, 0.9 * ring(r, 46, 7)), c);
    return started ? over(paint(Pink, 0.9 * ring(r, lerp(46, SpinnerRadius, left), 7)), c) : c;
}

/// Autoplay's cursor over a colour, `d` from its middle: a pink ring with a white edge, and a white dot that glows. `trail` is how much
/// light its trail adds here.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), dot_ = 0.2 * radius, glow = saturate(1 - (r - dot_) / (1.4 * radius));
    float3 c = below + Ice * (0.8 * trail);
    c = lerp(c, float3(0, 0, 0), 0.5 * saturate(1 - (r - radius) / 9));      // a shadow, so it shows on any colour
    c = lerp(c, Pink * 0.625, 0.6 * disc(r, radius));
    c = lerp(c, lerp(Pink, DeepPink, down(d.y, radius)), ring(r, radius, 0.43 * radius));
    c = lerp(c, White, 0.85 * ring(r, radius, 0.14 * radius));
    return lerp(c + Ice * (0.4 * glow * glow), White, disc(r, dot_));
}
