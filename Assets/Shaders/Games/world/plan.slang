// The plan: where the town, the villages, the castle and the landmarks go, the roads between them and the bridges
// where a road meets the river, the houses and the fields. One thread works it out from the bare land (`baseHeight`)
// whenever the world is made; `bakeGround` then levels the plots and roads into `height` and paints `marks`.

static const uint Town = 0, VillageA = 1, VillageB = 2, Hamlet = 3, Castle = 4, Tower = 5, Windmill = 6, Stones = 7,
    Ruin = 8, Oak = 9, Lodge = 10;
static const uint Sites = 11;

static const uint MostHouses = 64;
static const uint MostRoads = 160;
static const uint MostBridges = 8;
static const uint MostFields = 32;

// What a house is built like.
static const uint Cottage = 0, Timbered = 1, Barn = 2, Hut = 3, Church = 4;
// What a road is.
static const uint Track = 0, Street = 1, Span = 2;
// What grows on a field.
static const uint Wheat = 0, Ploughed = 1, Greens = 2, Stubble = 3;

struct Place
{
    float2 at;
    float alt;              // the ground it stands on
    float radius;
};

struct House
{
    float2 at;              // the middle of its floor
    float2 extent;            // extent its size along x and z
    float alt;              // its floor's altitude
    uint style;
    uint door;              // the wall the door is in: 0 -x, 1 +x, 2 -z, 3 +z
    uint storeys;
    float seed;
    uint site;
    float2 pad;
};

struct Road
{
    float2 a;
    float2 b;
    float width;
    uint kind;
    float altA;             // ground at a pinned to this (a bridge's deck), or below -1e4 for none
    float altB;
};

struct Bridge
{
    float2 at;              // over the river's middle
    float halfSpan;         // along z
    float deck;             // the deck's altitude
};

struct Field
{
    float2 lo;
    float2 hi;
    uint crop;
    uint across;            // its rows run along x (0) or z (1)
    float2 pad;
};

struct Plan
{
    uint houses;
    uint roads;
    uint bridges;
    uint fields;
    uint posts;
    uint church;            // which house is the church
    uint2 pad;
};

[Cached] [Size(Sites)] List<Place> sites;
[Cached] [Size(MostHouses)] List<House> houses;
[Cached] [Size(MostRoads)] List<Road> roads;
[Cached] [Size(MostBridges)] List<Bridge> bridges;
[Cached] [Size(MostFields)] List<Field> fields;
[Cached] [Size(MostPosts)] List<float4> posts;      // a lamp post: x, z, the ground's altitude
[Cached] Stored<Plan> plan;

float baseTexel(int2 t) => baseHeight[mapIndex(t)];

/// The bare land's altitude at `xz`, read between texels.
float baseAt(float2 xz)
{
    float2 p = texelOf(xz) - 0.5;
    int2 a = int2(floor(p));
    float2 f = p - float2(a);
    return lerp(lerp(baseTexel(a), baseTexel(a + int2(1, 0)), f.x), lerp(baseTexel(a + int2(0, 1)), baseTexel(a + int2(1, 1)), f.x), f.y);
}

/// How uneven the land is over a disc of `r` round `xz`: the spread of five heights.
float roughness(float2 xz, float r)
{
    float c = baseAt(xz);
    float a = baseAt(xz + float2(r, 0)), b = baseAt(xz - float2(r, 0)), d = baseAt(xz + float2(0, r)), e = baseAt(xz - float2(0, r));
    return max(max(abs(a - c), abs(b - c)), max(abs(d - c), abs(e - c)));
}

/// The flattest spot near `nominal` a disc of `r` fits, clear of the river.
float2 settle(float2 nominal, float r, uint salt)
{
    float2 best = nominal;
    float score = 1e9;
    for (uint k = 0; k < 28; k++)
    {
        float a = rolled(salt, k * 2) * TAU, d = sqrt(rolled(salt, k * 2 + 1)) * 520;
        float2 at = k == 0 ? nominal : nominal + float2(cos(a), sin(a)) * d;
        float s = roughness(at, r) + max(r + 180 - fromRiver(at), 0) * 4;
        if (s < score)
        {
            score = s;
            best = at;
        }
    }
    return best;
}

