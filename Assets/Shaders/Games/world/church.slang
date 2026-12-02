// The town's church, a house of its own style standing in the corner of the town the roads leave alone: a long nave
// of dressed stone with tall windows of stained glass between buttresses, both doors open at the end facing the
// square, pews and an altar inside, and at the far end a square tower with an open belfry, its bell, and a slate
// spire on top (the spire is its own mesh, the rest boxes like any house).

static const float2 ChurchExtent = float2(175, 82);       // the nave's half size, long along x
static const float ChurchWalls = 232;
static const float TowerHalf = 46;
static const float BelfryAt = 350;                        // above the floor
static const float SpireFoot = 446, SpireTip = 760;

/// Where the church goes: in the town's corner whose way out lines up least with any other place.
float2 churchAt()
{
    Place town = sites[Town];
    float2 best = town.at;
    float bestWorst = 2;
    for (uint q = 0; q < 4; q++)
    {
        float2 d = float2((q & 1) != 0 ? 1 : -1, (q & 2) != 0 ? 1 : -1);
        float worst = -1;
        for (uint k = 1; k < Sites; k++)
            if (distance(sites[k].at, town.at) < 6000)
                worst = max(worst, dot(normalize(d), normalize(sites[k].at - town.at)));
        if (worst < bestWorst)
        {
            bestWorst = worst;
            best = town.at + d * float2(600, 640);
        }
    }
    return best;
}

/// Plans the church as house `p.church`, its door toward the square.
void planChurch(inout Plan p)
{
    float2 at = churchAt();
    p.church = p.houses;
    addHouse(p, at, ChurchExtent, plotLevel(at, ChurchExtent + float2(TowerHalf * 2, 0)), Church, at.x > sites[Town].at.x ? 0u : 1u, 1, Town);
}

/// The middle of the tower's foot (x, z) and the floor's altitude.
float3 towerFoot(House h)
{
    float out = h.door == 0 ? 1 : -1;
    return float3(h.at.x + out * (h.extent.x + TowerHalf - 2), floorAlt(h), h.at.y);
}

void buildChurch(House h, uint i, uint base, inout uint n)
{
    float f = floorAlt(h), top = ChurchWalls;
    float L = h.extent.x, W = h.extent.y, T = WallThick;
    float ground = h.alt - 4 - f, deep = h.alt - 150 - f;
    // Plinth and floor of stone flags.
    put(base, n, standing(h.at, h.extent + 6, h.alt - 140, f, Ashlar, Whole), i);
    put(base, n, standing(h.at, h.extent - T, f - 1, f + 1.5, Stone, Collides | Drawn | Indoors), i);

    // The door's end: both leaves open inward, a step up to them.
    float gap = 34, head = 168;
    for (uint s = 0; s < 2; s++)
    {
        float side = s == 0 ? -1 : 1;
        put(base, n, furnished(h, float2(-L + T * 0.5, side * (gap + W) * 0.5), float2(T * 0.5, (W - gap) * 0.5), 0, top, Ashlar, Whole), i);
        put(base, n, furnished(h, float2(-L + T + 30, side * (gap - 3)), float2(30, 2.5), 0, head - 2, Door, Collides | Drawn | Casts | Indoors), i);
    }
    put(base, n, furnished(h, float2(-L + T * 0.5, 0), float2(T * 0.5, gap), head, top, Ashlar, Whole), i);
    put(base, n, furnished(h, float2(-L - 4, 0), float2(5, gap + 12), head, head + 14, Stone, Drawn | Casts), i);
    put(base, n, furnished(h, float2(-L - 18, 0), float2(18, gap + 16), ground - 30, -4, Stone, Whole), i);
    // The far end, against the tower.
    put(base, n, furnished(h, float2(L - T * 0.5, 0), float2(T * 0.5, W), 0, top, Ashlar, Whole), i);

    // The long walls: four piers round three tall windows, solid under the sills and over the heads, the glass behind,
    // and a buttress against each middle pier.
    float sill = 64, lintel = 196, half = 19;
    float mids[3] = { -L * 0.52, 0, L * 0.52 };
    for (uint s = 0; s < 2; s++)
    {
        float side = s == 0 ? -1 : 1, v = side * (W - T * 0.5);
        float from = -L;
        for (uint k = 0; k < 4; k++)
        {
            float to = k < 3 ? mids[k] - half : L;
            put(base, n, furnished(h, float2((from + to) * 0.5, v), float2((to - from) * 0.5, T * 0.5), sill, lintel, Ashlar, Whole), i);
            if (k == 1 || k == 2)
                put(base, n, shaped(furnished(h, float2(from - half, side * (W + 9)), float2(12, 10), deep, lintel - 30, Ashlar, Whole), ShapeTaper, 2), i);
            if (k < 3)
                from = mids[k] + half;
        }
        put(base, n, furnished(h, float2(0, v), float2(L, T * 0.5), 0, sill, Ashlar, Whole), i);
        put(base, n, furnished(h, float2(0, v), float2(L, T * 0.5), lintel, top, Ashlar, Whole), i);
        put(base, n, furnished(h, float2(0, v), float2(L - T, 1.5), sill, lintel, Stained, Collides | Drawn), i);
    }

    // The roof's shadow, as a house's.
    float rise = ridgeRise(h);
    for (uint step = 0; step < 2; step++)
    {
        float share = step == 0 ? 0.62 : 0.3;
        put(base, n, standing(h.at, float2(L - 2, W * share), f + top - 2, f + top + rise * (1 - share) - roofThickness(h) - 3, Timber, Casts), i);
    }

    // Pews in two blocks down the nave, the altar at the far end on its step.
    for (uint k = 0; k < 8; k++)
    {
        float u = -L * 0.5 + float(k / 2) * 52, side = (k & 1) != 0 ? 1 : -1;
        put(base, n, furnished(h, float2(u, side * W * 0.42), float2(9, W * 0.3), 0, 22, Timber, Whole | Indoors), i);
    }
    put(base, n, furnished(h, float2(L - T - 40, 0), float2(40, W - T - 4), 0, 10, Stone, Whole | Indoors), i);
    put(base, n, furnished(h, float2(L - T - 30, 0), float2(16, 40), 10, 48, Ashlar, Whole | Indoors), i);
    put(base, n, furnished(h, float2(L - T - 30, 0), float2(18, 42), 48, 52, Cloth, Collides | Drawn | Indoors), i);

    // The tower: solid to the belfry, four corner piers round the open belfry and the bell hung in it, a band on top.
    float3 t = towerFoot(h);
    float2 c = t.xy, e = float2(TowerHalf);
    put(base, n, standing(float2(c.x, t.z), e, h.alt - 140, f + BelfryAt, Ashlar, Whole), i);
    for (uint k = 0; k < 4; k++)
    {
        float2 corner = float2((k & 1) != 0 ? 1 : -1, (k & 2) != 0 ? 1 : -1) * (TowerHalf - 11);
        put(base, n, standing(float2(c.x, t.z) + corner, float2(11), f + BelfryAt, f + SpireFoot - 22, Ashlar, Whole), i);
    }
    put(base, n, shaped(standing(float2(c.x, t.z), float2(17), f + BelfryAt + 26, f + BelfryAt + 62, Iron, Drawn | Casts), ShapeFlare, 3), i);
    put(base, n, standing(float2(c.x, t.z), e + 4, f + SpireFoot - 22, f + SpireFoot, Stone, Whole), i);
}

