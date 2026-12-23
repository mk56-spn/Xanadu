module ar_infinity.winter;
using ar_infinity.shapes;

// A lovingly crafted winter skin: a serene low-poly twilight snowscape (layered faceted mountains, crescent moon, faint aurora,
// and snow-dusted pine silhouettes) behind frosted glacial circles, frozen-river slider tracks, a geometric crystal spinner,
// and real tumbling 6-pointed snowflakes in ar_infinity/winter_particles that drift across and slide off the circles.
//
// ar_infinity/map calls these for its parts when Map.skin is Winter. Colours are premultiplied; one with more colour than alpha adds light.

public const float HitTime = 0.32;
public const float MostGrown = 1.48;
public const float FollowSize = 2.18;

const float RimShare = 0.074;
const float TrackShare = 0.90;
const float TrackBorderShare = 0.058;

const float3 Snow = float3(0.97, 0.99, 1.0);
const float3 Ice = float3(0.68, 0.88, 1.0);
const float3 Glacial = float3(0.36, 0.62, 0.86);
const float3 PineDark = float3(0.045, 0.082, 0.125);
const float3 Slate = float3(0.068, 0.105, 0.168);
const float3 Night = float3(0.018, 0.032, 0.058);

float4 light(float3 c, float alpha) { return float4(c * alpha, 0); }
float disc(float r, float radius) { return saturate(radius + 0.5 - r); }
float ring(float r, float radius, float width) { return disc(r, radius) * saturate(r - radius + width + 0.5); }
float easing(float share) { float left = 1 - saturate(share); return 1 - left * left * left; }

/// Approach circles stay in a calm Nordic palette stepped across snow white, glacial ice, periwinkle and deep slate.
public float3 ringColour(uint combo)
{
    uint pick = combo & 3;
    if (pick == 0) return float3(0.95, 0.98, 1.0);
    if (pick == 1) return float3(0.58, 0.82, 0.98);
    if (pick == 2) return float3(0.36, 0.50, 0.72);
    return float3(0.16, 0.24, 0.36);
}

float chevron(float2 q, float2 size, float width) { return saturate(width + 0.5 - sqrt(distance2ToSegment(float2(q.x, abs(q.y)), float2(size.x, 0), float2(-size.x, size.y)))); }

/// Signed distance to a crisp 6-pointed crystalline snowflake with delicate side branches (shared with winter_particles.xs).
public float snowflakeMask(float2 p, float radius)
{
    float r = length(p);
    if (r > radius * 1.15) return 0;
    float a = atan2(p.y, p.x);
    float sector = 1.04719755;                 // pi / 3
    a = abs(a - round(a / sector) * sector);
    float2 q = r * float2(cos(a), sin(a));
    // Main crystal arm.
    float mainArm = sqrt(distance2ToSegment(q, float2(0, 0), float2(radius, 0)));
    // Upper and lower delicate dendritic side-branches.
    float b1 = sqrt(distance2ToSegment(q, float2(radius * 0.44, 0), float2(radius * 0.72, radius * 0.28)));
    float b2 = sqrt(distance2ToSegment(q, float2(radius * 0.68, 0), float2(radius * 0.88, radius * 0.19)));
    float d = min(mainArm, min(b1, b2)) - radius * 0.078;
    return saturate(0.8 - d);
}

