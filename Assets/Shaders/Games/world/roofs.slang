// The roofs: a gable roof a house, one mesh workgroup each. Two thick slopes overhanging the walls, their undersides
// (seen from inside, rafters and all), the gable ends filled in with the house's own wall, the eaves' and the verges'
// edges, and a ridge cap. Thatch on the cottages, red clay tiles in the town and on the barns, slate on the hut.

static const float Overhang = 22;

float roofThickness(House h) => h.style == Cottage ? 18 : 7;

/// A world point from roof terms: `a` along the ridge, `b` across it, `alt` up.
float3 roofPoint(House h, float a, float b, float alt) => ridgeAlongX(h) ? float3(a, -alt, b) : float3(b, -alt, a);
float3 roofWay(House h, float a, float b, float y) => normalize(ridgeAlongX(h) ? float3(a, y, b) : float3(b, y, a));

Stored<uint> roofsMade;                             // the world (`planted`) the entities were made for

/// A house's gable roof: which house it covers.
[Component]
struct Roof
{
    uint house;
};

/// The material gable roofs are: thatch, clay tiles, slate, undersides and gable walls.
[Tag] struct RoofTile {};

[System(Init, over: MostHouses)]
void makeRoofs(uint k)
{
    if (planted == 0 || roofsMade == planted)
        return;
    if (k >= plan.houses)
        return;
    Entity e = world.spawn();
    world.set(e, Roof(k));
    world.tag<GableRoof>(e);
    world.material<RoofTile>(e);
}

