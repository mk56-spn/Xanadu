// Boulders and stones: at most one in each tree cell that has no tree, lying on the rocky slopes, scattered up the
// mountains and tumbled along the river's bed and banks, half sunk in the ground. Each is a lumpy shell of flat facets,
// big ones solid to walk into.

[Cached] [Size(MostTrees)] List<float4> rocks;      // x, z, the ground under it, size (0: none)

[Pass(256, over: MostTrees)]
void plantRocks(uint i)
{
    rocks[i] = float4(0);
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

uint rockShows()
{
    float4 k = rocks[copy];
    if (k.w <= 0)
        return 0;
    return inView(float3(k.x, -k.z, k.y), k.w * 1.5, 1200 + k.w * 60) ? 1 : 0;
}

[MeshDraw(26, 48, shade: rockLook, task: rockShows, copies: MostTrees)]
MeshPart boulders(MeshPart m)
{
    float4 k = rocks[copy];
    uint q = min(m.thread, 25u);
    float3 foot = float3(k.x, -(k.z - k.w * 0.35), k.y);
    float3 flatten = float3(1.15, 0.7, 1.0) * k.w;
    float3 p;
    if (q == 0 || q == 25)
        p = foot + float3(0, q == 0 ? -flatten.y : flatten.y, 0) * (0.85 + 0.3 * random(float2(copy, q)));
    else
    {
        uint ring = (q - 1) / 8;
        float a = float((q - 1) % 8) * (TAU / 8) + float(ring) * 0.4 + random(float2(copy, 1)) * TAU;
        float v = float3(0.6, 0.0, -0.6)[ring];
        float across = sqrt(1 - v * v) * (0.7 + 0.5 * random(float2(copy, q)));
        p = foot + float3(cos(a) * across * flatten.x, -v * flatten.y, sin(a) * across * flatten.z);
    }
    m.seen(p, normalize(p - foot), eyeOn(boxSize));
    uint t = min(m.thread, 47u), j = t % 8, j1 = (j + 1) % 8;
    if (t < 8)
        m.triangle = uint3(0, 1 + j1, 1 + j);
    else if (t < 40)
    {
        uint ring = (t - 8) / 16, h = (t - 8) % 16, jj = h / 2, jn = (jj + 1) % 8;
        uint a = 1 + ring * 8 + jj, b = 1 + ring * 8 + jn;
        m.triangle = (h & 1) == 0 ? uint3(a, b, a + 8) : uint3(b, b + 8, a + 8);
    }
    else
        m.triangle = uint3(25, 17 + j, 17 + j1);
    return m;
}

GBuffer rockLook(ItemInput i)
{
    float3 w = i.world;
    float3 n = facetNormal(w);
    float4 k = rocks[copy];
    float grain = noise.fbm(w / 9, 3);
    float3 c = lerp(float3(0.2, 0.19, 0.17), float3(0.38, 0.36, 0.32), random(float2(copy, 7))) * (0.75 + 0.45 * grain);
    // Lichen and moss on the tops, wet and dark down by the water.
    c = lerp(c, float3(0.2, 0.24, 0.1), smoothstep(0.55, 0.85, -n.y) * smoothstep(0.45, 0.7, noise.perlin(w.xz / 6)) * 0.7);
    c *= 1 - 0.35 * (1 - smoothstep(-10, 40, fromRiver(w.xz)));
    GBuffer g;
    g.albedo = float4(c, 14);
    g.normal = float4(normalize(n + (float3(noise.perlin(w / 4), 0, noise.perlin(w / 4 + 9)) - 0.5) * 0.3), 0);
    g.world = float4(w, 1);
    return g;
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
