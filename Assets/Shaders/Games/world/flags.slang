// Flags: a pennant on each of the castle's corner turrets, a banner over the keep and one on the watchtower, each a
// pole and a cloth streaming out downwind, rippling as the gusts run along it.

static const uint FlagCount = 6;
static const uint ClothAcross = 8, ClothDown = 5;   // corners: 40, cells 7 x 4
Stored<uint> flagsMade;                             // the world (`planted`) the entities were made for

/// One flag of the castle or watchtower (0..5).
[Component]
struct Flag
{
    uint k;
};

/// The material flags are: timber pole and woven heraldic cloth.
[Tag] struct FlagCloth {};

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

[System(Init, over: FlagCount)]
void makeFlags(uint k)
{
    if (planted == 0 || flagsMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, Flag(k));
    world.tag<Banner>(e);
    world.material<FlagCloth>(e);
}

[System(Init)]
void unmakeFlags(Entity e, Flag f)
{
    if (planted != 0 && flagsMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeFlags(uint i) => flagsMade = planted;

/// A flag's shape: meshlet 0 is the tapered pole, meshlet 1 the rippling swallowtail cloth.
[Tag]
struct Banner : IGeometry
{
    static uint meshlets(Entity e) { return 2; }
    static uint2 counts(Entity e, uint m) { return m == 0 ? uint2(16, 16) : uint2(40, 56); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        uint id = world.get<Flag>(e).k;
        float3 foot;
        float pole;
        float2 cloth;
        flagOf(id, foot, pole, cloth);
        float3 base = float3(foot.x, -foot.z, foot.y);
        float3 top = base - float3(0, pole, 0);
        MeshVertex v = {};
        if (m == 0)
        {
            // The pole: an eight-sided rod with a knob's worth of taper.
            float ang = float(k % 8) * (TAU / 8);
            float3 n = float3(cos(ang), 0, sin(ang));
            v.position = (k >= 8 ? top - float3(0, 6, 0) : base) + n * (k >= 8 ? 1.6 : 2.6);
            v.normal = n;
        }
        else
        {
            float gust = 0.75 + 0.25 * sin(time * 0.7 + float(id));
            float2 streams = normalize(Wind + float2(sin(time * 0.31 + float(id)), cos(time * 0.23)) * 0.15);
            float3 out = float3(streams.x, 0, streams.y), across = float3(-streams.y, 0, streams.x);
            uint i = k % ClothAcross, j = k / ClothAcross;
            float u = float(i) / float(ClothAcross - 1), vv = float(j) / float(ClothDown - 1);
            float wave = sin(u * 7 - time * 7 + float(id)) * u * 9 * gust + sin(u * 13 - time * 11 + vv * 2) * u * 3;
            float sag = u * u * cloth.y * 0.25 * (1.2 - gust);
            v.position = top + out * u * cloth.x * (0.9 + 0.1 * gust) + across * wave + float3(0, vv * cloth.y + sag, 0);
            v.normal = across;
            v.u = u;
            v.v = vv;
        }
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        if (m == 0)
        {
            uint j = t / 2, j1 = (j + 1) % 8;
            return (t & 1) == 0 ? uint3(j, j1, j + 8) : uint3(j1, j1 + 8, j + 8);
        }
        uint c = t / 2, ci = c % (ClothAcross - 1), cj = c / (ClothAcross - 1);
        uint a = cj * ClothAcross + ci;
        return (t & 1) == 0 ? uint3(a, a + 1, a + ClothAcross) : uint3(a + 1, a + ClothAcross + 1, a + ClothAcross);
    }

    static bool covers(Entity e, uint m, float2 uv)
    {
        if (m == 0)
            return true;
        return !(uv.x > 0.82 && abs(uv.y - 0.5) < (uv.x - 0.82) * 1.6);
    }

    static bool shows(Entity e)
    {
        float3 foot;
        float pole;
        float2 cloth;
        flagOf(world.get<Flag>(e).k, foot, pole, cloth);
        return inView(float3(foot.x, -(foot.z + pole), foot.y), pole + cloth.x, 9000);
    }
};

[MeshDraw(shade: flagSeen, counts: flagCounts, copies: banners)]
MeshPart flagDrawn(MeshPart m) => banners.drawn(m, clusters, eyeOn(boxSize));
uint2 flagCounts() => banners.counts(clusters);
IdTexels flagSeen(ItemInput i) => banners.seen(i, clusters);

/// Flag pole and cloth: the G-buffer at the pixels showing it.
[Pixels]
void flagCloth(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<FlagCloth>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<FlagCloth>(clusters);
    if (!p.found)
        return;
    gWorld[t.pixel] = float4(p.position, 1);
    gNormal[t.pixel] = float4(p.facet, 0);
    if (p.meshlet == 0)
    {
        gAlbedo[t.pixel] = float4(float3(0.12, 0.09, 0.07), 10);
        return;
    }
    uint id = world.get<Flag>(p.entity).k;
    float2 uv = p.uv;
    float3 field = id == 4 ? float3(0.12, 0.16, 0.3) : id == 5 ? float3(0.12, 0.2, 0.12) : float3(0.38, 0.07, 0.06);
    float3 gold = float3(0.62, 0.48, 0.18);
    float stripe = 1 - smoothstep(0.08, 0.12, abs(uv.y - 0.5));
    float weave = 0.9 + 0.1 * noise.perlin(p.position / 2);
    float3 c = lerp(field, gold, stripe * (id == 4 ? 0.0 : 1.0)) * weave;
    if (id == 4)
    {
        // The keep's banner: a gold ring in the middle instead.
        float ring = abs(distance(uv * float2(1.9, 1), float2(0.85, 0.5)) - 0.22);
        c = lerp(c, gold * weave, 1 - smoothstep(0.04, 0.06, ring));
    }
    gAlbedo[t.pixel] = float4(c, 12);
}
