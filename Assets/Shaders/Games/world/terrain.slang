// The terrain's mesh: a clipmap round you. Seven rings of 16 x 16 patches, each ring's patches twice the last's
// (32 units a side at your feet, 2048 at the horizon), every patch an 8 x 8 grid of quads with a skirt hanging from
// its edges so the seams between rings never open. A task drops the patches a finer ring already covers and the
// ones out of view; each corner reads the baked height, so the mesh costs a few reads a corner, not the land's noise.

static const uint Rings = 7;
static const uint RingPatches = 256;
static const uint TerrainPatches = 1792;           // Rings * RingPatches, as a number the CPU sizes by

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

uint terrainShows()
{
    Eye eye = eyeOn(float2(1920, 1080));
    uint ring;
    float2 lo = patchCorner(copy, ring, eye.position.xz);
    float side = patchSide(ring);
    if (ring > 0)
    {
        float2 inner = ringMiddle(ring - 1, eye.position.xz);
        float reach = side * 4;
        if (all(lo >= inner - reach) && all(lo + side <= inner + reach))
            return 0;
    }
    float2 middle = lo + side * 0.5;
    float3 v = eye.viewed(float3(middle.x, -bakedAt(middle), middle.y));
    float r = side * 0.75 + 300 + side * 0.4;
    return v.z < -r || abs(v.x) > v.z * 1.3 + r * 1.6 || abs(v.y) > v.z * 0.8 + r * 1.6 ? 0 : 1;
}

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

[MeshDraw(117, 192, shade: groundLook, task: terrainShows, copies: TerrainPatches)]
MeshPart terrain(MeshPart m)
{
    Eye eye = eyeOn(boxSize);
    uint ring;
    float2 lo = patchCorner(copy, ring, eye.position.xz);
    float side = patchSide(ring);
    uint k = min(m.thread, 116u);
    float3 p, n;
    if (k < 81)
        terrainPoint(lo, side, ring, uint2(k % 9, k / 9), p, n);
    else
    {
        uint e = k - 81, edge = e / 9, j = e % 9;
        uint2 g = edge == 0 ? uint2(j, 0) : edge == 1 ? uint2(j, 8) : edge == 2 ? uint2(0, j) : uint2(8, j);
        terrainPoint(lo, side, ring, g, p, n);
        p.y += side * 0.25 + 6;
    }
    m.seen(p, n, eye);

    uint t = min(m.thread, 191u);
    if (t < 128)
    {
        uint q = t / 2, base = (q / 8) * 9 + q % 8;
        m.triangle = (t & 1) == 0 ? uint3(base, base + 1, base + 9) : uint3(base + 1, base + 10, base + 9);
    }
    else
    {
        uint s = t - 128, edge = s / 16, j = (s % 16) / 2;
        uint a = edge == 0 ? j : edge == 1 ? 72 + j : edge == 2 ? j * 9 : j * 9 + 8;
        uint b = edge == 0 ? j + 1 : edge == 1 ? 73 + j : edge == 2 ? (j + 1) * 9 : (j + 1) * 9 + 8;
        uint sa = 81 + edge * 9 + j;
        m.triangle = (s & 1) == 0 ? uint3(a, b, sa) : uint3(b, sa + 1, sa);
    }
    return m;
}
