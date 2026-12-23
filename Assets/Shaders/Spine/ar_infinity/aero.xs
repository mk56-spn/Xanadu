module ar_infinity.aero;
using ar_infinity.shapes;
using ui.gloss as gloss;

// A skin that goes with the menu (ui/aero): hit circles are glass balls in a white rim, sliders tubes of gel, a followed ball sits in a
// soap bubble, and a hit pops into one with drops flying off. Behind the map are the menu's sky and grass.
//
// ar_infinity/map calls these for its parts when Map.skin is Aero. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.45;       // seconds a hit circle's bubble lasts
public const float MostGrown = 1.75;     // how far its drops fly, of the circle's radius
public const float FollowSize = 2.3;

const float RimShare = 0.075;            // the white rim, of the circle's radius
const float TubeShare = 0.93;            // a slider's half width
const uint Drops = 9;

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
/// From 0 to 1, quickly at first.
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// A soap bubble that adds light: a thin rim whose tint goes around it, and two glints.
float4 bubble(float2 d, float radius, float alpha)
{
    float r = length(d);
    if (r > radius + 1) return 0;
    float2 n = d / radius;
    float edge = saturate((r / radius - 0.72) / 0.28), rim = edge * edge * disc(r, radius);
    float3 tint = lerp(float3(0.55, 0.95, 1), float3(1, 0.78, 0.95), 0.5 + 0.5 * sin(3 * n.x + 4 * n.y));
    float glint = smoothstep(0.15, 0.05, length((n - float2(-0.50, -0.56)) * float2(1, 1.4))) + 0.5 * smoothstep(0.08, 0.03, length(n - float2(0.54, 0.58)));
    return paint(tint, 0.6 * alpha * rim) + light(gloss.White, alpha * saturate(0.7 * glint));
}

/// A circle that waits, `d` from its centre. `number` is how much of the pixel its number covers, and `shade` its number's shadow.
public float4 circle(float2 d, float3 accent, float number, float shade)
{
    float radius = circleRadius(), r = length(d), inside = radius * (1 - RimShare);
    float3 c = gloss.glass(d / inside, accent, 0.72);
    c = lerp(c, gloss.Navy, 0.7 * shade * (1 - number));
    c = lerp(c, gloss.White, number);
    float3 rim = lerp(gloss.White, float3(0.80, 0.88, 0.94), saturate(0.5 + 0.5 * d.y / radius));
    return paint(lerp(rim, c, disc(r, inside)), disc(r, radius));
}

/// The same circle `since` seconds after its hit: the glass clears, and a bubble grows out of it and throws drops.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share, clears = saturate(1 - since / 0.11);
    float4 c = circle(d, lerp(accent, gloss.White, 0.5 * (1 - clears)), number, shade) * (clears * clears);
    c = over(bubble(d, radius * lerp(1, 1.4, easing(share)), left), c);

    // Each drop is found from the nearest of the directions they fly in.
    float r = length(d), step = 6.2831853 / Drops, turn = atan2(d.y, d.x) + 0.35, aside = turn - round(turn / step) * step;
    float2 q = r * float2(cos(aside), sin(aside)) - float2(radius * lerp(0.9, 1.65, easing(share)), 0);
    float size = 0.10 * radius * left;
    c = over(paint(lerp(accent, gloss.White, 0.55), saturate(size + 0.5 - length(q)) * saturate(3 * left)), c);
    float glow = saturate(1 - r / (1.5 * radius));
    return c + light(lerp(accent, gloss.White, 0.4), 0.7 * glow * glow * left * left * (1 - clears));
}

/// A slider's body, `off` from the nearest point of its middle line: a tube lit from the upper left.
public float4 body(float2 off, float3 accent)
{
    float half_ = circleRadius() * TubeShare, inside = half_ - circleRadius() * RimShare, r = length(off), at = r / inside;
    // How much this side of the tube faces the light. The shine follows the edge, so it goes around the ends and fades there.
    float lit = dot(off, float2(-0.47, -0.88)) / max(r, 1e-3);
    float3 c = lerp(accent * 0.86 + 0.04, accent * 0.46, saturate(at * at));
    c = lerp(c, min(accent * 1.2 + 0.18, gloss.White), 0.55 * smoothstep(0, -0.9, lit) * smoothstep(0.1, 0.9, at));
    c = lerp(c, gloss.White, 0.55 * smoothstep(-0.1, 1, lit) * smoothstep(0.22, 0.34, at) * smoothstep(0.86, 0.66, at));
    float3 rim = lerp(float3(0.80, 0.88, 0.94), gloss.White, saturate(0.5 + 0.5 * lit));
    return paint(lerp(rim, c, disc(r, inside)), disc(r, half_));
}

