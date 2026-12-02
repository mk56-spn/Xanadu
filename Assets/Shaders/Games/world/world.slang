// The world: 16384 units across (±8192, y down, 1 unit about 3 cm; you stand 56 tall), a river winding west to east
// out of a mountain tarn and over a waterfall, rolling farmland and forest between, mountains closing it round.
//
// The land is baked once into [Cached] images (`baseHeight`, then `height` with the plots, paths and town flattened
// into it, and `marks` saying what lies on the ground), 8 units a texel. Everything after reads those: the terrain's
// mesh, walking, the trees and the grass, the frame. Open it with: ./run.sh shaders --open=Games/world
import xanadu;
import ui.input;
import ui.screen;
import ui.rect;

static const float WorldHalf = 8192;
static const uint MapTexels = 2048;
static const float TexelSide = 8;                  // WorldHalf * 2 / MapTexels

/// The world to make: every seed lays out other land, other villages and other roads.
[Default(7)] uniform int worldSeed;

/// A number 0..1 for thing `thing`, roll `salt` of this world.
float rolled(uint thing, uint salt) => random(uint3(uint(max(worldSeed, 0)) + 1u, thing, salt));

/// The world (its seed + 1) the land is planted for, once the last planting pass (plantRocks) has run; 0 before.
/// Each kind of entity made from the plan keeps its own stamp of the world it was made for, and makes itself again
/// when this moves on.
[Cached] Stored<uint> planted;

// ---- The river ------------------------------------------------------------------------------------------------------
//
// It runs along x from the tarn at RiverStart to the world's east edge, meandering in z. Its surface steps down at the
// waterfall, so the water level is a function of x alone.

static const float RiverStart = -6300;
static const float TarnLevel = 1500;               // the mountain lake, high up
static const float SeaLevel = 140;                 // where the river leaves the world, east
static const float2 Tarn = float2(-6700, -2400);   // the mountain lake the river leaves
static const float TarnRadius = 820;
static const uint Falls = 4;
/// Where the river steps down (x) and by how much: a rapid out of the tarn, a cascade, the great falls, a weir.
static const float4 FallAt = float4(-5400, -3900, -1700, 2300);
static const float4 FallDrop = float4(170, 230, 330, 90);
static const float FallX = -1700;                  // the great waterfall

/// How far the river's middle sits in z at `x`.
float riverZ(float x)
{
    float s = rolled(1, 1) * 6;
    return 1500 * sin(x / 2700 + s) + 520 * sin(x / 1010 + s * 2.1) + 170 * sin(x / 430 + s * 3.7) - 900;
}

/// Half its width at `x`: narrow out of the tarn, broad by the east edge.
float riverHalf(float x) => 80 + 80 * saturate((x - RiverStart) / 14000);

/// Its surface's altitude at `x` (up is positive): it only ever runs downhill, a gentle fall west to east between
/// the steps of the falls, each step `soft` units wide (12 at the falls themselves; land further off takes them as
/// slopes).
float waterAt(float x, float soft = 12)
{
    if (x < RiverStart)
        return TarnLevel;
    float drops = FallDrop.x + FallDrop.y + FallDrop.z + FallDrop.w;
    float run = TarnLevel - SeaLevel - drops;
    float level = TarnLevel - run * saturate((x - RiverStart) / (WorldHalf - RiverStart));
    for (uint k = 0; k < Falls; k++)
        level -= FallDrop[k] * smoothstep(FallAt[k] - soft, FallAt[k] + soft, x);
    return level;
}

/// How far `xz` is from the river's middle (across it), and the tarn as part of it.
float fromRiver(float2 xz)
{
    float slope = (riverZ(xz.x + 20) - riverZ(xz.x - 20)) / 40;
    float across = abs(xz.y - riverZ(xz.x)) / sqrt(1 + slope * slope);
    float river = xz.x < RiverStart - 200 ? 1e5 : across - riverHalf(xz.x);
    float tarn = length(xz - Tarn) - TarnRadius;
    // The tarn spills into the river's head.
    float2 spill = float2(RiverStart - 200, riverZ(RiverStart - 200));
    float2 along = xz - Tarn, way = spill - Tarn;
    float t = saturate(dot(along, way) / dot(way, way));
    float channel = length(along - way * t) - 90;
    return min(min(river, tarn), channel);
}