/// A frosted winter hit circle: deep glacial-slate core softly tinted by combo, delicate crystal shimmer, crisp snow-white rim.
public float4 circle(float2 d, float3 accent, float number, float shade, bool backing)
{
    float radius = circleRadius(), r = length(d);
    float border = radius * RimShare, inside = radius - border;
    float at = saturate(r / max(inside, 1));
    float lift = saturate(0.5 - 0.5 * d.y / max(inside, 1));
    float3 tinted = lerp(Slate, accent * 0.28 + Glacial * 0.22 + Slate * 0.50, 0.55);
    float3 core = lerp(tinted * 0.72, tinted * 1.32 + float3(0.04, 0.07, 0.11), lift * (1 - 0.50 * at * at));
    // Very faint etched snowflake watermark inside the glass for handcrafted winter charm.
    float mark = snowflakeMask(d, inside * 0.74);
    core = lerp(core, Ice, 0.075 * mark);
    // Soft frosty inner rim glow.
    core = lerp(core, lerp(Ice, Snow, 0.45), 0.20 * smoothstep(0.66, 0.98, at));
    core = lerp(core, Night, 0.70 * shade * (1 - number));
    core = lerp(core, Snow, number);

    float3 rim = lerp(float3(0.84, 0.93, 1.0), Snow, saturate(0.55 - 0.45 * d.y / max(radius, 1)));
    float4 body = paint(lerp(core, rim, ring(r, radius, border)), disc(r, radius));
    if (!backing) return body;
    float halo = 0.34 * smoothstep(radius + 7 * circleScale(), radius - 0.5, r) * (1 - disc(r, radius));
    return over(body, paint(Night, halo));
}

/// The same circle `since` seconds after its hit: expands cleanly like a crisp frost puff with subtle icy diamond-dust glow.
public float4 hitCircle(float2 d, float3 accent, float number, float shade, bool backing, float since)
{
    float radius = circleRadius(), share = saturate(since / HitTime), left = 1 - share;
    float grow = lerp(1, MostGrown, easing(share));
    float r = length(d), expanded = radius * grow, border = radius * RimShare * lerp(1, 0.50, share);
    float fade = left * left;
    float flash = saturate(1 - since / 0.10);
    float4 c = backing ? paint(lerp(Slate, Ice, 0.48 * flash), 0.38 * flash * flash * disc(r, expanded)) : 0;
    c = over(paint(Snow, number * saturate(1 - since / 0.075) * 0.92), c);
    c = over(paint(lerp(Snow, Ice, share * 0.55), ring(r, expanded, border) * fade), c);
    float glow = saturate(1 - abs(r - expanded) / (0.28 * radius));
    return c + light(lerp(Ice, accent, 0.18), 0.32 * glow * glow * left * flash);
}

/// A frozen-river slider track: smooth deep alpine-slate body with a crisp snow-white border and subtle frost wall sheen.
public float4 body(float r)
{
    float radius = circleRadius(), half_ = radius * TrackShare;
    if (r > half_ + 0.5) return 0;
    float border = radius * TrackBorderShare, inside = half_ - border;
    float edge = saturate(r / max(inside, 1));
    float3 track = lerp(float3(0.062, 0.096, 0.152), float3(0.032, 0.052, 0.088), edge * edge);
    float4 fill = paint(track, 0.84);
    float4 rim = paint(lerp(Ice, Snow, 0.72), 0.95);
    float inner = ring(r, inside, radius * 0.025);
    fill.rgb = lerp(fill.rgb, Ice * 0.42 * fill.a, 0.32 * inner);
    return lerp(fill, rim, saturate(r - inside + 0.5)) * disc(r, half_);
}

/// Clean snow-white reverse arrow with soft twilight shadow.
public float4 turnBack(float2 q)
{
    float s = circleScale();
    float arrow = chevron(q, float2(12, 20) * s, 4.4 * s);
    float back = chevron(q, float2(12, 20) * s, 7.2 * s);
    return over(paint(Snow, arrow), paint(Night, 0.56 * back));
}