/// The highest spot in a square of extent side `extent` round `middle`.
float2 summit(float2 middle, float extent)
{
    float2 best = middle;
    float top = -1e9;
    for (uint k = 0; k < 400; k++)
    {
        float2 at = middle + (float2(k % 20, k / 20) / 19 - 0.5) * 2 * extent;
        float alt = baseAt(at);
        if (alt > top && fromRiver(at) > 300)
        {
            top = alt;
            best = at;
        }
    }
    return best;
}

/// Which bank `xz` is on: +1 north of the river, -1 south.
float bank(float2 xz) => xz.y > riverZ(xz.x) ? 1 : -1;

// ---- Building the plan, one thread --------------------------------------------------------------------------------------

void site(uint k, float2 at, float radius)
{
    Place s = { at, baseAt(at), radius };
    sites[k] = s;
}

void addHouse(inout Plan p, float2 at, float2 extent, float alt, uint style, uint door, uint storeys, uint siteOf)
{
    if (p.houses >= MostHouses)
        return;
    House h = { at, extent, alt, style, door, storeys, rolled(40 + p.houses, 1), siteOf, float2(0) };
    houses[p.houses++] = h;
}

/// The door's wall for a house at `at` facing `towards`.
uint facing(float2 at, float2 towards)
{
    float2 d = towards - at;
    return abs(d.x) > abs(d.y) ? (d.x < 0 ? 0u : 1u) : (d.y < 0 ? 2u : 3u);
}

/// Whether a house of `extent` at `at` keeps clear of the houses so far.
bool clearOfHouses(Plan p, float2 at, float2 extent, float gap)
{
    for (uint k = 0; k < p.houses; k++)
    {
        House h = houses[k];
        if (all(abs(at - h.at) < extent + h.extent + gap))
            return false;
    }
    return true;
}

/// The plot's level: the mean of its corners and middle, so a slope is extent dug and extent built up.
float plotLevel(float2 at, float2 extent)
{
    return (baseAt(at) * 2 + baseAt(at + extent) + baseAt(at - extent) + baseAt(at + extent * float2(1, -1)) + baseAt(at + extent * float2(-1, 1))) / 6;
}

void buildTown(inout Plan p)
{
    Place s = sites[Town];
    // Rows of tall timbered houses round a cobbled square, gaps at the corners for the streets.
    for (uint side = 0; side < 4; side++)
    {
        float2 outward = float2[4](float2(-1, 0), float2(1, 0), float2(0, -1), float2(0, 1))[side];
        float2 along = float2(-outward.y, outward.x);
        float at = -330;
        for (uint n = 0; n < 5 && at < 280; n++)
        {
            float w = 140 + rolled(60 + side * 8 + n, 1) * 70;
            float d = 190 + rolled(60 + side * 8 + n, 2) * 60;
            if (at + w > 330)
                w = 330 - at;
            if (w < 110)
                break;
            float2 middle = s.at + outward * (340 + d * 0.5) + along * (at + w * 0.5);
            float2 extent = abs(outward) * d * 0.5 + abs(along) * w * 0.5;
            addHouse(p, middle, extent - 2, s.alt, Timbered, facing(middle, s.at), 2 + uint(rolled(60 + side * 8 + n, 3) * 2), Town);
            at += w;
        }
    }
}

void buildVillage(inout Plan p, uint siteOf, uint count, uint style)
{
    Place s = sites[siteOf];
    uint made = 0;
    for (uint tries = 0; tries < 60 && made < count; tries++)
    {
        float a = rolled(100 + siteOf, tries * 3) * TAU, d = 260 + rolled(100 + siteOf, tries * 3 + 1) * 520;
        float2 at = s.at + float2(cos(a), sin(a)) * d;
        bool barn = style == Cottage && siteOf == Hamlet && made == 0;
        float2 extent = barn ? float2(150, 100) : float2(72, 92) + rolled(100 + siteOf, tries * 3 + 2) * 34;
        if (rolled(110 + siteOf, tries) < 0.5)
            extent = extent.yx;
        if (fromRiver(at) < max(extent.x, extent.y) + 160 || !clearOfHouses(p, at, extent, 150) || roughness(at, 140) > 110)
            continue;
        addHouse(p, at, extent, plotLevel(at, extent), barn ? Barn : style, facing(at, s.at), 1, siteOf);
        made++;
    }
}