/// The water's altitude at `xz` if there is water there, else a long way down.
float waterLevel(float2 xz) => fromRiver(xz) < 40 ? (length(xz - Tarn) < TarnRadius + 200 || xz.x < RiverStart ? TarnLevel : waterAt(xz.x)) : -1e5;

/// Which way the water runs at `xz`, on the ground (x, z).
float2 flowAt(float2 xz)
{
    if (xz.x < RiverStart)
        return normalize(float2(RiverStart - 200, riverZ(RiverStart - 200)) - Tarn) * 0.3;
    float slope = (riverZ(xz.x + 20) - riverZ(xz.x - 20)) / 40;
    return normalize(float2(1, slope));
}

// ---- Where the big things stand -------------------------------------------------------------------------------------

static const float CragTop = 1750;

/// The town's square, on the north bank.
float2 townAt() { float x = 2900 + (rolled(3, 1) - 0.5) * 900; return float2(x, riverZ(x) + 1750); }

/// The castle on its crag, past the town.
float2 castleAt() => townAt() + float2(1300 + rolled(3, 2) * 500, 1500);

// ---- The land before anything is built on it -------------------------------------------------------------------------

/// The altitude of the land at `xz` (up is positive), from noise: farmland, hills, the mountains round the edge, the
/// river's valley and the tarn's bowl.
float landAt(float2 xz)
{
    float2 s = float2(rolled(2, 1), rolled(2, 2)) * 400;
    float2 q = xz + s;
    float broad = noise.fbm(q / 7000, 3) * 900;
    float hills = pow(noise.fbm(q / 2100 + 3.1, 5), 1.6) * 1100;
    float edge = smoothstep(4800, 7900, max(abs(xz.x), abs(xz.y)));
    float range = smoothstep(0.45, 0.72, noise.fbm(q / 5200 + 9.7, 3)) * 0.8 + edge;
    float peaks = pow(noise.ridged(q / 3600, 4), 1.7) * 2900 * saturate(range);
    // The west rises into the massif that holds the tarn.
    float massif = smoothstep(-1200, -6600, xz.x) * (1250 + 500 * noise.fbm(q / 1600 + 4.2, 3));
    float alt = 260 + broad + hills + peaks + massif;

    // The castle's crag: sheer on three sides, a long slope up from the town's side.
    float2 toCrag = xz - castleAt();
    float r = length(toCrag);
    float gentle = smoothstep(0.2, 0.8, dot(normalize(toCrag + 1e-3), normalize(townAt() - castleAt())));
    float terraces = floor(noise.perlin(xz / 90) * 4) * 18;
    float crag = CragTop - max(r - 430, 0) * lerp(1.9, 0.33, gentle) - terraces * step(430, r) * (1 - gentle);
    alt = max(alt, crag);

    // The river's valley: a flat floodplain a little over the water, the bed under it.
    float away = fromRiver(xz);
    bool tarn = length(xz - Tarn) < TarnRadius + 400 || xz.x < RiverStart;
    float water = tarn ? TarnLevel : waterAt(xz.x);
    float plain = (tarn ? TarnLevel : waterAt(xz.x, 12 + max(away, 0) * 0.9)) + 18 + max(away, 0) * 0.22;
    float valley = smoothstep(0, 1300, away);
    alt = lerp(plain, max(alt, plain), valley);
    if (away < 0)
        alt = water - 18 - 40 * saturate(-away / 60);
    else if (away < 30)
        alt = lerp(water - 18, alt, away / 30);
    return alt;
}

// ---- The baked maps -------------------------------------------------------------------------------------------------

// Lists, not images: every stage reaches a list, the mesh stages too.
static const uint MapCount = MapTexels * MapTexels;
[Cached] [Size(MapCount)] List<float> baseHeight;
[Cached] [Size(MapCount)] List<float> height;
/// Four bytes: road, cobbles, trodden yard, field (0 none, else the field's crop + 1, over 8).
[Cached] [Size(MapCount)] List<uint> marks;

