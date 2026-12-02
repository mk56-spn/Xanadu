// Boulders and stones: at most one in each tree cell that has no tree, lying on the rocky slopes, scattered up the
// mountains and tumbled along the river's bed and banks, half sunk in the ground. Each is a lumpy shell of flat facets,
// big ones solid to walk into.

[Cached] [Size(MostTrees)] List<float4> rocks;      // x, z, the ground under it, size (0: none)
Stored<uint> rocksMade;                            // the world (`planted`) the entities were made for

/// A boulder on the ground: where its foot is, how big it is, and the cell it lies in (what its looks roll from).
[Component]
struct Boulder
{
    float3 foot;
    float size;
    uint cell;
};

/// The material rocks are: grey stone, lichen on top, dark and wet by the water.
[Tag] struct Rocky {};

[Pass(256, over: MostTrees)]
void plantRocks(uint i)
{
    rocks[i] = float4(0);
    if (i == 0)
        planted = uint(max(worldSeed, 0)) + 1;
    if (trees[i].tall > 0)
        return;
    int2 c = int2(i % TreeSide, i / TreeSide);
    float3 r = random3(float2(i, 51.7));
    float2 xz = float2(c) * TreeCell - WorldHalf + (0.15 + 0.7 * r.xy) * TreeCell;
    float4 m = marksAt(xz);
    if (max(max(m.r, m.g), max(m.b, m.a)) > 0.04)
        return;
    for (uint k = 0; k < Sites; k++)
        if (distance(xz, sites[k].at) < (k == Town ? 1050 : sites[k].radius + 60))
            return;
    if (nearLookout(xz, 120) || inChurchyard(xz, 40))
        return;
    float alt = altitudeAt(xz);
    float flat = -groundNormal(xz, 10).y;
    float bank = fromRiver(xz);
    float rocky = (1 - smoothstep(0.62, 0.9, flat)) * 0.5 + smoothstep(1600, 2400, alt) * 0.35;
    float bed = bank > -30 && bank < 120 ? 0.3 : 0;
    float chance = 0.015 + rocky + bed;
    if (r.z > chance)
        return;
    float size = 8 + pow(random(float2(i, 3.3)), 2.2) * (alt > 1400 ? 70 : 38);
    rocks[i] = float4(xz, alt, size);
}

/// Every planted rock an entity, once the land is planted, and again when another world is: the old ones go first.
[System(Init, over: MostTrees)]
void makeRocks(uint i)
{
    if (planted == 0 || rocksMade == planted)
        return;
    float4 k = rocks[i];
    if (k.w <= 0)
        return;
    Entity e = world.spawn();
    world.set(e, Boulder(float3(k.x, -(k.z - k.w * 0.35), k.y), k.w, i));
    world.tag<Lump>(e);
    world.material<Rocky>(e);
}

[System(Init)]
void unmakeRocks(Entity e, Boulder b)
{
    if (planted != 0 && rocksMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeRocks(uint i) => rocksMade = planted;

/// A boulder's shape: a lumpy shell of flat facets, squat, half sunk.
[Tag]
struct Lump : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(26, 48); }

    static MeshVertex corner(Entity e, uint m, uint q)
    {
        Boulder b = world.get<Boulder>(e);
        float3 flatten = float3(1.15, 0.7, 1.0) * b.size;
        float3 p;
        if (q == 0 || q == 25)
            p = b.foot + float3(0, q == 0 ? -flatten.y : flatten.y, 0) * (0.85 + 0.3 * random(float2(b.cell, q)));
        else
        {
            uint ring = (q - 1) / 8;
            float a = float((q - 1) % 8) * (TAU / 8) + float(ring) * 0.4 + random(float2(b.cell, 1)) * TAU;
            float v = float3(0.6, 0.0, -0.6)[ring];
            float across = sqrt(1 - v * v) * (0.7 + 0.5 * random(float2(b.cell, q)));
            p = b.foot + float3(cos(a) * across * flatten.x, -v * flatten.y, sin(a) * across * flatten.z);
        }
        MeshVertex v = {};
        v.position = p;
        v.normal = normalize(p - b.foot);
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t) { return shellTriangle(t); }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Boulder b = world.get<Boulder>(e);
        return inView(b.foot, b.size * 1.5, 1200 + b.size * 60);
    }
};

[MeshDraw(shade: boulderSeen, counts: boulderCounts, copies: boulders)]
MeshPart boulderDrawn(MeshPart m) => boulders.drawn(m, clusters, eyeOn(boxSize));
uint2 boulderCounts() => boulders.counts(clusters);
IdTexels boulderSeen(ItemInput i) => boulders.seen(i, clusters);

/// Triangle t of a shell of 26 corners: the bottom (0), three rings of 8 (1..24) and the top (25); 48 triangles.
uint3 shellTriangle(uint t)
{
    uint j = t % 8, j1 = (j + 1) % 8;
    if (t < 8)
        return uint3(0, 1 + j1, 1 + j);
    if (t < 40)
    {
        uint ring = (t - 8) / 16, h = (t - 8) % 16, jj = h / 2, jn = (jj + 1) % 8;
        uint a = 1 + ring * 8 + jj, b = 1 + ring * 8 + jn;
        return (h & 1) == 0 ? uint3(a, b, a + 8) : uint3(b, b + 8, a + 8);
    }
    return uint3(25, 17 + j, 17 + j1);
}

/// Rock: the G-buffer at the pixels showing it.
[Pixels]
void rocky(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<Rocky>(canvas);
    if (!t.inside)
        return;
    Seen s = seen().at(t.pixel, eyeOn(canvas.size), t.centred);
    VisPoint p = s.on<Rocky>(clusters);
    if (!p.found)
        return;
    Boulder b = world.get<Boulder>(p.entity);
    float3 w = p.position;
    float3 n = p.facet;
    float grain = noise.fbm(w / 9, 3);
    float3 c = lerp(float3(0.2, 0.19, 0.17), float3(0.38, 0.36, 0.32), random(float2(b.cell, 7))) * (0.75 + 0.45 * grain);
    // Lichen and moss on the tops, wet and dark down by the water.
    c = lerp(c, float3(0.2, 0.24, 0.1), smoothstep(0.55, 0.85, -n.y) * smoothstep(0.45, 0.7, noise.perlin(w.xz / 6)) * 0.7);
    c *= 1 - 0.35 * (1 - smoothstep(-10, 40, fromRiver(w.xz)));
    gAlbedo[t.pixel] = float4(c, 14);
    gNormal[t.pixel] = float4(normalize(n + (float3(noise.perlin(w / 4), 0, noise.perlin(w / 4 + 9)) - 0.5) * 0.3), 0);
    gWorld[t.pixel] = float4(w, 1);
}

/// Whether the box lo..hi touches a boulder big enough to stop you.
bool rockOverlaps(float3 lo, float3 hi)
{
    int2 a = treeCellOf(lo.xz - 40), b = treeCellOf(hi.xz + 40);
    for (int z = a.y; z <= b.y; z++)
        for (int x = a.x; x <= b.x; x++)
        {
            float4 k = rocks[treeIndex(int2(x, z))];
            if (k.w < 16)
                continue;
            float reach = k.w * 0.85;
            float2 near = clamp(k.xy, lo.xz, hi.xz);
            if (distance(near, k.xy) < reach && -hi.y < k.z + k.w * 0.6)
                return true;
        }
    return false;
}
