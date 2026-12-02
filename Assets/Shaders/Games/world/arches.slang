// The bridges' arches: under each deck three stone arches, bank to pier, pier to pier and pier to bank, each a curved
// soffit across the bridge's width and the spandrel walls on both faces filling up to the deck, in the same ashlar as
// the rest. The arches are only seen; walking and the water go by the deck and the piers.

static const uint ArchSteps = 9;                    // corners along an arch
static const uint ArchCount = 24;                   // MostBridges * 3
Stored<uint> archesMade;                            // the world (`planted`) the entities were made for

/// One arch of a bridge: which bridge and which of its three spans (0..2).
[Component]
struct Arch
{
    uint bridge;
    uint k;
};

/// The material bridge arches are: ashlar stone, damp and mossy down by the river.
[Tag] struct BridgeStone {};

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

/// Every bridge's three arches an entity, once the land is planted, and again when another world is.
[System(Init, over: ArchCount)]
void makeArches(uint i)
{
    if (planted == 0 || archesMade == planted)
        return;
    uint b = i / 3;
    if (b >= plan.bridges)
        return;
    Entity e = world.spawn();
    world.set(e, Arch(b, i % 3));
    world.tag<BridgeArch>(e);
    world.material<BridgeStone>(e);
}

[System(Init)]
void unmakeArches(Entity e, Arch a)
{
    if (planted != 0 && archesMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeArches(uint i) => archesMade = planted;

/// A bridge arch's shape: the curved soffit and both spandrel faces up to the deck.
[Tag]
struct BridgeArch : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(54, 48); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        Arch a = world.get<Arch>(e);
        Bridge br = bridges[a.bridge];
        float z0, z1, spring, crown;
        archOf(br, a.k, z0, z1, spring, crown);
        uint s = (k % 18) / 2, side = k % 2, part = k / 18;
        float z = lerp(z0, z1, float(s) / float(ArchSteps - 1));
        float under = archAlt(z, z0, z1, spring, crown);
        float x = br.at.x + (side == 0 ? -40 : 40);
        MeshVertex v = {};
        if (part == 0)
        {
            // The soffit: across the bridge at this point of the curve.
            v.position = float3(x, -under, z);
            float slope = archAlt(z + 1, z0, z1, spring, crown) - under;
            v.normal = normalize(float3(0, 1, -slope));
        }
        else
        {
            // A face: from the curve up to the deck's underside, on the upstream (part 1) or downstream (part 2) side.
            float fx = br.at.x + (part == 1 ? -40 : 40);
            v.position = float3(fx, -(side == 0 ? under : br.deck - 16), z);
            v.normal = float3(part == 1 ? -1 : 1, 0, 0);
        }
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        uint strip = t / 16, q = (t % 16) / 2, o = strip * 18 + q * 2;
        return (t & 1) == 0 ? uint3(o, o + 1, o + 2) : uint3(o + 1, o + 3, o + 2);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Bridge br = bridges[world.get<Arch>(e).bridge];
        return inView(float3(br.at.x, -br.deck, br.at.y), br.halfSpan + 60, 7000);
    }
};

[MeshDraw(shade: archSeen, counts: archCounts, copies: bridgeArches)]
MeshPart archDrawn(MeshPart m) => bridgeArches.drawn(m, clusters, eyeOn(boxSize));
uint2 archCounts() => bridgeArches.counts(clusters);
IdTexels archSeen(ItemInput i) => bridgeArches.seen(i, clusters);

/// Bridge arch stone: the G-buffer at the pixels showing it.
[Pixels]
void bridgeStone(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<BridgeStone>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<BridgeStone>(clusters);
    if (!p.found)
        return;
    Bridge br = bridges[world.get<Arch>(p.entity).bridge];
    float3 w = p.position;
    float3 n = normalize(p.normal);
    Solid stone = solid(float3(br.at.x - 40, -br.deck, br.at.y - br.halfSpan), float3(br.at.x + 40, -waterAt(br.at.x), br.at.y + br.halfSpan), Ashlar, Visible);
    Look l = lookOf(stone, w, n);
    // Damp and green low down, where the river splashes.
    float damp = 1 - smoothstep(0, 60, -w.y - waterAt(br.at.x));
    gAlbedo[t.pixel] = float4(lerp(l.albedo, l.albedo * float3(0.55, 0.65, 0.5), damp), l.shine);
    gNormal[t.pixel] = float4(bentNormal(stone, w, n), 0);
    gWorld[t.pixel] = float4(w, 1);
}
