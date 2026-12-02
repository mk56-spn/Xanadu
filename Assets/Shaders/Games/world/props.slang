// The small things that make a place lived in: a picket fence round every cottage's yard with a gap for the gate
// in front of its door, haystacks standing in the wheat and stubble fields, and the windmill's four sails turning
// slowly in the wind, lattice frames with their canvas half furled.

static const float FenceOut = 45;                   // how far the fence stands out from the walls
static const float FenceTall = 40;
static const float GateHalf = 24;
static const uint FenceRuns = 12;                   // a house: four sides, three runs a side
static const uint FenceChunks = 768;                // MostHouses * FenceRuns
static const uint StacksEach = 5;
static const uint Stacks = 160;                     // MostFields * StacksEach

bool fenced(House h) => h.style == Cottage || h.style == Hut;

/// Side `side`'s fence line: where it starts, the way it runs and how long it is, and which way is out.
void fenceSide(House h, uint side, out float2 start, out float2 way, out float span, out float2 outward)
{
    float2 e = h.extent + FenceOut;
    outward = -inwardOf(side);
    bool alongZ = side < 2;
    way = alongZ ? float2(0, 1) : float2(1, 0);
    span = alongZ ? e.y * 2 : e.x * 2;
    start = h.at + outward * (alongZ ? e.x : e.y) - way * span * 0.5;
}

/// Whether a point `u` along side `side` falls in the gate.
bool inGate(House h, uint side, float u, float span) => side == h.door && abs(u - span * 0.5) < GateHalf;

// ---- Fences ------------------------------------------------------------------------------------------------------------

Stored<uint> fencesMade;                            // the world (`planted`) the entities were made for

/// One third-of-a-side picket fence run round a cottage or hut.
[Component]
struct FenceRun
{
    uint chunk;
};

/// The material yard fences are: painted or weathered timber planks, mossy at the foot.
[Tag] struct TimberFence {};

/// Corner `c` (0..7) of a box from `a` to `b` along the ground, `lo..hi` above it, `depth` either side of the line.
float3 railCorner(float2 a, float2 b, float2 outward, float lo, float hi, float depth, uint c)
{
    float2 xz = ((c & 1) != 0 ? b : a) + outward * ((c & 4) != 0 ? depth : -depth);
    float alt = altitudeAt(xz) + ((c & 2) != 0 ? hi : lo);
    return float3(xz.x, -alt, xz.y);
}

uint3 boxTri(uint first, uint t)
{
    static const uint3 Faces[12] = {
        uint3(0, 1, 3), uint3(0, 3, 2), uint3(4, 6, 7), uint3(4, 7, 5),
        uint3(0, 2, 6), uint3(0, 6, 4), uint3(1, 5, 7), uint3(1, 7, 3),
        uint3(2, 3, 7), uint3(2, 7, 6), uint3(0, 4, 5), uint3(0, 5, 1)
    };
    return first + Faces[t];
}

[System(Init, over: FenceChunks)]
void makeFences(uint chunk)
{
    if (planted == 0 || fencesMade == planted)
        return;
    uint k = chunk / FenceRuns;
    if (k >= plan.houses || !fenced(houses[k]))
        return;
    Entity e = world.spawn();
    world.set(e, FenceRun(chunk));
    world.tag<PicketFence>(e);
    world.material<TimberFence>(e);
}

