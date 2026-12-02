// Sculpted Quake-style perimeter walls and architectural trim: recessed bays, battered beveled pilasters, stepped
// plinths and capitals, upper arch lintels, outdoor battlements / indoor ceiling ribs, corner towers, and wall sconces
// holding each of the 32 torches. Built into `arch` once a frame so both the G-buffer (`walls`) and the stencil shadow
// volume pass (`shadows.slang`) share the exact same geometry.

static const uint ArchBays = 32;            // 8 bays per side x 4 walls
static const uint MostArch = 256;           // 208 perimeter wall pieces + 32 outer City skyscrapers + spare

// Shape kinds for lofted architectural geometry (shared with render.slang's `emitLoft`).
static const uint ShapeBox = 0;             // sharp chamfered block
static const uint ShapeOctagon = 1;         // octagonal column / trunk
static const uint ShapeButtress = 2;        // battered (wider at base, tapered up) wall pilaster
static const uint ShapeCorbel = 3;          // inverted taper (wider at top, overhanging capital / sconce)

struct ArchPiece
{
    float3 lo;
    uint look;
    float3 hi;
    uint shape;
    float bevel;
    float yBevel;
    uint castsShadow;       // 1: casts hardware stencil shadow volumes
    uint pad;
};

[Size(MostArch)] List<ArchPiece> arch;

ArchPiece archGone()
{
    ArchPiece a = { float3(1e6), Gone, float3(-1e6), ShapeBox, 0, 0, 0, 0 };
    return a;
}

ArchPiece archMade(float3 lo, float3 hi, uint look, uint shape, float bevel, float yBevel, uint castsShadow)
{
    ArchPiece a = { min(lo, hi), look, max(lo, hi), shape, bevel, yBevel, castsShadow, 0 };
    return a;
}

/// Converts a wall-local box (along the wall, y down, depth inward from `Inside`) into world space for side `side`.
/// `side`: 0 = -X wall, 1 = +X wall, 2 = -Z wall, 3 = +Z wall.
/// `dIn` is how far inside the arena from `Inside` (+dIn = inward, -dIn = recessed outward).
ArchPiece wallLocal(uint side, float a0, float a1, float y0, float y1, float dBack, float dFront,
    uint look, uint shape, float bevel, float yBevel, uint castsShadow)
{
    float3 p0, p1;
    if (side == 0)
    {
        p0 = float3(-Inside + dBack, y0, a0);
        p1 = float3(-Inside + dFront, y1, a1);
    }
    else if (side == 1)
    {
        p0 = float3(Inside - dFront, y0, a0);
        p1 = float3(Inside - dBack, y1, a1);
    }
    else if (side == 2)
    {
        p0 = float3(a0, y0, -Inside + dBack);
        p1 = float3(a1, y1, -Inside + dFront);
    }
    else
    {
        p0 = float3(a0, y0, Inside - dFront);
        p1 = float3(a1, y1, Inside - dBack);
    }
    return archMade(p0, p1, look, shape, bevel, yBevel, castsShadow);
}

/// Accent trim material for a biome's pilasters, cornices, arches, and sconces.
uint trimLook(uint bi) => uint[7](Pillar, Ice, Sandstone, Obsidian, Stone, Concrete, Concrete)[bi];
uint metalLook(uint bi) => uint[7](Plate, SnowRock, Clay, Obsidian, MossRock, RustedIron, RustedIron)[bi];

