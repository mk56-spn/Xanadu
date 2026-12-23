module mockups.game;
using ui.ui2d as ui;
using ui.theme;

// The game every mock-up plays: a still of the character in a ruined hall, with three arms out to the streams of notes.

/// How far the picture is moved, in pixels of 1920 by 1080, to put something else in the middle.
component Shift { float2 offset; }
prefab GameView : ui.Widget { ui.CustomDraw; Shift; }

/// Adds the game's picture. It covers its widget, and is cut where the shape differs from 16:9.
public Entity addGame(Entity parent, float2 size, float radius, float2 shift = float2(0, 0))
{
    return cmd.SpawnChild(parent, GameView, Shift(shift), ui.Box(size), ui.Style(ThemeNone, ThemeNone, radius));
}

/// Where the selected stream's head is, in pixels of 1920 by 1080 from the middle.
public const float2 SelectedHead = float2(224, -196);

const float Horizon = 330;
const float2 Body = float2(-150, 96);

float hash(float n) { return frac(sin(n * 91.7 + 1.3) * 43758.5453); }
float hash2(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

float noise(float x) { float i = floor(x), f = x - i; return lerp(hash(i), hash(i + 1), f * f * (3 - 2 * f)); }

float segment(float2 p, float2 a, float2 b)
{
    float2 e = b - a, w = p - a;
    return length(w - e * saturate(dot(w, e) / dot(e, e)));
}

float3 glow(float3 c, float3 light, float distance, float reach) { return c + light * exp(-max(distance, 0) / reach); }

/// A row of pillars that carry round arches. Negative inside the stone.
float arcade(float2 p, float space, float width, float spring, float seed)
{
    float cell = floor(p.x / space), x = p.x - (cell + 0.5) * space, open = 0.5 * (space - width);
    float top = spring + 26 * hash(cell + seed);
    float arch = p.y > top ? open - abs(x) : open - length(float2(x, p.y - top));
    float broken = p.y - (top - open - 60 - 150 * noise(p.x / 90 + seed * 7));
    return max(arch, -broken);
}

/// The three streams, each a curve over x that starts at its head.
float2 headOf(uint i) { return i == 0 ? float2(62, -330) : i == 1 ? SelectedHead : float2(300, 84); }
float streamY(uint i, float x)
{
    float2 h = headOf(i);
    float t = max(x - h.x, 0) / 100;
    if (i == 0) return h.y + 62 * sin(t * 0.42) + 5 * t;
    if (i == 1) return h.y + 74 * sin(t * 0.52 + 0.2) - 15 + 6 * t;
    return h.y - 58 * sin(t * 0.50) - 4 * t;
}
float3 armColour(uint i) { return i == 0 ? float3(1.00, 0.66, 0.32) : i == 1 ? float3(0.40, 0.88, 0.92) : float3(0.98, 0.46, 0.58); }

/// The picture at `p`, in pixels of 1920 by 1080 from its middle. `pixel` is how many of those a drawn pixel covers.
public float3 scene(float2 p, float pixel)
{
    // The sky seen through the hall, brightest at the way out.
    float2 exit = float2(560, 70);
    float up = saturate((p.y + 540) / 900);
    float3 c = lerp(float3(0.045, 0.055, 0.135), float3(0.17, 0.26, 0.42), pow(up, 1.4));
    c = glow(c, float3(0.62, 0.42, 0.30), length((p - exit) * float2(0.8, 1.1)) - 40, 230);
    c = glow(c, float3(0.16, 0.24, 0.34), length((p - exit) * float2(0.45, 1)) - 100, 420);

    // Three rows of pillars, nearer and darker.
    float far = arcade(p + float2(70, 0), 210, 52, -90, 3), mid = arcade(p + float2(-20, 0), 390, 92, -150, 11), near = arcade(p + float2(385, 0), 980, 170, -330, 23);
    c = lerp(c, float3(0.150, 0.205, 0.335) + 0.17 * exp(-length(p - exit) / 420) * float3(1, 0.7, 0.5), smoothstep(-pixel, pixel, -far) * 0.85);
    float midCover = smoothstep(-pixel, pixel, -mid);
    c = lerp(c, float3(0.082, 0.110, 0.205) + 0.10 * smoothstep(-26, 0, mid) * float3(1, 0.75, 0.6) * exp(-abs(p.x - exit.x) / 700), midCover);

    // Shafts of light from the upper right.
    float shaft = noise((p.x + 0.62 * p.y) / 105 + 4) * noise((p.x + 0.62 * p.y) / 31 + 9);
    c += float3(0.40, 0.33, 0.30) * pow(shaft, 2) * smoothstep(-620, 300, p.x) * saturate(1 - (p.y + 540) / 1000) * 0.9;

    // Floors: blocks at different heights with a lit edge.
    float block = floor((p.x + 960) / 160), ground = Horizon - (hash(block + 5) > 0.62 ? 34 : 0) + (p.x > 420 && p.x < 760 ? 46 : 0);
    if (p.x > -330 && p.x < 100) ground = Horizon - 34;
    float deep = p.y - ground;
    float3 stone = float3(0.040, 0.052, 0.105) * (1 - 0.35 * saturate(deep / 220));
    stone += 0.012 * step(0.5, hash2(floor(float2(p.x / 80, deep / 42))));
    stone += float3(0.55, 0.45, 0.46) * exp(-max(deep, 0) / 3.5) * (0.35 + 0.65 * exp(-abs(p.x - exit.x) / 600));
    c = lerp(c, stone, smoothstep(-pixel, pixel, deep));
    // Mist over the floor.
    c = lerp(c, float3(0.24, 0.30, 0.42), 0.32 * exp(-abs(deep + 20) / 60) * (0.5 + noise(p.x / 170 + 2)));
    c = lerp(c, float3(0.024, 0.030, 0.066), smoothstep(-pixel, pixel, -near));

    // The route through the hall: a thin thread, brighter just ahead of the character.
    float route = 100 * sin((p.x + 260) / 330) + 60 - 0.06 * p.x, slope = 100 / 330.0 * cos((p.x + 260) / 330);
    float line = abs(p.y - route) / sqrt(1 + slope * slope), ahead = p.x > Body.x ? exp(-(p.x - Body.x) / 420) : 0.12;
    c = lerp(c, float3(1, 0.96, 0.88), saturate(1.4 - line / (1.1 * max(pixel, 1))) * (0.10 + 0.40 * ahead));

    // The streams and their notes, and an arm to each head.
    for (uint i = 0; i < 3; i++) {
        float3 tint = armColour(i);
        float2 h = headOf(i);
        float y = streamY(i, p.x), bend = (streamY(i, p.x + 1) - y), d = p.x < h.x ? length(p - h) : abs(p.y - y) / sqrt(1 + bend * bend);
        float fade = saturate(1 - (p.x - h.x) / 900);
        c = glow(c, tint * 0.16 * fade, d, 26);
        c = lerp(c, tint, saturate(2.2 - d / max(pixel, 1)) * 0.75 * fade);
        float k = max(round((p.x - h.x) / 88), 1), x = h.x + k * 88;
        float2 note = float2(x, streamY(i, x));
        bool there = hash(k + 13 * float(i)) > 0.22 && x < h.x + 800;
        float away = length(p - note);
        if (there) {
            c = glow(c, tint * 0.35 * fade, away - 12, 13);
            c = lerp(c, lerp(tint, float3(1, 1, 1), 0.82), saturate((13 - away) / pixel) * fade);
            c = lerp(c, tint * 0.55, saturate((5 - away) / pixel) * fade);
        }

        // The arm bends at an elbow and narrows towards its tip.
        float2 elbow = lerp(Body, h, 0.46) + (i == 0 ? float2(-58, -34) : i == 1 ? float2(-10, -76) : float2(-6, 66));
        float2 s1 = elbow - Body, s2 = h - elbow;
        float t1 = saturate(dot(p - Body, s1) / dot(s1, s1)), t2 = saturate(dot(p - elbow, s2) / dot(s2, s2));
        float arm = min(length(p - Body - s1 * t1) - lerp(7, 4.5, t1), length(p - elbow - s2 * t2) - lerp(4.5, 1.6, t2));
        c = glow(c, tint * 0.20, arm, 16);
        c = lerp(c, lerp(float3(0.96, 0.97, 1), tint, 0.25), saturate(0.5 - arm / pixel));
        float ring = abs(length(p - h) - 20);
        c = glow(c, tint * 0.5, ring, 9);
        c = lerp(c, float3(1, 1, 1), saturate((3.2 - ring) / pixel));
    }

    // The character: bright shapes round a core, leaning into the dash.
    float2 q = p - Body;
    float body = min(length((q - float2(0, 4)) * float2(1, 0.62)) - 15, length(q - float2(17, -40)) - 12.5);
    float limbs = min(min(segment(q, float2(-5, 24), float2(-30, 62)) - 4.5, segment(q, float2(-30, 62), float2(-66, 78)) - 3), min(segment(q, float2(4, 26), float2(20, 66)) - 4.5, segment(q, float2(20, 66), float2(4, 104)) - 3));
    float scarf = abs(q.y + 24 - 13 * sin((q.x + 6) / 24)) - max(6.5 * (1 + (q.x - 8) / 135), 0);
    if (q.x > 8 || q.x < -127) scarf = 99;
    c = glow(c, float3(0.50, 0.62, 0.90) * 0.55, min(body, limbs), 34);
    c = lerp(c, float3(0.98, 0.36, 0.42), saturate(0.5 - scarf / pixel));
    c = lerp(c, float3(0.97, 0.98, 1), saturate(0.5 - min(body, limbs) / pixel));

    // Dust in the light.
    for (uint layer = 0; layer < 2; layer++) {
        float size = 70 + 55 * float(layer);
        float2 cell = floor(p / size), spot = (float2(hash2(cell), hash2(cell + 19)) * 0.8 + 0.1) * size;
        c += float3(1, 0.86, 0.72) * saturate((1.6 + float(layer) - length(p - cell * size - spot)) / pixel) * 0.5 * hash2(cell + 7) * smoothstep(-700, 500, p.x) * (p.y < ground ? 1 : 0);
    }

    return c;
}

colour GameLook(in ui.Box b, in ui.Style s, in Shift shift, GameView, Pixel px)
{
    // Whichever way needs it more fills the widget; the picture keeps its shape.
    float pixel = 1 / max(b.rect.z / 1920, b.rect.w / 1080);
    float2 at = px.local * pixel, p = at - shift.offset;
    float3 c = scene(p, max(pixel, 1)) * (1 - 0.42 * smoothstep(0.55, 1.15, length(at / float2(1180, 760)))) + (hash2(p + 0.5) - 0.5) / 160;
    return float4(saturate(c), ui.boxCoverage(px.local, b.rect.zw, s.cornerRadius));
}
