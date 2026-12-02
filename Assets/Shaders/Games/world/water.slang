// The water: the tarn and the river on a fixed grid of 256-unit patches, only those the river runs through (worked out
// once into `wet`), each an 8 x 8 grid whose corners sit on the water's level, so where the river steps down the
// grid steps with it and the falls are a sheer face of falling water. The shade runs the ripples along the current,
// faster down the falls, mixes in what's under it by how deep it is, and whips foam up at the banks, round the
// bridges' piers and in the plunge pools; `compose` mirrors the sky in it.

static const uint WaterSide = 64;
static const float WaterPatch = 256;
static const uint WaterPatches = 4096;             // WaterSide squared

[Cached] [Size(WaterPatches)] List<uint> watered;

float2 waterCorner(uint k) => float2(k % WaterSide, k / WaterSide) * WaterPatch - WorldHalf;

/// The water's surface altitude at `xz`, wherever it would be: the tarn's level by the tarn, else the river's.
float surfaceAt(float2 xz) => length(xz - Tarn) < TarnRadius + 260 || xz.x < RiverStart ? TarnLevel : waterAt(xz.x);

[Pass(64, over: WaterPatches)]
void findWater(uint i)
{
    float2 lo = waterCorner(i);
    uint hit = 0;
    for (uint k = 0; k < 25; k++)
        if (fromRiver(lo + float2(k % 5, k / 5) * (WaterPatch / 4)) < WaterPatch * 0.4)
            hit = 1;
    watered[i] = hit;
}

uint waterShows()
{
    if (watered[copy] == 0)
        return 0;
    float2 middle = waterCorner(copy) + WaterPatch * 0.5;
    return inView(float3(middle.x, -surfaceAt(middle), middle.y), WaterPatch * 0.8, 12000) ? 1 : 0;
}

[MeshDraw(81, 128, shade: waterLook, task: waterShows, copies: WaterPatches)]
MeshPart river(MeshPart m)
{
    uint c = min(m.thread, 80u);
    float2 at = waterCorner(copy) + float2(c % 9, c / 9) * (WaterPatch / 8);
    m.seen(float3(at.x, -surfaceAt(at), at.y), float3(0, -1, 0), eyeOn(boxSize));
    uint t = min(m.thread, 127u), q = t / 2, base = (q / 8) * 9 + q % 8;
    m.triangle = (t & 1) == 0 ? uint3(base, base + 1, base + 9) : uint3(base + 1, base + 10, base + 9);
    return m;
}

/// Ripples running with the current at `xz`: a bent normal, two scales sliding at their own speeds.
float3 ripples(float2 xz, float2 flow, float speed)
{
    float2 across = float2(-flow.y, flow.x);
    float2 q = float2(dot(xz, flow), dot(xz, across));
    float t = time * speed;
    float2 a = q / float2(46, 22) - float2(t / 46, 0);
    float2 b = q / float2(13, 9) - float2(t * 1.7 / 13, 0) + 7.3;
    float2 e = float2(0.07, 0);
    float h = noise.perlin(a) + noise.perlin(b) * 0.45;
    float hx = noise.perlin(a + e.xy) + noise.perlin(b + e.xy) * 0.45;
    float hz = noise.perlin(a + e.yx) + noise.perlin(b + e.yx) * 0.45;
    float2 g = float2(hx - h, hz - h) * 2.2;
    float2 world = flow * g.x + across * g.y;
    return normalize(float3(world.x, -1, world.y));
}

GBuffer waterLook(ItemInput i)
{
    float3 w = i.world;
    float2 xz = w.xz;
    float edge = fromRiver(xz);
    if (edge > 50)
        discard;
    float level = -w.y;
    float under = bakedAt(xz);
    float deep = max(level - under, 0);
    float3 geo = normalize(i.normal);
    float fall = 1 - smoothstep(0.35, 0.8, -geo.y);       // a steep face: the falls
    // The current: quicker in the narrows, and much quicker just above and below each step.
    float rush = 0;
    for (uint k = 0; k < Falls; k++)
        rush = max(rush, 1 - smoothstep(0, 260, abs(xz.x - FallAt[k] - 60)));
    float2 flow = flowAt(xz);
    float3 n = ripples(xz, flow, 60 + 260 * rush);
    n = normalize(lerp(n, geo, fall));

    float3 murk = lerp(float3(0.16, 0.17, 0.11), float3(0.015, 0.04, 0.045), smoothstep(4, 40, deep));
    // Foam: at the banks, in the rush below each fall, down the falls themselves, round anything in the water.
    float churn = noise.fbm(float3(xz / 14 - flow * time * 3, time * 0.6), 3);
    float plunge = 0;
    for (uint k = 0; k < Falls; k++)
        plunge = max(plunge, (1 - smoothstep(0, 140 + FallDrop[k] * 0.4, xz.x - FallAt[k])) * step(FallAt[k], xz.x));
    float foamy = max(smoothstep(-14, 0, edge) * 0.55, plunge) + smoothstep(10, 0, deep) * 0.25;
    float foam = smoothstep(0.62, 0.8, churn * 0.75 + foamy * 0.6);
    GBuffer g;
    g.world = float4(w, 1);
    if (fall > 0.3)
    {
        // The falls: sheets of white water streaking down, glassy green-grey between.
        float acrossFall = dot(xz, float2(-flow.y, flow.x));
        float streak = noise.perlin(float2(acrossFall / 2.5, w.y / 40 - time * 6)) * 0.6 + noise.perlin(float2(acrossFall / 9, w.y / 90 - time * 3)) * 0.4;
        float white = smoothstep(0.35, 0.7, streak);
        g.albedo = float4(lerp(float3(0.16, 0.2, 0.18), float3(0.8, 0.83, 0.82), white), lerp(260, 30, white));
        g.normal = float4(normalize(geo + float3(0, (streak - 0.5) * 0.6, 0)), 0.03 * white);
        return g;
    }
    if (foam > 0.5)
    {
        g.albedo = float4(float3(0.66, 0.69, 0.68) * (0.8 + 0.3 * churn), 30);
        g.normal = float4(normalize(geo + (n - geo) * 0.3), 0);
        return g;
    }
    g.albedo = float4(murk, Water);
    g.normal = float4(n, 0);
    return g;
}
