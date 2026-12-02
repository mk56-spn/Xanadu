// Flags: a pennant on each of the castle's corner turrets, a banner over the keep and one on the watchtower, each a
// pole and a cloth streaming out downwind, rippling as the gusts run along it.

static const uint FlagCount = 6;
static const uint ClothAcross = 8, ClothDown = 5;   // corners: 40, cells 7 x 4

/// Flag `k`'s pole: its foot (x, z, altitude), how tall the pole is, and the cloth's length and depth.
void flagOf(uint k, out float3 foot, out float pole, out float2 cloth)
{
    Place castle = sites[Castle];
    if (k < 4)
    {
        float2 corner = castle.at + float2((k & 1) != 0 ? 300 : -300, (k & 2) != 0 ? 300 : -300);
        foot = float3(corner.x, corner.y, castle.alt + 410);
        pole = 90;
        cloth = float2(70, 26);
    }
    else if (k == 4)
    {
        float2 toTown = townAt() - castle.at;
        uint gate = abs(toTown.x) > abs(toTown.y) ? (toTown.x < 0 ? 0u : 1u) : (toTown.y < 0 ? 2u : 3u);
        float2 keep = castle.at + inwardOf(gate) * 40;
        foot = float3(keep.x, keep.y, castle.alt + 520);
        pole = 150;
        cloth = float2(120, 64);
    }
    else
    {
        Place tower = sites[Tower];
        foot = float3(tower.at.x - 34, tower.at.y - 34, tower.alt + 560);
        pole = 110;
        cloth = float2(80, 30);
    }
}

uint flagShows()
{
    float3 foot;
    float pole;
    float2 cloth;
    flagOf(copy, foot, pole, cloth);
    return inView(float3(foot.x, -(foot.z + pole), foot.y), pole + cloth.x, 9000) ? 1 : 0;
}

[MeshDraw(56, 72, shade: flagLook, task: flagShows, copies: FlagCount)]
MeshPart flags(MeshPart m)
{
    float3 foot;
    float pole;
    float2 cloth;
    flagOf(copy, foot, pole, cloth);
    float3 base = float3(foot.x, -foot.z, foot.y);
    float3 top = base - float3(0, pole, 0);
    float gust = 0.75 + 0.25 * sin(time * 0.7 + float(copy));
    float2 streams = normalize(Wind + float2(sin(time * 0.31 + float(copy)), cos(time * 0.23)) * 0.15);
    float3 out = float3(streams.x, 0, streams.y), across = float3(-streams.y, 0, streams.x);
    uint k = min(m.thread, 55u);
    if (k < 16)
    {
        // The pole: an eight-sided rod with a knob's worth of taper.
        float ang = float(k % 8) * (TAU / 8);
        float3 n = float3(cos(ang), 0, sin(ang));
        m.seen((k >= 8 ? top - float3(0, 6, 0) : base) + n * (k >= 8 ? 1.6 : 2.6), n, eyeOn(boxSize));
        m.corner.colour = float4(0, 0, 0, 0);
    }
    else
    {
        uint q = k - 16, i = q % ClothAcross, j = q / ClothAcross;
        float u = float(i) / float(ClothAcross - 1), v = float(j) / float(ClothDown - 1);
        float wave = sin(u * 7 - time * 7 + float(copy)) * u * 9 * gust + sin(u * 13 - time * 11 + v * 2) * u * 3;
        float sag = u * u * cloth.y * 0.25 * (1.2 - gust);
        float3 p = top + out * u * cloth.x * (0.9 + 0.1 * gust) + across * wave + float3(0, v * cloth.y + sag, 0);
        m.seen(p, across, eyeOn(boxSize));
        m.corner.colour = float4(u, v, 0, 1);
    }
    uint t = min(m.thread, 71u);
    if (t < 16)
    {
        uint j = t / 2, j1 = (j + 1) % 8;
        m.triangle = (t & 1) == 0 ? uint3(j, j1, j + 8) : uint3(j1, j1 + 8, j + 8);
    }
    else
    {
        uint c = (t - 16) / 2, ci = c % (ClothAcross - 1), cj = c / (ClothAcross - 1);
        uint a = 16 + cj * ClothAcross + ci;
        m.triangle = (t & 1) == 0 ? uint3(a, a + 1, a + ClothAcross) : uint3(a + 1, a + ClothAcross + 1, a + ClothAcross);
    }
    return m;
}

GBuffer flagLook(ItemInput i)
{
    GBuffer g;
    g.world = float4(i.world, 1);
    g.normal = float4(facetNormal(i.world), 0);
    if (i.colour.a < 0.5)
    {
        g.albedo = float4(float3(0.12, 0.09, 0.07), 10);
        return g;
    }
    float2 uv = i.colour.rg;
    float3 field = copy == 4 ? float3(0.12, 0.16, 0.3) : copy == 5 ? float3(0.12, 0.2, 0.12) : float3(0.38, 0.07, 0.06);
    float3 gold = float3(0.62, 0.48, 0.18);
    // A gold stripe along the middle, a swallowtail notch cut from the fly end.
    float stripe = 1 - smoothstep(0.08, 0.12, abs(uv.y - 0.5));
    if (uv.x > 0.82 && abs(uv.y - 0.5) < (uv.x - 0.82) * 1.6)
        discard;
    float weave = 0.9 + 0.1 * noise.perlin(i.world / 2);
    g.albedo = float4(lerp(field, gold, stripe * (copy == 4 ? 0.0 : 1.0)) * weave, 12);
    if (copy == 4)
    {
        // The keep's banner: a gold ring in the middle instead.
        float ring = abs(distance(uv * float2(1.9, 1), float2(0.85, 0.5)) - 0.22);
        g.albedo.rgb = lerp(g.albedo.rgb, gold * weave, 1 - smoothstep(0.04, 0.06, ring));
    }
    return g;
}