/// A pearl-snow slider ball inside a shimmering glacial-blue follow ring.
public float4 ball(float2 d, float2 way, float3 accent, float since, float after)
{
    float radius = circleRadius(), s = circleScale(), r = length(d);
    float come = easing(since / 0.15), gone = saturate(1 - after / 0.15);
    float show = come * gone;
    float big = radius * lerp(1.0, FollowSize, easing(since / 0.22) * gone);
    float4 follow = over(
        paint(lerp(Snow, Ice, 0.45), ring(r, big, 3.8 * s) * show * 0.90),
        paint(Ice, 0.065 * disc(r, big) * show)
    );

    float size = 0.78 * radius;
    float4 orb = 0;
    if (r < size + 1) {
        float2 q = float2(dot(d, way), way.x * d.y - way.y * d.x);
        float3 core = lerp(Slate, lerp(Glacial, accent, 0.22), 0.45 * saturate(0.5 - 0.5 * d.y / max(size, 1)));
        core = lerp(core, Snow, chevron(q, float2(6.5, 13.5) * s, 3.5 * s));
        orb = paint(lerp(core, Snow, ring(r, size, 5.4 * s)), disc(r, size)) * show;
    }
    return over(orb, follow);
}

/// A geometric 6-armed crystal snowflake spinner with delicate outer ticks and an ice-white closing ring.
public float4 spinner(float2 d, float turn, float left, bool started)
{
    float r = length(d);
    float4 c = paint(Night, 0.64 * disc(r, SpinnerRadius));
    float2 q = float2(d.x * cos(turn) + d.y * sin(turn), d.y * cos(turn) - d.x * sin(turn));
    float flake = snowflakeMask(q, SpinnerRadius * 0.84);
    c = over(paint(Ice, 0.22 * flake), c);
    float round = (atan2(d.y, d.x) - turn) / 6.2831853;
    float tick = abs(frac(round * 24) - 0.5) * 6.2831853 / 24 * r;
    c = over(paint(Snow, 0.48 * saturate(2.0 - tick) * ring(r, 0.95 * SpinnerRadius, 16)), c);
    c = over(paint(Snow, 0.92 * ring(r, SpinnerRadius, 5.0)), c);
    if (started) {
        float close = lerp(38, SpinnerRadius - 4, left);
        c = over(paint(Ice, 0.95 * ring(r, close, 5.4)), c);
    }
    c = over(paint(Snow, 0.95 * ring(r, 34, 4.4)), c);
    return over(paint(Snow, 0.96 * disc(r, 8)), c);
}

/// A crisp pearl-snow cursor with soft glacial halo and gentle sparkling frost trail.
public float3 cursorOver(float3 below, float2 d, float radius, float trail)
{
    float r = length(d), glow = saturate(1 - (r - radius) / (1.15 * radius));
    float3 c = lerp(below, lerp(Glacial, Ice, 0.72), 0.78 * trail);
    c += Ice * (0.26 * glow * glow);
    c = lerp(c, Night, 0.58 * saturate(1 - (r - radius - 1) / 6));
    c = lerp(c, Ice, disc(r, radius + 1.4));
    return lerp(c, Snow, disc(r, radius * 0.74));
}

// ---- Low-poly twilight snowscape background ----