[System(Init)]
void unmakeRoofs(Entity e, Roof r)
{
    if (planted != 0 && roofsMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeRoofs(uint i) => roofsMade = planted;

/// A house's gable roof shape: slopes, undersides, gables, eaves, verges and ridge cap (54 corners, 26 tris).
[Tag]
struct GableRoof : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(54, 26); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        House h = houses[world.get<Roof>(e).house];
        bool alongX = ridgeAlongX(h);
        float ca = alongX ? h.at.x : h.at.y, cb = alongX ? h.at.y : h.at.x;
        float ea = alongX ? h.extent.x : h.extent.y, eb = alongX ? h.extent.y : h.extent.x;
        float top = floorAlt(h) + wallHeight(h), rise = ridgeRise(h), th = roofThickness(h);
        float slope = rise / eb;
        float w = eb + Overhang, eave = top - Overhang * slope, ridge = top + rise;
        float a0 = ca - ea - Overhang * 0.7, a1 = ca + ea + Overhang * 0.7;

        MeshVertex v = {};
        if (k < 16)
        {
            // The slopes (0..7) and their undersides (8..15): a quad each side.
            bool under = k >= 8;
            uint q = k % 8, side = q / 4, c = q % 4;
            float sgn = side == 0 ? -1 : 1;
            float drop = under ? th : 0;
            float a = (c & 1) != 0 ? a1 : a0;
            v.position = (c & 2) != 0 ? roofPoint(h, a, cb, ridge - drop * 1.3) : roofPoint(h, a, cb + sgn * w, eave - drop);
            v.normal = roofWay(h, 0, sgn * rise, -eb) * (under ? -1 : 1);
        }
        else if (k < 22)
        {
            // The gable ends, the wall carried up to the roof.
            uint g = (k - 16) / 3, c = (k - 16) % 3;
            float a = g == 0 ? ca - ea : ca + ea;
            v.position = c == 0 ? roofPoint(h, a, cb - eb, top) : c == 1 ? roofPoint(h, a, cb + eb, top) : roofPoint(h, a, cb, ridge - th);
            v.normal = roofWay(h, g == 0 ? -1 : 1, 0, 0);
        }
        else if (k < 30)
        {
            // The eaves' edges.
            uint q = k - 22, side = q / 4, c = q % 4;
            float sgn = side == 0 ? -1 : 1;
            float a = (c & 1) != 0 ? a1 : a0;
            v.position = roofPoint(h, a, cb + sgn * w, eave - ((c & 2) != 0 ? th : 0));
            v.normal = roofWay(h, 0, sgn, 0.3);
        }
        else if (k < 46)
        {
            // The verges: each slope's end at each gable.
            uint q = k - 30, end = q / 8, side = (q / 4) % 2, c = q % 4;
            float sgn = side == 0 ? -1 : 1;
            float a = end == 0 ? a0 : a1;
            bool low = (c & 2) != 0;
            v.position = (c & 1) != 0 ? roofPoint(h, a, cb, ridge - (low ? th * 1.3 : 0)) : roofPoint(h, a, cb + sgn * w, eave - (low ? th : 0));
            v.normal = roofWay(h, end == 0 ? -1 : 1, 0, 0);
        }
        else
        {
            // The ridge cap.
            uint q = k - 46, side = q / 4, c = q % 4;
            float sgn = side == 0 ? -1 : 1;
            float a = (c & 1) != 0 ? a1 + 2 : a0 - 2;
            float cap = h.style == Cottage ? 14 : 6;
            v.position = (c & 2) != 0 ? roofPoint(h, a, cb, ridge + cap * 0.6) : roofPoint(h, a, cb + sgn * cap, ridge - cap * 0.4);
            v.normal = roofWay(h, 0, sgn, -1);
        }
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        uint first = t < 8 ? (t / 2) * 4 : t < 10 ? 16 + (t - 8) * 3 : 22 + ((t - 10) / 2) * 4;
        if (t >= 8 && t < 10)
            return uint3(first, first + 1, first + 2);
        return (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        House h = houses[world.get<Roof>(e).house];
        float f = floorAlt(h);
        return inView(float3(h.at.x, -(f + wallHeight(h)), h.at.y), length(h.extent) + 60, 9000);
    }
};

[MeshDraw(shade: roofSeen, counts: roofCounts, copies: houseRoofs)]
MeshPart roofDrawn(MeshPart m) => houseRoofs.drawn(m, clusters, eyeOn(boxSize));
uint2 roofCounts() => houseRoofs.counts(clusters);
IdTexels roofSeen(ItemInput i) => houseRoofs.seen(i, clusters);

float roofRelief(House h, uint part, float a, float down)
{
    if (part == 1)
        return step(0.75, frac(a / 34));
    if (h.style == Cottage)
    {
        float course = frac(down / 15);
        float straw = noise.perlin(float2(a / 0.9, down / 7)) * 0.6 + noise.perlin(float2(a / 4, down / 3)) * 0.4;
        return straw * 0.8 + course * 0.5;
    }
    float2 tile = float2(a / 15 + floor(down / 13) * 0.5, down / 13);
    float2 f = frac(tile);
    float lap = smoothstep(0.65, 1.0, f.y) * 0.5 + (1 - smoothstep(0.0, 0.08, min(f.x, 1 - f.x))) * 0.4;
    return 1 - lap;
}

/// Gable roofs: the G-buffer at the pixels showing them.
[Pixels]
void roofTile(ItemInput i, Canvas canvas)
{
    TilePixel tp = tiles.pixel<RoofTile>(canvas);
    if (!tp.inside)
        return;
    VisPoint p = seen().at(tp.pixel, eyeOn(canvas.size), tp.centred).on<RoofTile>(clusters);
    if (!p.found)
        return;
    House h = houses[world.get<Roof>(p.entity).house];
    float3 n = normalize(p.normal);
    float3 w = p.position;
    uint part = p.triangle < 4 ? 0u : p.triangle < 8 ? 1u : p.triangle < 10 ? 2u : p.triangle < 22 ? 3u : 4u;
    bool alongX = ridgeAlongX(h);
    float a = alongX ? w.x : w.z;
    float down = abs((alongX ? w.z : w.x) - (alongX ? h.at.y : h.at.x));
    float3 c;
    float shine = 8;
    float relief = 0;
    if (part == 2)
    {
        // The gable: the house's own wall.
        Solid wall = solid(float3(h.at.x - h.extent.x, -(floorAlt(h) + wallHeight(h) + ridgeRise(h)), h.at.y - h.extent.y),
            float3(h.at.x + h.extent.x, -floorAlt(h), h.at.y + h.extent.y), wallLook(h), Visible);
        wall.seed = h.seed;
        Look l = lookOf(wall, w, n);
        gAlbedo[tp.pixel] = float4(l.albedo, l.shine);
        gNormal[tp.pixel] = float4(n, l.glow);
        gWorld[tp.pixel] = float4(w, 1);
        return;
    }
    if (part == 1)
    {
        // Under the roof: rafters across the boards.
        float rafter = step(0.75, frac(a / 34));
        c = lerp(float3(0.16, 0.11, 0.07), float3(0.09, 0.06, 0.04), rafter) * (0.8 + 0.3 * noise.perlin(float2(a / 3, down / 20)));
        relief = rafter;
    }
    else if (h.style == Cottage)
    {
        // Thatch: courses of straw down the slope, combed, darkened and mossy with age.
        float course = frac(down / 15);
        float straw = noise.perlin(float2(a / 0.9, down / 7)) * 0.6 + noise.perlin(float2(a / 4, down / 3)) * 0.4;
        float age = noise.fbm(float2(a, down) / 60 + h.seed * 5, 4);
        c = lerp(float3(0.30, 0.25, 0.15), float3(0.52, 0.44, 0.27), straw) * (0.7 + 0.3 * smoothstep(0.0, 0.5, course));
        c = lerp(c, float3(0.22, 0.2, 0.14), smoothstep(0.45, 0.8, age) * 0.7);
        c = lerp(c, float3(0.16, 0.2, 0.08), smoothstep(0.65, 0.85, age + straw * 0.2) * 0.6);
        if (part == 4)
            c *= 0.75;
        relief = straw * 0.8 + course * 0.5;
    }
    else
    {
        // Clay tiles (slate on the hut): rows overlapping down the slope, each tile its own shade.
        float2 tile = float2(a / 15 + floor(down / 13) * 0.5, down / 13);
        float2 f = frac(tile);
        float lap = smoothstep(0.65, 1.0, f.y) * 0.5 + (1 - smoothstep(0.0, 0.08, min(f.x, 1 - f.x))) * 0.4;
        float pick = random(floor(tile) + h.seed * 13);
        float3 clay = h.style == Hut || h.style == Church ? lerp(float3(0.13, 0.14, 0.15), float3(0.24, 0.25, 0.27), pick)
            : lerp(float3(0.36, 0.15, 0.09), float3(0.55, 0.27, 0.15), pick);
        float lichen = smoothstep(0.6, 0.85, noise.fbm(float2(a, down) / 40 + h.seed, 4));
        c = lerp(clay * (1 - lap * 0.6), float3(0.38, 0.38, 0.3), lichen * 0.5);
        shine = 22;
        relief = 1 - lap;
    }
    float3 t = normalize(cross(abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0), n));
    float slope = (roofRelief(h, part, a + 0.5, down) - relief) * 0.6;
    n = normalize(n + t * slope);
    if (h.style == Church && part == 0)
        c *= 0.72;
    gAlbedo[tp.pixel] = float4(c, shine);
    gNormal[tp.pixel] = float4(n, 0);
    gWorld[tp.pixel] = float4(w, 1);
}