/// A chevron that points along x, `size` from its middle to its tip and arms.
float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// Where a slider's ball turns back, `d` from there: a green button whose arrow points along `back`.
public float4 turnBack(float2 d, float2 back)
{
    float s = circleScale(), r = length(d), radius = 30 * s;
    float2 q = float2(dot(d, back), back.x * d.y - back.y * d.x);
    float3 c = gloss.glass(d / (radius - 3 * s), gloss.Leaf, 0.8);
    c = lerp(c, gloss.White, chevron(q, float2(6, 11) * s, 3.2 * s));
    return over(paint(lerp(gloss.White, c, disc(r, radius - 3 * s)), disc(r, radius)), paint(gloss.Navy, 0.45 * smoothstep(radius + 6 * s, radius - 2, r)));
}

/// A slider's ball going along `way`, in the bubble that follows it, `since` seconds after the slider's start and `after` its end.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), come = easing(since / 0.2), left = saturate(1 - after / 0.18), s = circleScale();
    float big = radius * lerp(1, FollowSize, come * (2 - left)) , r = length(d), size = 0.80 * radius;
    big = min(big, radius * FollowSize);
    float4 c = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 orb = gloss.glass(d / (size * 0.92), lerp(accent, gloss.White, 0.30), 0.95);
        orb = lerp(orb, gloss.Navy, 0.75 * chevron(q, float2(7, 16) * s, 4 * s));
        c = paint(lerp(gloss.White, orb, disc(r, size * 0.92)), disc(r, size)) * (come * left);
    }
    float4 around = bubble(d, big, come * left) + paint(gloss.Aqua, 0.14 * disc(r, big) * come * left);
    return over(c, around);
}

/// A spinner: a great lens of water with rays that turn, and a green ring that closes in until it ends. `left` goes from 1 to 0.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d), at = r / SpinnerRadius;
    float2 n = d / SpinnerRadius;
    float3 water = lerp(float3(0.02, 0.30, 0.62), float3(0.16, 0.74, 0.95), smoothstep(-0.6, 1, n.y));
    float rays = 0.5 + 0.5 * cos((atan2(d.y, d.x) - turn) * 12);
    water = lerp(water, gloss.White, 0.30 * smoothstep(0.35, 0.65, rays) * saturate(1.05 - at) * saturate((at - 0.12) * 12));
    float4 c = paint(water, 0.72 * disc(r, SpinnerRadius));
    float shine = saturate((0.80 - length((n - float2(0, -0.30)) / float2(1.02, 0.78))) * 60) * lerp(0.42, 0.04, saturate(n.y + 0.95));
    c = over(paint(gloss.White, shine), c);
    c = over(paint(gloss.White, 0.9 * ring(r, SpinnerRadius, 7)), c);
    if (started) {
        float close = lerp(52, SpinnerRadius - 7, left);
        c = over(paint(gloss.Navy, 0.35 * saturate(1 - abs(r - close + 6) / 14)), c);
        c = over(paint(gloss.gel(gloss.Leaf, saturate((r - close + 12) / 12)), ring(r, close, 12)), c);
    }
    return over(paint(lerp(gloss.White, gloss.glass(d / 42, gloss.Aqua, 0.95), disc(r, 42)), disc(r, 46)), c);
}

/// Autoplay's cursor over a colour, `d` from its middle: a glass ball in a white rim. `trail` is how much light its trail adds here.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), glow = saturate(1 - (r - radius) / (0.9 * radius));
    float3 c = lerp(below, float3(0.80, 0.97, 1), 0.85 * trail);
    c = lerp(c, gloss.Navy, 0.55 * saturate(1 - (length(d - float2(0, 2)) - radius) / 8));      // a shadow, so it shows on any colour
    c = lerp(c, float3(0.65, 0.95, 1), 0.35 * glow * glow);
    c = lerp(c, gloss.White, disc(r, radius));
    return lerp(c, gloss.glass(d / (0.84 * radius), gloss.Aqua, 0.95), disc(r, 0.84 * radius));
}

const float2 Field = float2(1920, 1080);
const float Zoom = 2.4;                  // the menu's scenery is made for a panel 340 pixels wide

/// What is behind the map. It stands still, as what is drawn from it is kept.
public float3 background(float2 p)
{
    float2 q = p / Zoom, size = Field / Zoom;
    float3 c = gloss.sky(q, size, 0);
    for (uint k = 0; k < 14; k++) {
        float2 at = Field * float2(k % 2 == 0 ? 0.17 * gloss.hash(k + 0.7) : 1 - 0.17 * gloss.hash(k + 0.7), 0.08 + 0.74 * gloss.hash(k + 5.2));
        c = gloss.bubbleOver(c, p - at, lerp(10, 46, gloss.hash(k + 9.1)));
    }
    return saturate(gloss.grassOver(c, q, size));
}
