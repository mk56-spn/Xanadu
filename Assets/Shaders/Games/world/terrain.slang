// The terrain's mesh: a clipmap round you. Seven rings of 16 x 16 patches, each ring's patches twice the last's
// (32 units a side at your feet, 2048 at the horizon), every patch an 8 x 8 grid of quads with a skirt hanging from
// its edges so the seams between rings never open. A task drops the patches a finer ring already covers and the
// ones out of view; each corner reads the baked height, so the mesh costs a few reads a corner, not the land's noise.

static const uint Rings = 7;
static const uint RingPatches = 256;
static const uint TerrainPatches = Rings * RingPatches;

float patchSide(uint ring) => 32 * float(1u << ring);

/// Where ring `ring` is centred: the eye snapped to two of its patches, so a finer ring's edge is always on its grid.
float2 ringMiddle(uint ring, float2 eye) { float step = patchSide(ring) * 2; return round(eye / step) * step; }

/// The low corner of patch `copy` (its ring in `ring`).
float2 patchCorner(uint c, out uint ring, float2 eye)
{
    ring = c / RingPatches;
    uint k = c % RingPatches;
    float side = patchSide(ring);
    return ringMiddle(ring, eye) + (float2(k % 16, k / 16) - 8) * side;
}

Stored<uint> terrainMade;                           // the world (`planted`) the clipmap patch entities were made for

/// One clipmap terrain patch (0..TerrainPatches-1).
[Component]
struct TerrainPatch
{
    uint patch;
};

/// The material the ground is: meadow, fields, dirt roads, cobbles, riverbanks, cliffs and snow.
[Tag] struct SoilMat {};

[System(Init, over: TerrainPatches)]
void makeTerrain(uint k)
{
    if (planted == 0 || terrainMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, TerrainPatch(k));
    world.tag<TerrainMesh>(e);
    world.material<SoilMat>(e);
}

[System(Init)]
void unmakeTerrain(Entity e, TerrainPatch t)
{
    if (planted != 0 && terrainMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeTerrain(uint i) => terrainMade = planted;

/// Grid point `g` (0..8 each way) of the patch: its world point and normal.
void terrainPoint(float2 lo, float side, uint ring, uint2 g, out float3 p, out float3 n)
{
    float2 xz = lo + float2(g) * (side / 8);
    float alt = bakedAt(xz);
    if (ring < 2)
        alt += reliefAt(xz, marksAt(xz));
    p = float3(xz.x, -alt, xz.y);
    n = groundNormal(xz, max(side / 8, 8));
}

/// A clipmap terrain patch: meshlet 0 is the 8x8 grid (81 corners, 128 tris), meshlet 1 the four skirts (72 corners, 64 tris).
[Tag]
struct TerrainMesh : IGeometry
{
    static uint meshlets(Entity e) { return 2; }
    static uint2 counts(Entity e, uint m) { return m == 0 ? uint2(81, 128) : uint2(72, 64); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        Eye eye = eyeOn(float2(1920, 1080));
        uint ring;
        float2 lo = patchCorner(world.get<TerrainPatch>(e).patch, ring, eye.position.xz);
        float side = patchSide(ring);
        float3 p, n;
        if (m == 0)
            terrainPoint(lo, side, ring, uint2(k % 9, k / 9), p, n);
        else
        {
            bool low = k >= 36;
            uint q = low ? k - 36 : k;
            uint edge = q / 9, j = q % 9;
            uint2 g = edge == 0 ? uint2(j, 0) : edge == 1 ? uint2(j, 8) : edge == 2 ? uint2(0, j) : uint2(8, j);
            terrainPoint(lo, side, ring, g, p, n);
            if (low)
                p.y += side * 0.25 + 6;
        }
        MeshVertex v = {};
        v.position = p;
        v.normal = n;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        if (m == 0)
        {
            uint q = t / 2, base = (q / 8) * 9 + q % 8;
            return (t & 1) == 0 ? uint3(base, base + 1, base + 9) : uint3(base + 1, base + 10, base + 9);
        }
        uint edge = t / 16, j = (t % 16) / 2;
        uint a = edge * 9 + j, sa = 36 + a;
        return (t & 1) == 0 ? uint3(a, a + 1, sa) : uint3(a + 1, sa + 1, sa);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Eye eye = eyeOn(float2(1920, 1080));
        uint ring;
        float2 lo = patchCorner(world.get<TerrainPatch>(e).patch, ring, eye.position.xz);
        float side = patchSide(ring);
        if (ring > 0)
        {
            float2 inner = ringMiddle(ring - 1, eye.position.xz);
            float reach = side * 4;
            if (all(lo >= inner - reach) && all(lo + side <= inner + reach))
                return false;
        }
        float2 middle = lo + side * 0.5;
        float3 v = eye.viewed(float3(middle.x, -bakedAt(middle), middle.y));
        float r = side * 0.75 + 300 + side * 0.4;
        return !(v.z < -r || abs(v.x) > v.z * 1.3 + r * 1.6 || abs(v.y) > v.z * 0.8 + r * 1.6);
    }
};

[MeshDraw(shade: terrainSeen, counts: terrainCounts, copies: terrainPatches)]
MeshPart terrainDrawn(MeshPart m) => terrainPatches.drawn(m, clusters, eyeOn(boxSize));
uint2 terrainCounts() => terrainPatches.counts(clusters);
IdTexels terrainSeen(ItemInput i) => terrainPatches.seen(i, clusters);