uint mapIndex(int2 t) { uint2 c = uint2(clamp(t, int2(0), int2(int(MapTexels) - 1))); return c.y * MapTexels + c.x; }

uint packMarks(float4 m) { uint4 b = uint4(round(saturate(m) * 255)); return b.x | (b.y << 8) | (b.z << 16) | (b.w << 24); }
float4 unpackMarks(uint u) => float4(u & 255u, (u >> 8) & 255u, (u >> 16) & 255u, u >> 24) / 255;

/// The texel a world point falls in, as a float (texel centres at .5).
float2 texelOf(float2 xz) => (xz + WorldHalf) / TexelSide;

/// The world point at the middle of texel `t`.
float2 worldOf(uint2 t) => (float2(t) + 0.5) * TexelSide - WorldHalf;

float heightTexel(int2 t) => height[mapIndex(t)];

/// The baked altitude at `xz`, read between texels.
float bakedAt(float2 xz)
{
    // Past the map's edge the ranges carry on: the border's height, climbing into wild ridges the further out.
    float beyond = length(max(abs(xz) - (WorldHalf - 24), float2(0)));
    if (beyond > 0)
    {
        float2 edge = clamp(xz, -(WorldHalf - 24), WorldHalf - 24);
        float rim = bakedInside(edge);
        float wild = pow(noise.ridged(xz / 3400 + 17.3, 4), 1.6) * 2600 + noise.fbm(xz / 1500, 3) * 500;
        return lerp(rim, max(rim, 900) + wild, smoothstep(0, 1800, beyond)) + beyond * 0.12;
    }
    return bakedInside(xz);
}

float bakedInside(float2 xz)
{
    float2 p = texelOf(xz) - 0.5;
    int2 a = int2(floor(p));
    float2 f = p - float2(a);
    return lerp(lerp(heightTexel(a), heightTexel(a + int2(1, 0)), f.x), lerp(heightTexel(a + int2(0, 1)), heightTexel(a + int2(1, 1)), f.x), f.y);
}

/// What lies on the ground at `xz`, read between texels.
float4 marksAt(float2 xz)
{
    float2 p = texelOf(xz) - 0.5;
    int2 a = int2(floor(p));
    float2 f = p - float2(a);
    float4 m00 = unpackMarks(marks[mapIndex(a)]), m10 = unpackMarks(marks[mapIndex(a + int2(1, 0))]);
    float4 m01 = unpackMarks(marks[mapIndex(a + int2(0, 1))]), m11 = unpackMarks(marks[mapIndex(a + int2(1, 1))]);
    float4 m = lerp(lerp(m00, m10, f.x), lerp(m01, m11, f.x), f.y);
    // The field's crop is a label, not an amount: take the nearest texel's.
    m.a = f.x + f.y < 1 ? m00.a : m11.a;
    return m;
}

/// The ground's fine relief: a few units of bumps, none on roads, yards or cobbles.
float reliefAt(float2 xz, float4 m)
{
    float flat = saturate(max(max(m.r, m.g), m.b) * 1.5);
    return ((noise.perlin(xz / 41) - 0.5) * 7 + (noise.perlin(xz / 13 + 7.7) - 0.5) * 2.5) * (1 - flat);
}

/// The ground's altitude at `xz`, as walked on and drawn up close.
float altitudeAt(float2 xz) => bakedAt(xz) + reliefAt(xz, marksAt(xz));

/// The ground's world y (down is positive) at `xz`.
float groundY(float2 xz) => -altitudeAt(xz);

/// The ground's normal at `xz` (y down), `step` units across.
float3 groundNormal(float2 xz, float step)
{
    float l = bakedAt(xz - float2(step, 0)), r = bakedAt(xz + float2(step, 0));
    float b = bakedAt(xz - float2(0, step)), f = bakedAt(xz + float2(0, step));
    return normalize(float3(l - r, -2 * step, b - f));
}

[Pass(256, over: MapTexels * MapTexels)]
void bakeLand(uint i)
{
    baseHeight[i] = landAt(worldOf(uint2(i % MapTexels, i / MapTexels)));
}
