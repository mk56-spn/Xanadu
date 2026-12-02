// The roofs: a gable roof a house, one mesh workgroup each. Two thick slopes overhanging the walls, their undersides
// (seen from inside, rafters and all), the gable ends filled in with the house's own wall, the eaves' and the verges'
// edges, and a ridge cap. Thatch on the cottages, red clay tiles in the town and on the barns, slate on the hut.

static const float Overhang = 22;

float roofThickness(House h) => h.style == Cottage ? 18 : 7;

/// A world point from roof terms: `a` along the ridge, `b` across it, `alt` up.
float3 roofPoint(House h, float a, float b, float alt) => ridgeAlongX(h) ? float3(a, -alt, b) : float3(b, -alt, a);
float3 roofWay(House h, float a, float b, float y) => normalize(ridgeAlongX(h) ? float3(a, y, b) : float3(b, y, a));

uint roofShows()
{
    if (copy >= plan.houses)
        return 0;
    House h = houses[copy];
    float f = floorAlt(h);
    return inView(float3(h.at.x, -(f + wallHeight(h)), h.at.y), length(h.extent) + 60, 9000) ? 1 : 0;
}

[MeshDraw(54, 26, shade: roofLook, task: roofShows, copies: MostHouses)]
MeshPart roofs(MeshPart m)
{
    House h = houses[copy];
    bool alongX = ridgeAlongX(h);
    float ca = alongX ? h.at.x : h.at.y, cb = alongX ? h.at.y : h.at.x;
    float ea = alongX ? h.extent.x : h.extent.y, eb = alongX ? h.extent.y : h.extent.x;
    float top = floorAlt(h) + wallHeight(h), rise = ridgeRise(h), th = roofThickness(h);
    float slope = rise / eb;
    float w = eb + Overhang, eave = top - Overhang * slope, ridge = top + rise;
    float a0 = ca - ea - Overhang * 0.7, a1 = ca + ea + Overhang * 0.7;

    uint k = min(m.thread, 53u);
    float3 p, n;
    float part = 0;
    if (k < 16)
    {
        // The slopes (0..7) and their undersides (8..15): a quad each side.
        bool under = k >= 8;
        uint q = k % 8, side = q / 4, c = q % 4;
        float sgn = side == 0 ? -1 : 1;
        float drop = under ? th : 0;
        float a = (c & 1) != 0 ? a1 : a0;
        p = (c & 2) != 0 ? roofPoint(h, a, cb, ridge - drop * 1.3) : roofPoint(h, a, cb + sgn * w, eave - drop);
        n = roofWay(h, 0, sgn * rise, -eb) * (under ? -1 : 1);
        part = under ? 1 : 0;
    }
    else if (k < 22)
    {
        // The gable ends, the wall carried up to the roof.
        uint g = (k - 16) / 3, c = (k - 16) % 3;
        float a = g == 0 ? ca - ea : ca + ea;
        p = c == 0 ? roofPoint(h, a, cb - eb, top) : c == 1 ? roofPoint(h, a, cb + eb, top) : roofPoint(h, a, cb, ridge - th);
        n = roofWay(h, g == 0 ? -1 : 1, 0, 0);
        part = 2;
    }
    else if (k < 30)
    {
        // The eaves' edges.
        uint q = k - 22, side = q / 4, c = q % 4;
        float sgn = side == 0 ? -1 : 1;
        float a = (c & 1) != 0 ? a1 : a0;
        p = roofPoint(h, a, cb + sgn * w, eave - ((c & 2) != 0 ? th : 0));
        n = roofWay(h, 0, sgn, 0.3);
        part = 3;
    }
    else if (k < 46)
    {
        // The verges: each slope's end at each gable.
        uint q = k - 30, end = q / 8, side = (q / 4) % 2, c = q % 4;
        float sgn = side == 0 ? -1 : 1;
        float a = end == 0 ? a0 : a1;
        bool low = (c & 2) != 0;
        p = (c & 1) != 0 ? roofPoint(h, a, cb, ridge - (low ? th * 1.3 : 0)) : roofPoint(h, a, cb + sgn * w, eave - (low ? th : 0));
        n = roofWay(h, end == 0 ? -1 : 1, 0, 0);
        part = 3;
    }
    else
    {
        // The ridge cap.
        uint q = k - 46, side = q / 4, c = q % 4;
        float sgn = side == 0 ? -1 : 1;
        float a = (c & 1) != 0 ? a1 + 2 : a0 - 2;
        float cap = h.style == Cottage ? 14 : 6;
        p = (c & 2) != 0 ? roofPoint(h, a, cb, ridge + cap * 0.6) : roofPoint(h, a, cb + sgn * cap, ridge - cap * 0.4);
        n = roofWay(h, 0, sgn, -1);
        part = 4;
    }
    m.seen(p, n, eyeOn(boxSize));
    m.corner.colour = float4(part, 0, 0, 1);

    uint t = min(m.thread, 25u);
    uint first = t < 8 ? (t / 2) * 4 : t < 10 ? 16 + (t - 8) * 3 : 22 + ((t - 10) / 2) * 4;
    if (t >= 8 && t < 10)
        m.triangle = uint3(first, first + 1, first + 2);
    else
        m.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
    return m;
}

GBuffer roofLook(ItemInput i)
{
    House h = houses[copy];
    float3 n = normalize(i.normal);
    float3 w = i.world;
    uint part = uint(round(i.colour.r));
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
        GBuffer g;
        g.albedo = float4(l.albedo, l.shine);
        g.normal = float4(n, l.glow);
        g.world = float4(w, 1);
        return g;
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
    n = normalize(n + t * (ddx(relief) + ddy(relief)) * 0.6 + n * 0);
    if (h.style == Church && part == 0)
        c *= 0.72;
    GBuffer g;
    g.albedo = float4(c, shine);
    g.normal = float4(n, 0);
    g.world = float4(w, 1);
    return g;
}