void addField(inout Plan p, float2 middle, float2 extent, uint salt)
{
    if (p.fields >= MostFields || fromRiver(middle) < max(extent.x, extent.y) + 60 || roughness(middle, max(extent.x, extent.y)) > 260)
        return;
    for (uint k = 0; k < Sites; k++)
        if (distance(middle, sites[k].at) < sites[k].radius + max(extent.x, extent.y))
            return;
    for (uint k = 0; k < p.fields; k++)
        if (all(abs(middle - (fields[k].lo + fields[k].hi) * 0.5) < extent + (fields[k].hi - fields[k].lo) * 0.5 + 40))
            return;
    Field f = { middle - extent, middle + extent, uint(rolled(salt, 7) * 4), rolled(salt, 8) < 0.5 ? 0u : 1u, float2(0) };
    fields[p.fields++] = f;
}

void addRoad(inout Plan p, float2 a, float2 b, float width, uint kind, float altA, float altB)
{
    if (p.roads >= MostRoads)
        return;
    Road r = { a, b, width, kind, altA, altB };
    roads[p.roads++] = r;
}

/// A winding road from `a` to `b`, cut into legs that wander off the straight line (never over the river).
void addLeg(inout Plan p, float2 a, float2 b, float width, float altA, float altB, uint salt)
{
    float span = distance(a, b);
    uint n = clamp(uint(ceil(span / 620)), 1u, 7u);
    float2 way = (b - a) / max(span, 1), across = float2(-way.y, way.x);
    float2 from = a;
    for (uint k = 1; k <= n; k++)
    {
        float2 to = k == n ? b : lerp(a, b, float(k) / float(n)) + across * (rolled(salt, k) - 0.5) * min(span / float(n), 620) * 0.5;
        if (k < n && (bank(to) != bank(a) || fromRiver(to) < 120))
            to = lerp(a, b, float(k) / float(n));
        addRoad(p, from, to, width, Track, k == 1 ? altA : -1e5, k == n ? altB : -1e5);
        from = to;
    }
}

/// A road between two sites, and a bridge where it has to cross the river.
void connect(inout Plan p, uint i, uint j, float width)
{
    float2 a = sites[i].at, b = sites[j].at;
    bool crosses = bank(a) != bank(b) && a.x > RiverStart && b.x > RiverStart;
    if (!crosses || p.bridges >= MostBridges)
    {
        addLeg(p, a, b, width, -1e5, -1e5, 300 + i * 16 + j);
        return;
    }
    float lo = 0, hi = 1;
    for (uint k = 0; k < 24; k++)
    {
        float mid = (lo + hi) * 0.5;
        if (bank(lerp(a, b, mid)) == bank(a))
            lo = mid;
        else
            hi = mid;
    }
    float x = lerp(a, b, lo).x;
    // Never at the falls: a bridge wants still water under it.
    for (uint k = 0; k < Falls; k++)
        if (abs(x - FallAt[k]) < 380)
            x = FallAt[k] + (x < FallAt[k] ? -380 : 380);
    x = max(x, RiverStart + 400);
    float slope = (riverZ(x + 20) - riverZ(x - 20)) / 40;
    float extent = (riverHalf(x) + 70) * sqrt(1 + slope * slope) + 40;
    float deck = waterAt(x) + 58;
    float2 middle = float2(x, riverZ(x));
    Bridge br = { middle, extent, deck };
    bridges[p.bridges++] = br;
    float2 nearA = middle + float2(0, extent * bank(a)), nearB = middle + float2(0, extent * bank(b));
    addLeg(p, a, nearA, width, -1e5, deck, 300 + i * 16 + j);
    addRoad(p, nearA, nearB, width, Span, deck, deck);
    addLeg(p, nearB, b, width, deck, -1e5, 400 + i * 16 + j);
}

void addPost(inout Plan p, float2 at)
{
    if (p.posts >= MostPosts)
        return;
    for (uint k = 0; k < p.posts; k++)
        if (distance(posts[k].xy, at) < 160)
            return;
    posts[p.posts++] = float4(at, baseAt(at), 0);
}

