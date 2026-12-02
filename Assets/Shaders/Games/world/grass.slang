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

static const uint BladesEach = 16, BladeCorners = 7, BladeFaces = 5;
Stored<uint> grassMade;                             // the world (`planted`) the patch entities were made for

/// One 40-unit grass patch in the sliding grid round the player (0..GrassPatches-1).
[Component]
struct GrassPatchSlot
{
    uint patch;
};

/// The material meadow grass and wheat blades are.
[Tag] struct GrassMat {};

[System(Init, over: GrassPatches)]
void makeGrass(uint k)
{
    if (planted == 0 || grassMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, GrassPatchSlot(k));
    world.tag<GrassClump>(e);
    world.material<GrassMat>(e);
}

[System(Init)]
void unmakeGrass(Entity e, GrassPatchSlot g)
{
    if (planted != 0 && grassMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeGrass(uint i) => grassMade = planted;

/// A sliding grass patch: 1..16 meshlets by distance, each 16 curved blades (112 corners, 80 tris).
[Tag]
struct GrassClump : IGeometry
{
    static uint meshlets(Entity e)
    {
        float2 xz = grassMiddle(world.get<GrassPatchSlot>(e).patch);
        float3 middle = float3(xz.x, -altitudeAt(xz), xz.y);
        float near = saturate(1 - distance(middle, player.at) / GrassReach);
        return clamp(uint(ceil(near * near * float(grassDensity))), 1u, 16u);
    }

    static uint2 counts(Entity e, uint m) { return uint2(BladesEach * BladeCorners, BladesEach * BladeFaces); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        uint b = k / BladeCorners, c = k % BladeCorners;
        float2 middle = grassMiddle(world.get<GrassPatchSlot>(e).patch);
        float2 cell = floor(middle / GrassPatch);
        float3 seed = float3(cell, float(m * BladesEach + b));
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
        MeshVertex v = {};
        v.position = p;
        v.normal = normalize(float3(-across.z, -0.4, across.x));
        v.u = up;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        uint blade = t / BladeFaces, j = t % BladeFaces, first = blade * BladeCorners;
        return first + (j % 2 == 0 ? uint3(j, j + 1, j + 2) : uint3(j, j + 2, j + 1));
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        float2 xz = grassMiddle(world.get<GrassPatchSlot>(e).patch);
        float alt = altitudeAt(xz);
        if (alt > 2300 || bare(xz, marksAt(xz)) || groundNormal(xz, 10).y > -0.6)
            return false;
        float3 middle = float3(xz.x, -alt, xz.y);
        return inView(middle - float3(0, 20, 0), GrassPatch, GrassReach);
    }
};

[MeshDraw(shade: grassSeen, counts: grassCounts, copies: grassClumps)]
MeshPart grassDrawn(MeshPart m) => grassClumps.drawn(m, clusters, eyeOn(boxSize));
uint2 grassCounts() => grassClumps.counts(clusters);
IdTexels grassSeen(ItemInput i) => grassClumps.seen(i, clusters);

/// Meadow grass and wheat blades: the G-buffer at the pixels showing them.
[Pixels]
void grassMat(ItemInput i, Canvas canvas)
{
    TilePixel tp = tiles.pixel<GrassMat>(canvas);
    if (!tp.inside)
        return;
    VisPoint p = seen().at(tp.pixel, eyeOn(canvas.size), tp.centred).on<GrassMat>(clusters);
    if (!p.found)
        return;
    uint blade = p.triangle / BladeFaces;
    float2 middle = grassMiddle(world.get<GrassPatchSlot>(p.entity).patch);
    float2 cell = floor(middle / GrassPatch);
    float3 seed = float3(cell, float(p.meshlet * BladesEach + blade));
    float2 root = middle + (random3(seed).xy - 0.5) * GrassPatch;
    bool wheat = marksAt(root).a > 0.05;
    float3 tint = wheat ? lerp(float3(0.5, 0.4, 0.18), float3(0.7, 0.57, 0.28), random(seed + 41.3))
        : lerp(meadowTint(root), float3(0.42, 0.38, 0.2), 0.2 + 0.25 * random(seed + 7.7)) * (0.7 + 0.4 * random(seed + 41.3));
    float3 n = normalize(lerp(normalize(p.normal), float3(0, -1, 0), 0.6));
    gAlbedo[tp.pixel] = float4(tint * lerp(0.5, 1.15, p.uv.x), 8);
    gNormal[tp.pixel] = float4(n, 0);
    gWorld[tp.pixel] = float4(p.position, 1);
}
