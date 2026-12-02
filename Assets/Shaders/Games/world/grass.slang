// The grass: a field of blades round you, on a grid of 40-unit patches that slides with you a patch at a time, so it is
// always where you are and never anywhere else. Thick close by and thinning out to the edge, where the ground's own
// tint takes over. Meadow blades take the meadow's drifts of colour; in the wheat fields it grows tall and gold, with
// ears; none on roads, cobbles, yards, ploughed land, under water or high on the mountain.

static const uint GrassSide = 40;
static const uint GrassPatches = 1600;          // GrassSide squared
static const float GrassPatch = 40;
static const float GrassReach = 800;            // GrassSide * GrassPatch / 2

/// Mesh workgroups of blades a patch right by you grows (fewer further off).
[Default(8)] uniform int grassDensity;

float2 grassMiddle(uint p)
{
    float2 base = floor(player.at.xz / GrassPatch);
    return (base + float2(p % GrassSide, p / GrassSide) - float(GrassSide / 2) + 0.5) * GrassPatch;
}

/// No grass here: a road, the cobbles, a yard or a house, ploughed or green crops, the water, the bare mountain.
bool bare(float2 xz, float4 m)
{
    if (m.r > 0.4 || m.g > 0.3 || m.b > 0.5 || fromRiver(xz) < 8)
        return true;
    if (m.a > 0.05)
    {
        uint crop = uint(round(m.a * 8 - 1));
        return crop == Ploughed || crop == Greens;
    }
    return false;
}

uint grassGrows()
{
    float2 xz = grassMiddle(copy);
    float alt = altitudeAt(xz);
    if (alt > 2300 || bare(xz, marksAt(xz)) || groundNormal(xz, 10).y > -0.6)
        return 0;
    float3 middle = float3(xz.x, -alt, xz.y);
    if (!inView(middle - float3(0, 20, 0), GrassPatch, GrassReach))
        return 0;
    float near = saturate(1 - distance(middle, player.at) / GrassReach);
    return clamp(uint(ceil(near * near * float(grassDensity))), 1u, 16u);
}

static const uint BladesEach = 16, BladeCorners = 7, BladeFaces = 5;

[MeshDraw(112, 80, shade: grassLook, task: grassGrows, copies: GrassPatches)]
MeshPart blades(MeshPart m)
{
    uint k = min(m.thread, BladesEach * BladeCorners - 1), b = k / BladeCorners, c = k % BladeCorners;
    float2 middle = grassMiddle(copy);
    float2 cell = floor(middle / GrassPatch);
    float3 seed = float3(cell, float(launch * BladesEach + b));
    float2 root = middle + (random3(seed).xy - 0.5) * GrassPatch;
    float4 mk = marksAt(root);
    bool wheat = mk.a > 0.05;
    float tall = random(seed + 13.1);
    float rise = wheat ? 30 + 8 * tall : 4 + 9 * tall + step(0.94, tall) * 8;
    if (bare(root, mk))
        rise = 0;
    float facing = random(seed + 29.7) * TAU;
    float up = float(c / 2) / 3.0;
    float width = wheat ? 1.1 : 1.5;
    float side = c == 6 ? 0.0 : (c % 2 == 0 ? -1.0 : 1.0) * width * (1.0 - up * 0.8);
    float gust = sin(time * 1.6 + root.x * 0.008 + root.y * 0.011) * 0.5 + 0.5;
    float lean = (0.25 + 0.75 * gust) * up * up * (wheat ? 0.35 : 0.5);
    float3 across = float3(cos(facing), 0, sin(facing));
    float3 base = float3(root.x, -altitudeAt(root) + 1, root.y);
    float3 p = base + across * side + float3(0.5, 0, 0.3) * lean * rise - float3(0, rise * up, 0);
    if (wheat && c == 6)
        p.y -= 5;                                   // the ear
    float3 n = normalize(float3(-across.z, -0.4, across.x));
    m.seen(p, n, eyeOn(boxSize));
    float3 tint = wheat ? lerp(float3(0.5, 0.4, 0.18), float3(0.7, 0.57, 0.28), random(seed + 41.3))
        : lerp(meadowTint(root), float3(0.42, 0.38, 0.2), 0.2 + 0.25 * random(seed + 7.7)) * (0.7 + 0.4 * random(seed + 41.3));
    m.corner.colour = float4(tint * lerp(0.5, 1.15, up), 1);
    uint t = min(m.thread, BladesEach * BladeFaces - 1), blade = t / BladeFaces, j = t % BladeFaces, first = blade * BladeCorners;
    m.triangle = first + (j % 2 == 0 ? uint3(j, j + 1, j + 2) : uint3(j, j + 2, j + 1));
    return m;
}

GBuffer grassLook(ItemInput i)
{
    GBuffer g;
    float3 n = normalize(lerp(normalize(i.normal), float3(0, -1, 0), 0.6));
    g.albedo = float4(i.colour.rgb, 8);
    g.normal = float4(n, 0);
    g.world = float4(i.world, 1);
    return g;
}