ArchPiece archAt(uint i)
{
    uint bi = biomeNow();
    bool outdoor = bi == Snow || bi == Desert || bi == Meadow || bi == City;
    uint wLook = wall(bi);
    uint tLook = trimLook(bi);
    uint mLook = metalLook(bi);

    // 0..3: Recessed outer perimeter back-walls (32 units behind `Inside`, giving deep architectural bays).
    if (i < 4)
        return wallLocal(i, -Inside - 48, Inside + 48, Ceiling, 0, -76, -30, wLook, ShapeBox, 0, 0, 0);

    // 4..7: Lower perimeter plinth / baseboard running along the bottom of every wall.
    if (i < 8)
    {
        uint side = i - 4;
        return wallLocal(side, -Inside - 28, Inside + 28, -36, 0, -32, 6, tLook, ShapeButtress, 5, 6, 0);
    }

    // 8..11: Mid-wall horizontal stringcourse / rusted drainage pipe running along the walls.
    if (i < 12)
    {
        uint side = i - 8;
        float y = bi == Desert ? -220 : bi == Sewer ? -190 : -248;
        return wallLocal(side, -Inside - 24, Inside + 24, y - 16, y, -32, bi == Sewer ? 12 : -4, mLook, bi == Sewer ? ShapeOctagon : ShapeBox, 5, 4, 0);
    }

    // 12..15: Monumental octagonal corner towers at (+-Inside, +-Inside).
    if (i < 16)
    {
        uint c = i - 12;
        float sx = (c & 1) != 0 ? 1 : -1;
        float sz = (c & 2) != 0 ? 1 : -1;
        float3 centre = float3(sx * (Inside - 10), 0, sz * (Inside - 10));
        float r = 54;
        float topY = outdoor ? Ceiling - 34 : Ceiling;
        return archMade(centre + float3(-r, topY, -r), centre + float3(r, 0, r), tLook, ShapeOctagon, 26, 7, 1);
    }

    uint k = i - 16;
    // 16..47: 32 Flanking battered wall pilasters (between the 8 bays on each of the 4 walls, 300-unit spacing).
    if (k < 32)
    {
        uint side = k / 8, n = k % 8;
        float along = -1200 + float(n) * 300;
        float halfW = bi == Desert ? 28 : bi == Sewer ? 26 : 24;
        float depth = bi == Lava || bi == Sewer ? 24 : 20;
        return wallLocal(side, along - halfW, along + halfW, Ceiling + 32, -30, -32, depth, tLook, ShapeButtress, 7, 5, 1);
    }
    k -= 32;

    // 48..79: 32 Stepped pilaster plinth bases.
    if (k < 32)
    {
        uint side = k / 8, n = k % 8;
        float along = -1200 + float(n) * 300;
        return wallLocal(side, along - 34, along + 34, -44, 0, -32, 30, mLook, ShapeButtress, 8, 6, 0);
    }
    k -= 32;

    // 80..111: 32 Overhanging pilaster capitals / corbels.
    if (k < 32)
    {
        uint side = k / 8, n = k % 8;
        float along = -1200 + float(n) * 300;
        return wallLocal(side, along - 34, along + 34, Ceiling, Ceiling + 46, -32, 32, mLook, ShapeCorbel, 8, 6, 1);
    }
    k -= 32;

    // 112..143: 32 Upper bay arch lintels / cornice headers bridging each 300-unit bay.
    if (k < 32)
    {
        uint side = k / 8, n = k % 8;
        float along = -1050 + float(n) * 300;
        float drop = bi == Hall || bi == Sewer ? 62 : bi == Lava ? 52 : 42;
        return wallLocal(side, along - 146, along + 146, Ceiling, Ceiling + drop, -32, 18, tLook, ShapeCorbel, 6, 7, 1);
    }
    k -= 32;

    // 144..175: 32 Wall torch sconces / industrial lamp cages right under every wall lamp (y = -180).
    if (k < 32)
    {
        uint side = k / 8, n = k % 8;
        float along = -1050 + float(n) * 300;
        return wallLocal(side, along - 14, along + 14, -172, -142, -32, 26, mLook, ShapeCorbel, 5, 4, 0);
    }
    k -= 32;

    // 176..207: Outdoor battlements / rooftop HVAC vents along the top skyline, OR indoor ribbed ceiling beams!
    if (k < 32)
    {
        if (outdoor)
        {
            uint side = k / 8, n = k % 8;
            float along = -1050 + float(n) * 300;
            float merlonH = bi == City ? 28 + 32 * frac(sin(float(k) * 7.3) * 43.1)
                : bi == Snow ? 48 + 16 * sin(float(n) * 2.1 + float(side)) : bi == Desert ? 42 : 34;
            float merlonW = bi == City ? 84 : bi == Desert ? 74 : 62;
            uint topLook = bi == City ? ((k & 1) == 0 ? Concrete : RustedIron) : wLook;
            return wallLocal(side, along - merlonW, along + merlonW, Ceiling - merlonH, Ceiling + 4, -32, 16, topLook, ShapeBox, 6, 5, 1);
        }
        else
        {
            // Indoor Hall, Lava, & Sewer: 10 monumental ribbed ceiling vaults spanning X and Z!
            if (k < 5)
            {
                float z = -960 + float(k) * 480;
                return archMade(float3(-Inside, Ceiling, z - 28), float3(Inside, Ceiling + 38, z + 28), tLook, ShapeCorbel, 6, 7, 1);
            }
            if (k < 10)
            {
                float x = -960 + float(k - 5) * 480;
                return archMade(float3(x - 28, Ceiling, -Inside), float3(x + 28, Ceiling + 38, Inside), tLook, ShapeCorbel, 6, 7, 1);
            }
            return archGone();
        }
    }
    k -= 32;

    // 208..239: Grimy City industrial skyline — 32 soot-blackened tenements, factories, and smokestacks!
    if (k < 32 && bi == City)
    {
        uint side = k / 8, n = k % 8;
        float along = -1120 + float(n) * 320 + (random(float2(k, mapSeed())) - 0.5) * 60;
        bool stack = (k % 5) == 0;
        float halfW = stack ? 26 + random(float2(k + 33, mapSeed())) * 18 : 96 + random(float2(k + 33, mapSeed())) * 76;
        float tall = stack ? 960 + random(float2(k + 71, mapSeed())) * 340 : 620 + random(float2(k + 71, mapSeed())) * 480;
        float depthBack = -340 - random(float2(k + 19, mapSeed())) * 180;
        float depthFront = -84 - random(float2(k + 51, mapSeed())) * 55;
        uint bLook = stack ? RustedIron : ((k % 3) == 0 ? Concrete : Tenement);
        uint bShape = stack ? ShapeOctagon : ShapeBox;
        return wallLocal(side, along - halfW, along + halfW, -tall, 0, depthBack, depthFront, bLook, bShape, 8, 6, 0);
    }

    return archGone();
}