/// Lamp posts along the roads into the town and the villages, and round the square.
void lightRoads(inout Plan p)
{
    Place town = sites[Town];
    for (uint k = 0; k < 4; k++)
        addPost(p, town.at + float2((k & 1) != 0 ? 360 : -360, (k & 2) != 0 ? 360 : -360));
    uint settled[4] = { Town, VillageA, VillageB, Hamlet };
    for (uint r = 0; r < p.roads; r++)
    {
        Road road = roads[r];
        if (road.kind == Span)
            continue;
        float2 way = road.b - road.a;
        float span = length(way);
        float2 across = float2(-way.y, way.x) / max(span, 1);
        for (float t = 150; t < span; t += 320)
        {
            float2 at = road.a + way * (t / span);
            bool near = false;
            for (uint k = 0; k < 4; k++)
                near = near || distance(at, sites[settled[k]].at) < (settled[k] == Town ? 1300 : 950);
            float side = (uint(t / 320) & 1) != 0 ? 1 : -1;
            float2 post = at + across * side * (road.width * 0.5 + 14);
            if (near && fromRiver(post) > 60 && distance(post, town.at) > 420)
                addPost(p, post);
        }
    }
}

[Pass(1, groups: 1)]
void planWorld(uint i)
{
    Plan p = { 0, 0, 0, 0, 0, MostHouses, uint2(0) };
    float jA = (rolled(5, 1) - 0.5) * 900, jB = (rolled(5, 2) - 0.5) * 900, jH = (rolled(5, 3) - 0.5) * 900;
    site(Town, townAt(), 950);
    site(Castle, castleAt(), 430);
    site(VillageA, settle(float2(-3000 + jA, riverZ(-3000 + jA) + 1300), 420, 11), 780);
    site(VillageB, settle(float2(500 + jB, riverZ(500 + jB) - 1500), 420, 12), 780);
    site(Hamlet, settle(float2(5400 + jH, riverZ(5400 + jH) - 1700), 340, 13), 600);
    site(Tower, summit(float2(-2600, riverZ(-2600) + 3700), 1500), 160);
    site(Windmill, summit(sites[VillageB].at + float2(0, -1300), 700), 120);
    site(Stones, settle(float2(-400, riverZ(-400) + 2900), 220, 14), 240);
    site(Ruin, settle(float2(-4400, riverZ(-4400) - 1500), 260, 15), 300);
    site(Oak, settle(float2(1300, riverZ(1300) + 700), 160, 16), 200);
    site(Lodge, Tarn + float2(260, TarnRadius + 300), 260);

    buildTown(p);
    planChurch(p);
    buildVillage(p, VillageA, 9, Cottage);
    buildVillage(p, VillageB, 8, Cottage);
    buildVillage(p, Hamlet, 4, Cottage);
    addHouse(p, sites[Lodge].at, float2(70, 86), plotLevel(sites[Lodge].at, float2(70, 86)), Hut, facing(sites[Lodge].at, Tarn), 1, Lodge);

    connect(p, Town, Castle, 64);
    connect(p, Town, VillageB, 64);
    connect(p, Town, Hamlet, 56);
    connect(p, Town, Oak, 48);
    connect(p, Oak, Stones, 44);
    connect(p, VillageA, Stones, 52);
    connect(p, VillageA, Ruin, 48);
    connect(p, VillageA, Lodge, 44);
    connect(p, VillageA, Tower, 40);
    connect(p, VillageB, Windmill, 40);
    connect(p, VillageB, Ruin, 48);

    uint farms[3] = { VillageA, VillageB, Hamlet };
    for (uint f = 0; f < 3; f++)
        for (uint k = 0; k < 10; k++)
        {
            uint salt = 500 + f * 16 + k;
            float a = rolled(salt, 1) * TAU, d = 700 + rolled(salt, 2) * 900;
            float2 extent = float2(140, 140) + float2(rolled(salt, 3), rolled(salt, 4)) * 200;
            addField(p, sites[farms[f]].at + float2(cos(a), sin(a)) * d, extent, salt);
        }
    lightRoads(p);
    plan = p;
}
