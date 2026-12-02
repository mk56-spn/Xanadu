// The arena: a walled hall of boxes, what each is made of, and the lamps fixed in it. World units, y down: the floor's
// top is y = 0, the ceiling's underside y = -384, the walls' insides at +-768.

static const uint Boxes = 27;
static const float Inside = 768;
static const float Ceiling = -384;

static const uint Stone = 0, Planks = 1, Brick = 2, Pillar = 3, Plate = 4, Crate = 5, Beam = 6;

static const float3 BoxLo[Boxes] = {
    float3(-800, 0, -800), float3(-800, -416, -800),
    float3(-800, -384, -800), float3(768, -384, -800), float3(-768, -384, -800), float3(-768, -384, 768),
    float3(-460, -384, -460), float3(380, -384, -460), float3(-460, -384, 380), float3(380, -384, 380),
    float3(-176, -72, -176),
    float3(-80, -24, 176), float3(-80, -48, 176), float3(-80, -24, -272), float3(-80, -48, -224),
    float3(-600, -80, 100), float3(-596, -140, 112), float3(-640, -64, -300), float3(560, -96, 500),
    float3(500, -48, -620), float3(620, -80, -150),
    float3(-460, -384, -440), float3(-460, -384, 400), float3(-440, -384, -380), float3(400, -384, -380),
    float3(-768, -160, -120), float3(640, -160, -120),
};

static const float3 BoxHi[Boxes] = {
    float3(800, 32, 800), float3(800, -384, 800),
    float3(-768, 0, 800), float3(800, 0, 800), float3(768, 0, -768), float3(768, 0, 800),
    float3(-380, 0, -380), float3(460, 0, -380), float3(-380, 0, 460), float3(460, 0, 460),
    float3(176, 0, 176),
    float3(80, 0, 272), float3(80, -24, 224), float3(80, 0, -176), float3(80, -24, -176),
    float3(-520, 0, 180), float3(-536, -80, 172), float3(-576, 0, -236), float3(656, 0, 596),
    float3(548, 0, -572), float3(700, 0, -70),
    float3(460, -352, -400), float3(460, -352, 440), float3(-400, -352, 380), float3(440, -352, 380),
    float3(-640, -136, 120), float3(768, -136, 120),
};

static const uint BoxLook[Boxes] = {
    Stone, Planks,
    Brick, Brick, Brick, Brick,
    Pillar, Pillar, Pillar, Pillar,
    Plate,
    Plate, Plate, Plate, Plate,
    Crate, Crate, Crate, Crate, Crate, Crate,
    Beam, Beam, Beam, Beam,
    Plate, Plate,
};

// ---- Bumping into it ------------------------------------------------------------------------------------------------

bool overlaps(float3 lo, float3 hi)
{
    for (uint b = 0; b < Boxes; b++)
        if (all(lo < BoxHi[b]) && all(hi > BoxLo[b]))
            return true;
    return false;
}

bool solid(float3 p) => overlaps(p, p);

/// The highest top, and lowest underside, of the boxes overlapping lo..hi: where a fall lands and a jump bumps.
float landing(float3 lo, float3 hi)
{
    float top = 1e9;
    for (uint b = 0; b < Boxes; b++)
        if (all(lo < BoxHi[b]) && all(hi > BoxLo[b]))
            top = min(top, BoxLo[b].y);
    return top;
}

float bump(float3 lo, float3 hi)
{
    float under = -1e9;
    for (uint b = 0; b < Boxes; b++)
        if (all(lo < BoxHi[b]) && all(hi > BoxLo[b]))
            under = max(under, BoxHi[b].y);
    return under;
}

/// A ball of `radius` at `c` pushed out of every box it sinks into.
float3 pushedOut(float3 c, float radius)
{
    for (uint b = 0; b < Boxes; b++)
    {
        float3 near = clamp(c, BoxLo[b], BoxHi[b]);
        float3 d = c - near;
        float s = dot(d, d);
        if (s < radius * radius)
            c = s > 1e-4 ? near + d * (radius / sqrt(s)) : float3(c.x, BoxLo[b].y - radius, c.z);
    }
    return c;
}

// ---- What it is made of ---------------------------------------------------------------------------------------------

/// The two world axes a face of normal `n` runs along: its own uv.
float2 faceUv(float3 p, float3 n)
{
    float3 a = abs(n);
    return a.y > 0.5 ? p.xz : a.x > 0.5 ? p.zy : p.xy;
}

float grout(float2 at, float width) => 1 - smoothstep(0, width, min(min(at.x, 1 - at.x), min(at.y, 1 - at.y)));

/// Albedo (rgb) and shininess (a) of look `look` at world point `p`, facing `n`.
float4 surface(uint look, float3 p, float3 n)
{
    float2 uv = faceUv(p, n);
    float grain = random(floor(uv / 8) + look * 17.0);
    switch (look)
    {
        case Stone:
        {
            float2 cell = floor(uv / 96);
            float tone = 0.20 + 0.06 * random(cell);
            float3 c = float3(tone * 0.95, tone * 0.9, tone * 0.85) * (0.9 + 0.1 * grain);
            return float4(lerp(c, float3(0.05), grout(frac(uv / 96), 0.03)), 24);
        }
        case Planks:
        {
            float plank = floor(uv.x / 48);
            float3 c = float3(0.16, 0.10, 0.06) * (0.8 + 0.4 * random(float2(plank, 3)));
            return float4(lerp(c, float3(0.03), grout(float2(frac(uv.x / 48), 0.5), 0.05)), 8);
        }
        case Brick:
        {
            float2 b = uv / float2(64, 32);
            b.x += floor(b.y) * 0.5;
            float3 c = float3(0.30, 0.14, 0.10) * (0.75 + 0.35 * random(floor(b))) * (0.9 + 0.1 * grain);
            return float4(lerp(c, float3(0.12, 0.11, 0.10), grout(frac(b), 0.06)), 12);
        }
        case Pillar:
        {
            float band = step(0.82, frac(p.y / 96));
            float3 c = lerp(float3(0.26, 0.25, 0.24), float3(0.42, 0.34, 0.18), band);
            return float4(c * (0.9 + 0.1 * grain), band > 0.5 ? 90 : 20);
        }
        case Plate:
        {
            float2 cell = frac(uv / 64);
            float rivet = 1 - smoothstep(2.5, 4, length((cell - 0.1) * 64));
            float3 c = float3(0.24, 0.26, 0.29) + rivet * 0.2;
            return float4(lerp(c, float3(0.06), grout(cell, 0.02)), 120);
        }
        case Crate:
        {
            float2 cell = frac(uv / 80);
            float frame = grout(cell, 0.12);
            float3 c = lerp(float3(0.33, 0.21, 0.10), float3(0.18, 0.11, 0.05), frame) * (0.85 + 0.15 * grain);
            return float4(c, 10);
        }
        default:
            return float4(float3(0.12, 0.12, 0.14) * (0.9 + 0.1 * grain), 70);
    }
}