[Pass(over: MostArch)]
void buildWalls(uint i)
{
    // Resident in VRAM: only rebuild when the solved world key changes!
    if (vramWorld.archLoadedKey == vramWorld.loadedKey)
        return;
    arch[i] = archAt(i);
}

[Pass(1, groups: 1)]
void finishWalls(uint i)
{
    if (vramWorld.archLoadedKey == vramWorld.loadedKey)
        return;
    uint count = 0u;
    for (uint k = 0; k < MostArch; k++)
        if (arch[k].look != Gone)
            count++;
    WorldBuffer w = vramWorld;
    w.activeArch = count;
    w.archLoadedKey = w.loadedKey;
    vramWorld = w;
}

// ---- Shared 4-ring chamfered/octagonal loft geometry (112 corners, 60 triangles) ------------------------------------

/// XZ corner `side` (0..7) of a chamfered rectangle with half-extents `h` and corner chamfer `b`.
float2 loftXz(uint side, float2 h, float b)
{
    float ix = max(h.x - b, 0.01), iz = max(h.y - b, 0.01);
    float2 pts[8] = {
        float2( ix, -h.y), float2( h.x, -iz),
        float2( h.x,  iz), float2( ix,  h.y),
        float2(-ix,  h.y), float2(-h.x,  iz),
        float2(-h.x, -iz), float2(-ix, -h.y)
    };
    return pts[side & 7];
}

/// Ring `r` (0 = top .. 3 = bottom) world position for corner `side` (0..7).
float3 loftPoint(float3 lo, float3 hi, uint shape, float bevel, float yBevel, uint r, uint side)
{
    float3 mid = (lo + hi) * 0.5;
    float3 h = max((hi - lo) * 0.5, float3(0.5));
    float yb = min(yBevel, h.y * 0.42);
    float b = shape == ShapeOctagon ? min(h.x, h.z) * 0.5858 : min(bevel, min(h.x, h.z) * 0.8);

    float ys[4] = { lo.y, lo.y + yb, hi.y - yb, hi.y };
    float y = ys[r];

    float topS = shape == ShapeButtress ? 0.78 : shape == ShapeCorbel ? 1.12 : 1.0;
    float botS = shape == ShapeButtress ? 1.12 : shape == ShapeCorbel ? 0.72 : 1.0;
    float fracY = saturate((y - lo.y) / max(hi.y - lo.y, 1.0));
    float scale = lerp(topS, botS, fracY);

    float inset = (r == 0 || r == 3) ? min(yb * 0.85, min(h.x, h.z) * 0.45) : 0.0;
    float2 rh = max(h.xz * scale - float2(inset), float2(0.5));
    float rb = min(b * scale, min(rh.x, rh.y) * 0.85);
    float2 xz = loftXz(side, rh, rb);
    return float3(mid.x + xz.x, y, mid.z + xz.y);
}