float hash21(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

/// Draws a faceted low-poly mountain peak over `col` with a crisp snow-capped lit side and cool slate shadow side.
float3 peakOver(float3 col, float2 p, float cx, float halfW, float baseY, float peakH, float3 litCol, float3 shadeCol, float3 snowCol, float snowShare)
{
    float dx = p.x - cx;
    if (abs(dx) > halfW || p.y > baseY) return col;
    float ridgeY = baseY - peakH * (1 - abs(dx) / halfW);
    if (p.y < ridgeY - 1) return col;
    // Slight secondary triangular facet split for authentic low-poly geometry.
    float left = smoothstep(2.0, -2.0, dx + 0.08 * (p.y - (baseY - peakH)));
    float heightT = saturate((baseY - p.y) / max(peakH, 1));
    float snowLine = smoothstep(1.0 - snowShare - 0.06 * sin(dx * 0.04), 1.0 - snowShare + 0.08, heightT);
    float3 rock = lerp(shadeCol, litCol, left);
    float3 snow = lerp(snowCol * 0.76, snowCol, left);
    float3 face = lerp(rock, snow, snowLine);
    // Subtle lighter crease right on the mountain ridge crest.
    float edge = smoothstep(2.2, 0.0, abs(p.y - ridgeY)) * 0.16;
    return lerp(col, face + Ice * edge, saturate(p.y - ridgeY + 0.8));
}

/// Draws a crisp low-poly snow-dusted pine tree silhouette along the foreground hills.
float3 pineOver(float3 col, float2 p, float cx, float baseY, float height, float width)
{
    if (p.y > baseY || p.y < baseY - height || abs(p.x - cx) > width) return col;
    float3 outCol = col;
    for (uint tier = 0; tier < 3; tier++) {
        float ty = baseY - height * (0.28 + tier * 0.24);
        float th = height * (0.42 - tier * 0.05);
        float tw = width * (1.0 - tier * 0.22);
        float dx = p.x - cx;
        float slopeY = ty - th * (1 - abs(dx) / max(tw, 1));
        if (abs(dx) <= tw && p.y <= ty && p.y >= slopeY) {
            float lit = smoothstep(1.5, -1.5, dx);
            float snowCap = smoothstep(slopeY + th * 0.28, slopeY + 1.0, p.y);
            float3 tree = lerp(PineDark * 0.75, PineDark * 1.35, lit);
            tree = lerp(tree, lerp(float3(0.56, 0.72, 0.88), float3(0.86, 0.93, 1.0), lit), snowCap * 0.82);
            outCol = lerp(outCol, tree, saturate(p.y - slopeY + 0.7));
        }
    }
    return outCol;
}

/// Serene low-poly twilight winter snowscape: gradient sky, crescent moon, stars, subtle aurora, 3 mountain layers, hills and pines.
public float3 background(float2 p)
{
    float2 uv = p / float2(1920, 1080);

    // 1. Twilight Nordic sky gradient.
    float3 top = float3(0.036, 0.064, 0.125);
    float3 mid = float3(0.078, 0.140, 0.225);
    float3 hor = float3(0.195, 0.290, 0.385);
    float3 col = uv.y < 0.52 ? lerp(top, mid, uv.y / 0.52) : lerp(mid, hor, saturate((uv.y - 0.52) / 0.32));

    // 2. Soft shimmering polar aurora ribbon in the upper sky.
    float auroraY = 0.24 + 0.06 * sin(uv.x * 5.2 + 0.7) + 0.025 * cos(uv.x * 11.3);
    float band = exp(-pow((uv.y - auroraY) / 0.085, 2));
    float curtain = 0.55 + 0.45 * sin(uv.x * 18.0 + uv.y * 8.0);
    float3 auroraCol = lerp(float3(0.14, 0.62, 0.66), float3(0.32, 0.34, 0.72), uv.x);
    col += auroraCol * (0.14 * band * curtain * saturate(1 - uv.y * 1.4));

    // 3. Delicate crisp starfield in the upper sky.
    if (uv.y < 0.58) {
        float2 cell = floor(p / 36.0);
        float rnd = hash21(cell);
        if (rnd > 0.90) {
            float2 sc = (cell + 0.2 + 0.6 * float2(hash21(cell + 1.3), hash21(cell + 4.7))) * 36.0;
            float d = length(p - sc);
            float twinkle = 0.5 + 0.5 * rnd;
            col += Snow * (0.48 * twinkle * saturate(1.4 - d) * saturate(1 - uv.y / 0.58));
        }
    }

    // 4. Crisp crescent moon with soft atmospheric halo.
    float2 moonAt = float2(1580, 178);
    float md = length(p - moonAt);
    float halo = exp(-md / 120.0);
    col += Ice * (0.18 * halo);
    float moonDisc = saturate(44.5 - md);
    float shadowCut = saturate(38.5 - length(p - (moonAt + float2(-18, -12))));
    col = lerp(col, float3(0.96, 0.98, 1.0), moonDisc * (1 - shadowCut));

    // 5. Far misty mountain range (soft atmospheric blue).
    col = peakOver(col, p, 240, 360, 860, 340, float3(0.20, 0.30, 0.42), float3(0.13, 0.20, 0.30), float3(0.68, 0.79, 0.90), 0.36);
    col = peakOver(col, p, 720, 420, 860, 390, float3(0.21, 0.31, 0.44), float3(0.14, 0.21, 0.31), float3(0.70, 0.81, 0.91), 0.38);
    col = peakOver(col, p, 1280, 400, 860, 365, float3(0.22, 0.32, 0.45), float3(0.13, 0.20, 0.30), float3(0.72, 0.83, 0.92), 0.40);
    col = peakOver(col, p, 1760, 340, 860, 330, float3(0.20, 0.30, 0.42), float3(0.12, 0.19, 0.28), float3(0.68, 0.79, 0.89), 0.35);

    // 6. Mid-ground low-poly alpine peaks (crisper contrast & deeper snow caps).
    col = peakOver(col, p, 90, 310, 960, 355, float3(0.14, 0.22, 0.33), float3(0.08, 0.13, 0.22), float3(0.78, 0.87, 0.95), 0.42);
    col = peakOver(col, p, 520, 300, 960, 310, float3(0.15, 0.23, 0.35), float3(0.09, 0.14, 0.23), float3(0.76, 0.86, 0.94), 0.40);
    col = peakOver(col, p, 1020, 350, 960, 340, float3(0.15, 0.23, 0.34), float3(0.08, 0.13, 0.22), float3(0.80, 0.88, 0.96), 0.42);
    col = peakOver(col, p, 1520, 360, 960, 395, float3(0.16, 0.25, 0.37), float3(0.09, 0.15, 0.24), float3(0.82, 0.90, 0.97), 0.46);

    // 7. Rolling faceted foreground snow hills.
    float hill1 = 875 + 42 * sin(uv.x * 4.2 + 0.5) - 24 * cos(uv.x * 8.1);
    if (p.y > hill1 - 1) {
        float facet = floor(uv.x * 10.0);
        float shade = 0.84 + 0.14 * sin(facet * 2.1);
        float3 snowHill = lerp(float3(0.46, 0.60, 0.76), float3(0.76, 0.86, 0.95), shade * saturate(1 - (p.y - hill1) / 260.0));
        col = lerp(col, snowHill, saturate(p.y - hill1 + 0.8));
    }
    float hill2 = 955 + 34 * cos(uv.x * 3.8 + 1.2) + 18 * sin(uv.x * 7.5);
    if (p.y > hill2 - 1) {
        float facet = floor(uv.x * 12.0 + 0.4);
        float shade = 0.82 + 0.16 * cos(facet * 1.9);
        float3 frontSnow = lerp(float3(0.58, 0.72, 0.86), float3(0.88, 0.93, 0.98), shade * saturate(1 - (p.y - hill2) / 180.0));
        col = lerp(col, frontSnow, saturate(p.y - hill2 + 0.8));
    }

    // 8. Low-poly snow-dusted pine silhouettes framing the sides cleanly outside the playfield center.
    col = pineOver(col, p, 128, 995, 190, 62);
    col = pineOver(col, p, 215, 1020, 145, 48);
    col = pineOver(col, p, 286, 1040, 110, 38);
    col = pineOver(col, p, 1660, 1030, 125, 42);
    col = pineOver(col, p, 1745, 1012, 172, 56);
    col = pineOver(col, p, 1835, 992, 215, 68);

    // Subtle dark center dim so hit circles and crisp snowflakes always stay ultra-readable.
    float2 center = (p - float2(960, 540)) / float2(720, 520);
    float playDim = exp(-dot(center, center) * 1.35) * 0.42;
    return saturate(col * (1 - playDim));
}
