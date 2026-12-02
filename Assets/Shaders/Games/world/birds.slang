// Birds: eight flocks of a dozen wheeling over the places, rooks over the villages and the fields, jackdaws round the
// castle and the tower, swallows skimming the river; at dusk they go to roost and bats come out over the town instead.
// Each bird is six corners, a body and two flapping wings, drawn into the G-buffer like anything else.

static const uint Flocks = 8;
static const uint FlockSize = 12;
Stored<uint> flocksMade;                            // the world (`planted`) the entities were made for

/// One flock of birds (or bats at dusk), 0..Flocks-1.
[Component]
struct Flock
{
    uint f;
};

/// The material birds and bats are: dark plumage or leathery wings.
[Tag] struct Feather {};

/// Where flock `f` wheels: its middle (x, z, altitude) and how wide.
float4 flockHome(uint f)
{
    uint place = uint[8](VillageA, VillageB, Hamlet, Windmill, Castle, Castle, Tower, Town)[f];
    Place s = sites[place];
    float lift = f == 6 ? 520 : f >= 4 ? 300 : 220;
    float wide = f == 6 ? 260 : f >= 4 ? 340 : 480;
    if (f == 3)
    {
        // The swallows: over the river below the town.
        float x = sites[Town].at.x + 600;
        return float4(x, riverZ(x), waterAt(x) + 40, 260);
    }
    return float4(s.at, s.alt + lift, wide);
}

bool batsOut() => lampsLit() > 0.6;

[System(Init, over: Flocks)]
void makeFlocks(uint k)
{
    if (planted == 0 || flocksMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, Flock(k));
    world.tag<BirdFlock>(e);
    world.material<Feather>(e);
}

[System(Init)]
void unmakeFlocks(Entity e, Flock f)
{
    if (planted != 0 && flocksMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeFlocks(uint i) => flocksMade = planted;

/// A flock's shape: twelve birds of six corners each, wheeling and flapping.
[Tag]
struct BirdFlock : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(72, 72); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        uint f = world.get<Flock>(e).f;
        bool bats = batsOut();
        bool swallows = f == 3 && !bats;
        float4 home = bats ? float4(sites[f == 0 ? Town : Castle].at, sites[f == 0 ? Town : Castle].alt + 160, 260) : flockHome(f);
        uint b = k / 6, c = k % 6;
        float3 r = random3(float2(f * 31 + b, 5.5));
        float speed = bats ? 0.7 : swallows ? 0.45 : 0.18;
        float turn = time * speed * (f % 2 == 0 ? 1 : -1) + float(b) * 0.21 + r.x * 0.5;
        float wobble = noise.perlin(float2(time * 0.3 + float(b), float(f))) - 0.5;
        float wide = home.w * (0.75 + 0.5 * r.y) + wobble * 80;
        float2 around = float2(cos(turn), sin(turn));
        float3 centre = float3(home.x + around.x * wide, -(home.z + (r.z - 0.5) * 90 + wobble * 40), home.y + around.y * wide);
        float3 ahead = normalize(float3(-around.y, 0, around.x) * (f % 2 == 0 ? 1 : -1));
        float3 right = float3(-ahead.z, 0, ahead.x);
        float3 up = float3(0, -1, 0);
        float span = bats ? 6 : swallows ? 7 : 10;
        float flap = sin(time * (bats ? 22 : swallows ? 14 : 7) + r.x * 30) * (bats ? 1 : r.z > 0.6 ? 0.25 : 1);
        MeshVertex v = {};
        v.position = c == 0 ? centre + ahead * span * 0.45
            : c == 1 ? centre - ahead * span * 0.5
            : c == 2 ? centre - right * span * 0.18
            : c == 3 ? centre + right * span * 0.18
            : c == 4 ? centre - right * span + up * flap * span * 0.6 - ahead * span * 0.2
            : centre + right * span + up * flap * span * 0.6 - ahead * span * 0.2;
        v.normal = up;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        uint q = t / 6, j = t % 6, o = q * 6;
        return o + uint3[6](uint3(0, 2, 1), uint3(0, 1, 3), uint3(0, 4, 2), uint3(2, 4, 1), uint3(0, 3, 5), uint3(3, 1, 5))[j];
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        uint f = world.get<Flock>(e).f;
        bool bats = batsOut();
        if (bats && f > 1)
            return false;
        float4 home = bats ? float4(sites[f == 0 ? Town : Castle].at, sites[f == 0 ? Town : Castle].alt + 160, 260) : flockHome(f);
        return inView(float3(home.x, -home.z, home.y), home.w + 120, 6000);
    }
};

[MeshDraw(shade: birdSeen, counts: birdCounts, copies: flocks)]
MeshPart birdDrawn(MeshPart m) => flocks.drawn(m, clusters, eyeOn(boxSize));
uint2 birdCounts() => flocks.counts(clusters);
IdTexels birdSeen(ItemInput i) => flocks.seen(i, clusters);

/// Birds and bats: the G-buffer at the pixels showing them.
[Pixels]
void feather(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<Feather>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<Feather>(clusters);
    if (!p.found)
        return;
    gAlbedo[t.pixel] = float4(batsOut() ? float3(0.05, 0.04, 0.04) : float3(0.07, 0.07, 0.075), 20);
    gNormal[t.pixel] = float4(p.facet, 0);
    gWorld[t.pixel] = float4(p.position, 1);
}