/// Emits a 4-ring chamfered/octagonal loft (112 corners, 60 triangles) into MeshPart `m`.
MeshPart emitLoft(MeshPart m, float3 lo, float3 hi, uint shape, float bevel, float yBevel, bool smoothRadial)
{
    uint k = min(m.thread, 111u);
    float3 p, n;
    if (k < 96u)
    {
        uint q = k / 4u, c = k % 4u;
        uint band = q / 8u, side = q % 8u, nextSide = (side + 1u) & 7u;
        float3 p00 = loftPoint(lo, hi, shape, bevel, yBevel, band, side);
        float3 p10 = loftPoint(lo, hi, shape, bevel, yBevel, band, nextSide);
        float3 p01 = loftPoint(lo, hi, shape, bevel, yBevel, band + 1u, side);
        float3 p11 = loftPoint(lo, hi, shape, bevel, yBevel, band + 1u, nextSide);
        p = c == 0u ? p00 : c == 1u ? p10 : c == 2u ? p01 : p11;
        float3 crossN = cross(p01 - p00, p10 - p00);
        if (dot(crossN, crossN) > 1e-6)
            n = normalize(crossN);
        else
        {
            float2 e = p10.xz - p00.xz;
            n = normalize(float3(e.y, 0.0, -e.x) + float3(1e-6, 0, 0));
        }
        if (smoothRadial && band == 1u)
        {
            float2 radial = p.xz - (lo.xz + hi.xz) * 0.5;
            if (dot(radial, radial) > 1e-4)
                n = normalize(lerp(n, float3(normalize(radial).x, 0.0, normalize(radial).y), 0.75));
        }
    }
    else if (k < 104u)
    {
        p = loftPoint(lo, hi, shape, bevel, yBevel, 0u, k - 96u);
        n = float3(0, -1, 0);
    }
    else
    {
        p = loftPoint(lo, hi, shape, bevel, yBevel, 3u, k - 104u);
        n = float3(0, 1, 0);
    }
    m.seen(p, n, eyeOn(boxSize));

    uint t = min(m.thread, 59u);
    if (t < 48u)
    {
        uint q = t / 2u, first = q * 4u;
        m.triangle = (t & 1u) == 0u ? uint3(first, first + 2u, first + 1u) : uint3(first + 1u, first + 2u, first + 3u);
    }
    else if (t < 54u)
    {
        uint j = t - 48u;
        m.triangle = uint3(96u, 96u + j + 1u, 96u + j + 2u);
    }
    else
    {
        uint j = t - 54u;
        m.triangle = uint3(104u, 104u + j + 2u, 104u + j + 1u);
    }
    return m;
}

uint2 wallCounts() => arch[copy].look != Gone ? uint2(112, 60) : uint2(0);

[MeshDraw(112, 60, shade: wallLook, counts: wallCounts, copies: MostArch)]
MeshPart walls(MeshPart m)
{
    ArchPiece a = arch[copy];
    return emitLoft(m, a.lo, a.hi, a.shape, a.bevel, a.yBevel, a.shape == ShapeOctagon);
}

GBuffer wallLook(ItemInput i)
{
    GBuffer g;
    ArchPiece a = arch[copy];
    float3 baseN = normalize(i.normal);
    float3 n = surfaceNormal(a.look, i.world, baseN);
    g.albedo = surface(a.look, i.world, baseN);
    g.normal = float4(n, glowOf(a.look, i.world, baseN, a.lo, a.hi));
    g.world = float4(i.world, 1);
    return g;
}
