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
    put(base, n, standing(h.at, h.extent - T, f - 1, f + 1.5, Stone, Collides | Visible | Indoors), i);

    // The door's end: both leaves open inward, a step up to them.
    float gap = 34, head = 168;
    for (uint s = 0; s < 2; s++)
    {
        float side = s == 0 ? -1 : 1;
        put(base, n, furnished(h, float2(-L + T * 0.5, side * (gap + W) * 0.5), float2(T * 0.5, (W - gap) * 0.5), 0, top, Ashlar, Whole), i);
        put(base, n, furnished(h, float2(-L + T + 30, side * (gap - 3)), float2(30, 2.5), 0, head - 2, Door, Collides | Visible | Casts | Indoors), i);
    }
    put(base, n, furnished(h, float2(-L + T * 0.5, 0), float2(T * 0.5, gap), head, top, Ashlar, Whole), i);
    put(base, n, furnished(h, float2(-L - 4, 0), float2(5, gap + 12), head, head + 14, Stone, Visible | Casts), i);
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
        put(base, n, furnished(h, float2(0, v), float2(L - T, 1.5), sill, lintel, Stained, Collides | Visible), i);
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
    put(base, n, furnished(h, float2(L - T - 30, 0), float2(18, 42), 48, 52, Cloth, Collides | Visible | Indoors), i);

    // The tower: solid to the belfry, four corner piers round the open belfry and the bell hung in it, a band on top.
    float3 t = towerFoot(h);
    float2 c = t.xy, e = float2(TowerHalf);
    put(base, n, standing(float2(c.x, t.z), e, h.alt - 140, f + BelfryAt, Ashlar, Whole), i);
    for (uint k = 0; k < 4; k++)
    {
        float2 corner = float2((k & 1) != 0 ? 1 : -1, (k & 2) != 0 ? 1 : -1) * (TowerHalf - 11);
        put(base, n, standing(float2(c.x, t.z) + corner, float2(11), f + BelfryAt, f + SpireFoot - 22, Ashlar, Whole), i);
    }
    put(base, n, shaped(standing(float2(c.x, t.z), float2(17), f + BelfryAt + 26, f + BelfryAt + 62, Iron, Visible | Casts), ShapeFlare, 3), i);
    put(base, n, standing(float2(c.x, t.z), e + 4, f + SpireFoot - 22, f + SpireFoot, Stone, Whole), i);
}

Stored<uint> spireMade;                             // the world (`planted`) the entity was made for

/// The church's spire: which house it crowns.
[Component]
struct ChurchSpire
{
    uint house;
};

/// The material the spire is: fish-scale slate courses and a gilt ball and cross.
[Tag] struct SlateSpire {};

[System(Init, 1, over: 1)]
void makeSpire(uint i)
{
    if (planted == 0 || spireMade == planted)
        return;
    if (plan.church >= plan.houses)
        return;
    Entity e = world.spawn();
    world.set(e, ChurchSpire(plan.church));
    world.tag<Spire>(e);
    world.material<SlateSpire>(e);
}