uint spireShows()
{
    if (plan.church >= plan.houses)
        return 0;
    House h = houses[plan.church];
    float3 t = towerFoot(h);
    return inView(float3(t.x, -(t.y + (SpireFoot + SpireTip) * 0.5), t.z), 260, 16000) ? 1 : 0;
}

/// The spire: four steep slate faces from the tower's band to a point, a gilt ball and a cross on the tip.
[MeshDraw(16, 10, shade: spireLook, task: spireShows, copies: 1)]
MeshPart spire(MeshPart m)
{
    House h = houses[plan.church];
    float3 t = towerFoot(h);
    float3 foot = float3(t.x, -(t.y + SpireFoot), t.z), tip = float3(t.x, -(t.y + SpireTip), t.z);
    uint k = min(m.thread, 15u);
    float3 p;
    float part = 0;
    if (k < 4)
        p = foot + float3((k & 1) != 0 ? 1 : -1, 0, (k & 2) != 0 ? 1 : -1) * (TowerHalf + 6);
    else if (k == 4)
        p = tip;
    else if (k < 8)
    {
        // The ball: a little diamond round the tip.
        uint q = k - 5;
        p = tip + (q == 0 ? float3(-7, 6, 0) : q == 1 ? float3(7, 6, 0) : float3(0, -6, 0));
        part = 1;
    }
    else
    {
        // The cross: an upright and an arm, each a thin bar facing both ways.
        uint q = k - 8, bar = q / 4, c = q % 4;
        float3 a = bar == 0 ? tip + float3(0, -4, 0) : tip + float3(-9, -22, 0);
        float3 b = bar == 0 ? tip + float3(0, -36, 0) : tip + float3(9, -22, 0);
        float3 w = bar == 0 ? float3(1.6, 0, 0) : float3(0, 1.6, 0);
        p = ((c & 1) != 0 ? b : a) + ((c & 2) != 0 ? w : -w);
        part = 1;
    }
    m.seen(p, float3(0, -1, 0), eyeOn(boxSize));
    m.corner.colour = float4(part, 0, 0, 1);
    uint tri = min(m.thread, 9u);
    uint o = 8 + 4 * ((tri - 6) / 2);
    m.triangle = tri < 4 ? uint3(uint[4](0, 1, 3, 2)[tri], uint[4](1, 3, 2, 0)[tri], 4)
        : tri < 6 ? uint3(5, 6, 7)
        : (tri & 1) == 0 ? uint3(o, o + 1, o + 2) : uint3(o + 1, o + 3, o + 2);
    return m;
}

GBuffer spireLook(ItemInput i)
{
    House h = houses[plan.church];
    float3 w = i.world;
    float3 n = facetNormal(w);
    float3 c;
    float shine;
    if (i.colour.r > 0.5)
    {
        c = float3(0.62, 0.47, 0.18);
        shine = 300;
    }
    else
    {
        // Slate in fish-scale courses down from the tip, streaked lighter where the rain runs.
        float3 t = towerFoot(h);
        float down = t.y + SpireTip + w.y;
        float across = dot(w.xz - t.xz, abs(n.x) > abs(n.z) ? float2(0, 1) : float2(1, 0));
        float2 scale = float2(across / 9 + floor(down / 8) * 0.5, down / 8);
        float2 f = frac(scale);
        float edge = smoothstep(0.75, 1.0, length(float2(f.x - 0.5, f.y) * float2(1.4, 1)));
        float pick = random(floor(scale) + h.seed * 7);
        c = lerp(float3(0.13, 0.14, 0.16), float3(0.23, 0.24, 0.26), pick) * (1 - edge * 0.5);
        c = lerp(c, float3(0.3, 0.31, 0.3), smoothstep(0.55, 0.85, noise.fbm(float2(across / 30, down / 160), 3)) * 0.35);
        shine = 28;
    }
    GBuffer g;
    g.albedo = float4(c, shine);
    g.normal = float4(n, 0);
    g.world = float4(w, 1);
    return g;
}