[System(Init)]
void unmakeFences(Entity e, FenceRun f)
{
    if (planted != 0 && fencesMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeFences(uint i) => fencesMade = planted;

/// A picket fence run's shape: meshlet 0 is the eight pickets (80 corners, 112 tris), meshlet 1 the rails (32, 48).
[Tag]
struct PicketFence : IGeometry
{
    static uint meshlets(Entity e) { return 2; }
    static uint2 counts(Entity e, uint m) { return m == 0 ? uint2(80, 112) : uint2(32, 48); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        uint chunk = world.get<FenceRun>(e).chunk;
        House h = houses[chunk / FenceRuns];
        uint run = chunk % FenceRuns, side = run / 3, third = run % 3;
        float2 start, way, outward;
        float span;
        fenceSide(h, side, start, way, span, outward);
        float u0 = span * float(third) / 3, u1 = span * float(third + 1) / 3;
        MeshVertex v = {};
        if (m == 0)
        {
            // Eight pickets, each a pointed plank: a pentagon front and back.
            uint j = k / 10, c = k % 10;
            float u = lerp(u0, u1, (float(j) + 0.5) / 8);
            float2 at = start + way * u;
            float give = (random(float2(chunk, j)) - 0.5) * 3;
            float2 face = float2[5](float2(-2.6, -4), float2(2.6, -4), float2(2.6, FenceTall + give), float2(0, FenceTall + 5 + give), float2(-2.6, FenceTall + give))[c % 5];
            float2 xz = at + way * face.x + outward * (c < 5 ? 1.1 : -1.1);
            if (inGate(h, side, u, span))
                face.y = -6;                            // no picket in the gate
            v.position = float3(xz.x, -(altitudeAt(at) + face.y), xz.y);
            v.u = random(float2(chunk, j));
        }
        else
        {
            // Two rails, low and high, behind the pickets; split round the gate.
            uint r = k / 8, c = k % 8;
            float g0 = span * 0.5 - GateHalf, g1 = span * 0.5 + GateHalf;
            bool gated = side == h.door && u0 < g1 && u1 > g0;
            bool second = (r & 1) != 0;
            float a = u0, b = u1;
            if (gated)
            {
                a = second ? max(g1, u0) : u0;
                b = second ? u1 : min(g0, u1);
            }
            else if (second)
                b = a;
            float lo = r < 2 ? 12 : 30;
            v.position = railCorner(start + way * a, start + way * max(b, a), outward, lo, lo + 3.5, -1.1 - 1.6 * ((c & 4) != 0 ? 0 : 1), c);
            v.u = 0.5;
        }
        v.normal = float3(outward.x, 0, outward.y);
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        if (m == 0)
        {
            uint j = t / 14, f = t % 14, b = j * 10;
            static const uint3 Picket[14] = {
                uint3(0, 1, 2), uint3(0, 2, 4), uint3(4, 2, 3),
                uint3(5, 7, 6), uint3(5, 9, 7), uint3(9, 8, 7),
                uint3(0, 5, 6), uint3(0, 6, 1), uint3(1, 6, 7), uint3(1, 7, 2),
                uint3(2, 7, 8), uint3(2, 8, 3), uint3(3, 8, 9), uint3(3, 9, 4)
            };
            return b + Picket[f];
        }
        return boxTri((t / 12) * 8, t % 12);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        House h = houses[world.get<FenceRun>(e).chunk / FenceRuns];
        return inView(float3(h.at.x, -h.alt, h.at.y), length(h.extent) + FenceOut + 40, 5000);
    }
};

[MeshDraw(shade: fenceSeen, counts: fenceCounts, copies: yardFences)]
MeshPart fenceDrawn(MeshPart m) => yardFences.drawn(m, clusters, eyeOn(boxSize));
uint2 fenceCounts() => yardFences.counts(clusters);
IdTexels fenceSeen(ItemInput i) => yardFences.seen(i, clusters);

/// A flat normal from the screen-space slopes of the world point, turned toward the eye.
float3 facetNormal(float3 w)
{
    float3 n = normalize(cross(ddy(w), ddx(w)));
    return dot(n, eyeOn(float2(1)).position - w) < 0 ? -n : n;
}

/// Yard fences: the G-buffer at the pixels showing them.
[Pixels]
void timberFence(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<TimberFence>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<TimberFence>(clusters);
    if (!p.found)
        return;
    House h = houses[world.get<FenceRun>(p.entity).chunk / FenceRuns];
    float3 w = p.position;
    bool painted = random(float2(h.seed, 61)) < 0.4;
    float grain = noise.perlin(float2((w.x + w.z) / 1.5, w.y / 14));
    float3 c = painted ? float3(0.68, 0.66, 0.6) : lerp(float3(0.27, 0.23, 0.18), float3(0.42, 0.38, 0.32), p.uv.x);
    c *= 0.8 + 0.3 * grain;
    // Weathered and green at the foot.
    float foot = 1 - smoothstep(0, 14, -w.y - altitudeAt(w.xz));
    c = lerp(c, float3(0.16, 0.18, 0.09), foot * 0.6);
    gAlbedo[t.pixel] = float4(c, 7);
    gNormal[t.pixel] = float4(p.facet, 0);
    gWorld[t.pixel] = float4(w, 1);
}

// ---- Haystacks ---------------------------------------------------------------------------------------------------------

/// Haystack `k`: its foot (x, z, ground) and size (0: none).
float4 stackAt(uint k, out float size)
{
    size = 0;
    uint f = k / StacksEach;
    if (f >= plan.fields)
        return float4(0);
    Field fd = fields[f];
    if (fd.crop != Wheat && fd.crop != Stubble)
        return float4(0);
    float3 r = random3(float2(f, k % StacksEach + 40));
    if (r.z < (fd.crop == Stubble ? 0.1 : 0.55))
        return float4(0);
    float2 xz = lerp(fd.lo + 60, fd.hi - 60, r.xy);
    size = 0.8 + 0.4 * random(float2(k, 9));
    return float4(xz.x, xz.y, altitudeAt(xz) - 4, 0);
}

Stored<uint> stacksMade;                           // the world (`planted`) the entities were made for

/// A haystack in a field: where its foot is, how big it is, and which it is (what its straws roll from).
[Component]
struct Haystack
{
    float3 foot;
    float size;
    uint k;
};

/// The material hay is: straw in stalks, damp and dark at the foot.
[Tag] struct Straw {};

/// Every haystack the fields hold an entity, once the land is planted, and again when another world is.
[System(Init, over: Stacks)]
void makeStacks(uint k)
{
    if (planted == 0 || stacksMade == planted)
        return;
    float size;
    float4 s = stackAt(k, size);
    if (size <= 0)
        return;
    Entity e = world.spawn();
    world.set(e, Haystack(float3(s.x, -s.z, s.y), size, k));
    world.tag<Dome>(e);
    world.material<Straw>(e);
}

[System(Init)]
void unmakeStacks(Entity e, Haystack h)
{
    if (planted != 0 && stacksMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeStacks(uint i) => stacksMade = planted;

/// A haystack's shape: a rounded dome of three rings, wide at the shoulder.
[Tag]
struct Dome : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(26, 48); }

    static MeshVertex corner(Entity e, uint m, uint q)
    {
        Haystack h = world.get<Haystack>(e);
        float radius = 34 * h.size, tall = 66 * h.size;
        MeshVertex v = {};
        if (q == 0 || q == 25)
        {
            v.position = h.foot - float3(0, q == 0 ? tall : 0, 0);
            v.normal = float3(0, q == 0 ? -1 : 1, 0);
            return v;
        }
        uint ring = (q - 1) / 8;
        float a = float((q - 1) % 8) * (TAU / 8) + float(ring) * 0.4;
        float up = float3(0.72, 0.4, 0.0)[ring];
        float across = radius * float3(0.62, 0.96, 1.0)[ring] * (0.9 + 0.2 * random(float2(h.k, q)));
        float3 d = float3(cos(a) * across, -up * tall, sin(a) * across);
        v.position = h.foot + d;
        v.normal = normalize(float3(d.x / radius, -0.6 - up, d.z / radius));
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t) { return shellTriangle(t); }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Haystack h = world.get<Haystack>(e);
        return inView(h.foot - float3(0, 30, 0), 60, 6000);
    }
};

[MeshDraw(shade: stackSeen, counts: stackCounts, copies: stacks)]
MeshPart stackDrawn(MeshPart m) => stacks.drawn(m, clusters, eyeOn(boxSize));
uint2 stackCounts() => stacks.counts(clusters);
IdTexels stackSeen(ItemInput i) => stacks.seen(i, clusters);

/// Hay: the G-buffer at the pixels showing it.
[Pixels]
void straw(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<Straw>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<Straw>(clusters);
    if (!p.found)
        return;
    float3 w = p.position;
    float3 n = normalize(p.normal);
    float stalks = noise.perlin(float2((w.x - w.z) / 1.2, w.y / 6)) * 0.6 + noise.perlin(float2((w.x + w.z) / 4, w.y / 2)) * 0.4;
    float3 c = lerp(float3(0.36, 0.29, 0.14), float3(0.6, 0.5, 0.26), stalks);
    float foot = 1 - smoothstep(0, 18, -w.y - altitudeAt(w.xz));
    c = lerp(c, float3(0.22, 0.19, 0.12), foot * 0.7);
    float3 across = normalize(cross(n, float3(0, 1, 0)) + 1e-4);
    gAlbedo[t.pixel] = float4(c, 6);
    gNormal[t.pixel] = float4(normalize(n + across * (stalks - 0.5) * 0.8), 0);
    gWorld[t.pixel] = float4(w, 1);
}

// ---- Bumping into fences and haystacks ---------------------------------------------------------------------------------

bool propsOverlap(float3 lo, float3 hi)
{
    float2 mid = (lo.xz + hi.xz) * 0.5;
    float2 reach = (hi.xz - lo.xz) * 0.5;
    float foot = -hi.y;
    for (uint k = 0; k < plan.houses; k++)
    {
        House h = houses[k];
        if (!fenced(h) || any(abs(mid - h.at) > h.extent + FenceOut + reach + 4))
            continue;
        if (foot > h.alt + 120)
            continue;
        for (uint side = 0; side < 4; side++)
        {
            float2 start, way, outward;
            float span;
            fenceSide(h, side, start, way, span, outward);
            float u = dot(mid - start, way), across = abs(dot(mid - start, outward));
            float along = abs(dot(reach, way)), deep = abs(dot(reach, outward));
            if (across > deep + 2 || u < -along || u > span + along)
                continue;
            if (side == h.door && abs(u - span * 0.5) < GateHalf - along)
                continue;
            if (foot < altitudeAt(clamp(mid, start, start + way * span) + 0) + FenceTall)
                return true;
        }
    }
    for (uint k = 0; k < Stacks; k++)
    {
        float size;
        float4 s = stackAt(k, size);
        if (size > 0 && distance(mid, s.xy) < 30 * size + max(reach.x, reach.y) && foot < s.z + 60 * size)
            return true;
    }
    return false;
}

// ---- The windmill's sails ----------------------------------------------------------------------------------------------

static const float SailReach = 270;
Stored<uint> sailsMade;                             // the world (`planted`) the entities were made for

/// One of the windmill's four arms (0..3).
[Component]
struct WindmillSail
{
    uint arm;
};

/// The material windmill sails are: timber spar, lattice bars and half-furled canvas.
[Tag] struct SailCloth {};

float3 hubOf()
{
    Place s = sites[Windmill];
    return float3(s.at.x, -(s.alt + 342), s.at.y - 100);
}

[System(Init, over: 4)]
void makeSails(uint k)
{
    if (planted == 0 || sailsMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, WindmillSail(k));
    world.tag<SailWing>(e);
    world.material<SailCloth>(e);
}

[System(Init)]
void unmakeSails(Entity e, WindmillSail s)
{
    if (planted != 0 && sailsMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeSails(uint i) => sailsMade = planted;

/// Whether point `uv` (r/SailReach, -w/56) on a sail's lattice frame is a bar or canvas.
bool sailHit(float2 uv, out bool bar)
{
    float2 grid = float2(uv.x * SailReach / 22, uv.y * 4);
    float2 f = abs(frac(grid) - 0.5);
    bar = f.x > 0.42 || f.y > 0.4 || uv.y > 0.95;
    bool canvas = uv.y < 0.62 && uv.x > 0.25;
    return bar || canvas;
}

/// A windmill sail's shape: meshlet 0 is the timber spar, meshlet 1 the cut-out lattice and canvas.
[Tag]
struct SailWing : IGeometry
{
    static uint meshlets(Entity e) { return 2; }
    static uint2 counts(Entity e, uint m) { return m == 0 ? uint2(8, 12) : uint2(4, 2); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        uint idx = world.get<WindmillSail>(e).arm;
        float turn = time * 0.55 + float(idx) * TAU / 4;
        float2 arm = float2(cos(turn), sin(turn)), beside = float2(-arm.y, arm.x);
        float3 hub = hubOf();
        float r, w, z;
        if (m == 0)
        {
            // The spar.
            r = (k & 1) != 0 ? SailReach : -6;
            w = (k & 2) != 0 ? 4 : -4;
            z = (k & 4) != 0 ? 4 : -4;
        }
        else
        {
            // The lattice frame, set a little behind the spar, trailing it.
            r = (k & 1) != 0 ? SailReach - 8 : 46;
            w = (k & 2) != 0 ? -56 : -2;
            z = 3;
        }
        float2 plane = arm * r + beside * w;
        MeshVertex v = {};
        v.position = hub + float3(plane.x, -plane.y, z);
        v.normal = float3(0, 0, -1);
        v.u = r / SailReach;
        v.v = -w / 56;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        return m == 0 ? boxTri(0, t) : (t == 0 ? uint3(0, 1, 3) : uint3(0, 3, 2));
    }

    static bool covers(Entity e, uint m, float2 uv)
    {
        if (m == 0)
            return true;
        bool bar;
        return sailHit(uv, bar);
    }

    static bool shows(Entity e) => inView(hubOf(), SailReach, 9000);
};

[MeshDraw(shade: sailSeen, counts: sailCounts, copies: windmillSails)]
MeshPart sailDrawn(MeshPart m) => windmillSails.drawn(m, clusters, eyeOn(boxSize));
uint2 sailCounts() => windmillSails.counts(clusters);
IdTexels sailSeen(ItemInput i) => windmillSails.seen(i, clusters);

/// Windmill sail: the G-buffer at the pixels showing it.
[Pixels]
void sailCloth(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<SailCloth>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<SailCloth>(clusters);
    if (!p.found)
        return;
    float3 w = p.position;
    float3 c;
    if (p.meshlet == 1)
    {
        bool bar;
        sailHit(p.uv, bar);
        float2 grid = float2(p.uv.x * SailReach / 22, p.uv.y * 4);
        c = bar ? float3(0.26, 0.2, 0.14) : float3(0.62, 0.58, 0.5) * (0.85 + 0.2 * noise.perlin(grid * 3));
    }
    else
        c = float3(0.24, 0.18, 0.12) * (0.8 + 0.3 * noise.perlin(w.xy / 3));
    gAlbedo[t.pixel] = float4(c, 6);
    gNormal[t.pixel] = float4(p.facet, 0);
    gWorld[t.pixel] = float4(w, 1);
}