[System(Init)]
void unmakeSpire(Entity e, ChurchSpire s)
{
    if (planted != 0 && spireMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeSpire(uint i) => spireMade = planted;

/// The spire's shape: meshlet 0 is the four steep slate faces, meshlet 1 the gilt ball and cross on the tip.
[Tag]
struct Spire : IGeometry
{
    static uint meshlets(Entity e) { return 2; }
    static uint2 counts(Entity e, uint m) { return m == 0 ? uint2(5, 4) : uint2(11, 6); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        House h = houses[world.get<ChurchSpire>(e).house];
        float3 t = towerFoot(h);
        float3 foot = float3(t.x, -(t.y + SpireFoot), t.z), tip = float3(t.x, -(t.y + SpireTip), t.z);
        MeshVertex v = {};
        if (m == 0)
        {
            v.position = k < 4
                ? foot + float3((k & 1) != 0 ? 1 : -1, 0, (k & 2) != 0 ? 1 : -1) * (TowerHalf + 6)
                : tip;
        }
        else if (k < 3)
        {
            // The ball: a little diamond round the tip.
            v.position = tip + (k == 0 ? float3(-7, 6, 0) : k == 1 ? float3(7, 6, 0) : float3(0, -6, 0));
        }
        else
        {
            // The cross: an upright and an arm, each a thin bar facing both ways.
            uint q = k - 3, bar = q / 4, c = q % 4;
            float3 a = bar == 0 ? tip + float3(0, -4, 0) : tip + float3(-9, -22, 0);
            float3 b = bar == 0 ? tip + float3(0, -36, 0) : tip + float3(9, -22, 0);
            float3 w = bar == 0 ? float3(1.6, 0, 0) : float3(0, 1.6, 0);
            v.position = ((c & 1) != 0 ? b : a) + ((c & 2) != 0 ? w : -w);
        }
        v.normal = float3(0, -1, 0);
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint tri)
    {
        if (m == 0)
            return uint3(uint[4](0, 1, 3, 2)[tri], uint[4](1, 3, 2, 0)[tri], 4);
        if (tri < 2)
            return uint3(0, 1, 2);
        uint o = 3 + 4 * ((tri - 2) / 2);
        return (tri & 1) == 0 ? uint3(o, o + 1, o + 2) : uint3(o + 1, o + 3, o + 2);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        House h = houses[world.get<ChurchSpire>(e).house];
        float3 t = towerFoot(h);
        return inView(float3(t.x, -(t.y + (SpireFoot + SpireTip) * 0.5), t.z), 260, 16000);
    }
};

[MeshDraw(shade: spireSeen, counts: spireCounts, copies: spires)]
MeshPart spireDrawn(MeshPart m) => spires.drawn(m, clusters, eyeOn(boxSize));
uint2 spireCounts() => spires.counts(clusters);
IdTexels spireSeen(ItemInput i) => spires.seen(i, clusters);

/// Church spire slate and gilt: the G-buffer at the pixels showing it.
[Pixels]
void slateSpire(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<SlateSpire>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<SlateSpire>(clusters);
    if (!p.found)
        return;
    House h = houses[world.get<ChurchSpire>(p.entity).house];
    float3 w = p.position;
    float3 n = p.facet;
    float3 c;
    float shine;
    if (p.meshlet == 1)
    {
        c = float3(0.62, 0.47, 0.18);
        shine = 300;
    }
    else
    {
        // Slate in fish-scale courses down from the tip, streaked lighter where the rain runs.
        float3 tf = towerFoot(h);
        float down = tf.y + SpireTip + w.y;
        float across = dot(w.xz - tf.xz, abs(n.x) > abs(n.z) ? float2(0, 1) : float2(1, 0));
        float2 scale = float2(across / 9 + floor(down / 8) * 0.5, down / 8);
        float2 f = frac(scale);
        float edge = smoothstep(0.75, 1.0, length(float2(f.x - 0.5, f.y) * float2(1.4, 1)));
        float pick = random(floor(scale) + h.seed * 7);
        c = lerp(float3(0.13, 0.14, 0.16), float3(0.23, 0.24, 0.26), pick) * (1 - edge * 0.5);
        c = lerp(c, float3(0.3, 0.31, 0.3), smoothstep(0.55, 0.85, noise.fbm(float2(across / 30, down / 160), 3)) * 0.35);
        shine = 28;
    }
    gAlbedo[t.pixel] = float4(c, shine);
    gNormal[t.pixel] = float4(n, 0);
    gWorld[t.pixel] = float4(w, 1);
}

/// The churchyard beside the nave, on the side away from the square: its middle and half size.
float4 churchyard()
{
    House h = houses[plan.church];
    float out = h.at.y > sites[Town].at.y ? 1 : -1;
    return float4(h.at + float2(0, out * (h.extent.y + 150)), h.extent.x + 40, 128);
}

bool inChurchyard(float2 xz, float margin)
{
    if (plan.church >= plan.houses)
        return false;
    float4 y = churchyard();
    return all(abs(xz - y.xy) < y.zw + margin);
}

/// A run of low rubble wall from `a` to `b`, in lengths that each follow the ground under them.
void yardWall(inout Builder b, float2 from, float2 to)
{
    float span = distance(from, to);
    uint pieces = max(uint(span / 64), 1u);
    float2 way = (to - from) / span;
    for (uint k = 0; k < pieces; k++)
    {
        float2 p0 = from + way * span * float(k) / float(pieces), p1 = from + way * span * float(k + 1) / float(pieces);
        float2 m = (p0 + p1) * 0.5;
        float low = min(min(altitudeAt(p0), altitudeAt(p1)), altitudeAt(m));
        float2 e = abs(way.x) > 0.5 ? float2(span / float(pieces) * 0.5 + 6, 8) : float2(8, span / float(pieces) * 0.5 + 6);
        lay(b, shaped(standing(m, e, low - 30, altitudeAt(m) + 40, Moss, Whole), ShapeBox, 3));
    }
}

/// The churchyard: a low wall on three sides with a gap for the path at the square's end, rows of headstones, a few
/// stone crosses and table tombs.
void buildChurchyard(inout Builder b)
{
    if (plan.church >= plan.houses)
        return;
    House h = houses[plan.church];
    float4 y = churchyard();
    float2 c = y.xy, e = y.zw;
    float out = c.y > h.at.y ? 1 : -1, toSquare = h.door == 0 ? -1 : 1;
    float far = c.y + out * e.y, near = c.y - out * e.y;
    yardWall(b, float2(c.x - e.x, far), float2(c.x + e.x, far));
    yardWall(b, float2(c.x - toSquare * e.x, near), float2(c.x - toSquare * e.x, far));
    // The square's end, the gap for the path in the middle.
    float gx = c.x + toSquare * e.x;
    yardWall(b, float2(gx, near), float2(gx, c.y - out * 30));
    yardWall(b, float2(gx, c.y + out * 34), float2(gx, far));
    for (uint k = 0; k < 2; k++)
        block(b, float2(gx, c.y + out * (k == 0 ? -40 : 44)), float2(11), altitudeAt(float2(gx, c.y)) - 20, altitudeAt(float2(gx, c.y)) + 62, Ashlar);

    // The graves, in rows along the nave, each stone its own height and a little out of line.
    for (uint r = 0; r < 4; r++)
        for (uint k = 0; k < 7; k++)
        {
            float2 jig = (random2(float2(r * 7 + k, 81)) - 0.5) * float2(18, 14);
            float2 at = c + float2((float(k) - 3) * (e.x - 50) / 3, (float(r) - 1.5) * 52 * out) + jig;
            if (abs(at.y - c.y) < 40 && abs(at.x - gx) < e.x * 0.5)
                continue;
            float g = altitudeAt(at), roll = random(float2(r * 7 + k, 82));
            if (roll < 0.12)
            {
                // A stone cross.
                block(b, at, float2(3.5, 3), g - 10, g + 52, Stone);
                block(b, at + float2(0, 0), float2(13, 3), g + 32, g + 40, Stone, Visible | Casts);
            }
            else if (roll < 0.2)
                // A table tomb.
                lay(b, shaped(standing(at + float2(0, out * 8), float2(26, 15), g - 10, g + 22, Ashlar, Whole), ShapeFlare, 2));
            else
                lay(b, shaped(standing(at, float2(9 + roll * 5, 2.5), g - 10, g + 22 + roll * 22, roll < 0.6 ? Stone : Moss, Whole), ShapeTaper, 1.5));
        }
}
