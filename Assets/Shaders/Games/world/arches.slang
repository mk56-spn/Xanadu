// The bridges' arches: under each deck three stone arches, bank to pier, pier to pier and pier to bank, each a curved
// soffit across the bridge's width and the spandrel walls on both faces filling up to the deck, in the same ashlar as
// the rest. The arches are only seen; walking and the water go by the deck and the piers.

static const uint ArchSteps = 9;                    // corners along an arch
static const uint ArchCount = 24;                   // MostBridges * 3

/// Arch `k` of a bridge: where it runs along z, where it springs and where its crown is.
void archOf(Bridge br, uint k, out float z0, out float z1, out float spring, out float crown)
{
    float pier = riverHalf(br.at.x) * 0.45;
    z0 = br.at.y + (k == 0 ? -br.halfSpan : k == 1 ? -pier + 16 : pier + 16);
    z1 = br.at.y + (k == 0 ? -pier - 16 : k == 1 ? pier - 16 : br.halfSpan);
    spring = waterAt(br.at.x) + 8;
    crown = br.deck - 24;
}

float archAlt(float z, float z0, float z1, float spring, float crown)
{
    float u = saturate(abs(z - (z0 + z1) * 0.5) / ((z1 - z0) * 0.5));
    return spring + (crown - spring) * sqrt(1 - u * u);
}

uint archShows()
{
    uint b = copy / 3;
    if (b >= plan.bridges)
        return 0;
    Bridge br = bridges[b];
    return inView(float3(br.at.x, -br.deck, br.at.y), br.halfSpan + 60, 7000) ? 1 : 0;
}

[MeshDraw(54, 48, shade: archLook, task: archShows, copies: ArchCount)]
MeshPart arches(MeshPart m)
{
    Bridge br = bridges[copy / 3];
    float z0, z1, spring, crown;
    archOf(br, copy % 3, z0, z1, spring, crown);
    uint k = min(m.thread, 53u);
    uint s = (k % 18) / 2, side = k % 2, part = k / 18;
    float z = lerp(z0, z1, float(s) / float(ArchSteps - 1));
    float under = archAlt(z, z0, z1, spring, crown);
    float x = br.at.x + (side == 0 ? -40 : 40);
    float3 p, n;
    if (part == 0)
    {
        // The soffit: across the bridge at this point of the curve.
        p = float3(x, -under, z);
        float slope = (archAlt(z + 1, z0, z1, spring, crown) - under);
        n = normalize(float3(0, 1, -slope));
    }
    else
    {
        // A face: from the curve up to the deck's underside, on the upstream (part 1) or downstream (part 2) side.
        float fx = br.at.x + (part == 1 ? -40 : 40);
        p = float3(fx, -(side == 0 ? under : br.deck - 16), z);
        n = float3(part == 1 ? -1 : 1, 0, 0);
    }
    m.seen(p, n, eyeOn(boxSize));
    uint t = min(m.thread, 47u), strip = t / 16, q = (t % 16) / 2, o = strip * 18 + q * 2;
    m.triangle = (t & 1) == 0 ? uint3(o, o + 1, o + 2) : uint3(o + 1, o + 3, o + 2);
    return m;
}

GBuffer archLook(ItemInput i)
{
    Bridge br = bridges[copy / 3];
    float3 w = i.world;
    float3 n = normalize(i.normal);
    Solid stone = solid(float3(br.at.x - 40, -br.deck, br.at.y - br.halfSpan), float3(br.at.x + 40, -waterAt(br.at.x), br.at.y + br.halfSpan), Ashlar, Visible);
    Look l = lookOf(stone, w, n);
    // Damp and green low down, where the river splashes.
    float damp = 1 - smoothstep(0, 60, -w.y - waterAt(br.at.x));
    GBuffer g;
    g.albedo = float4(lerp(l.albedo, l.albedo * float3(0.55, 0.65, 0.5), damp), l.shine);
    g.normal = float4(bentNormal(stone, w, n), 0);
    g.world = float4(w, 1);
    return g;
}
