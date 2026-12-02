// The landmarks, the bridges and the lamp posts, a thread each. The castle on its crag (curtain walls with a gate,
// round corner towers, a wall-walk behind battlements and steps up to it, and a hollow keep whose stair climbs its
// inside walls to a roof you can look out from); the watchtower on its peak, climbed the same way, a beacon on top;
// the windmill; the ring of standing stones; the broken chapel; the town's well and market stalls; the stone bridges.

static const uint CastleSlots = 320, TowerSlots = 120, MillSlots = 24, StoneSlots = 40, RuinSlots = 64, TownSlots = 64,
    YardSlots = 80;

uint landmarkBase(uint k) => LandmarkAt + uint[7](0, 320, 440, 464, 504, 568, 632)[k];
uint landmarkSlots(uint k) => uint[7](CastleSlots, TowerSlots, MillSlots, StoneSlots, RuinSlots, TownSlots, YardSlots)[k];

struct Builder
{
    uint at;
    uint end;
    uint made;
};

Builder builderFor(uint first, uint count) { Builder b = { first, first + count, 0 }; return b; }

void lay(inout Builder b, Solid s)
{
    if (b.at + b.made >= b.end)
        return;
    s.seed = random(float2(b.at, b.made));
    solids[b.at + b.made] = s;
    b.made++;
}

void layRest(inout Builder b)
{
    for (uint k = b.at + b.made; k < b.end; k++)
        solids[k] = noSolid();
}

/// A box by its ground-plane middle and altitudes.
void block(inout Builder b, float2 xz, float2 extent, float bottom, float top, uint look, uint flags = Whole) =>
    lay(b, standing(xz, extent, bottom, top, look, flags));

/// Battlements along a wall top from `a` to `b` (ground points) at altitude `top`, `thick` deep.
void merlons(inout Builder bd, float2 a, float2 b, float top, float thick, uint look)
{
    float span = distance(a, b);
    uint n = uint(span / 34);
    float2 way = (b - a) / max(span, 1);
    for (uint k = 0; k < n; k++)
    {
        float2 m = a + way * ((float(k) + 0.5) * span / float(n));
        float2 e = abs(way.x) > 0.5 ? float2(9, thick) : float2(thick, 9);
        block(bd, m, e, top, top + 24, look);
    }
}

/// A stair of floating stone slabs climbing round the inside of a square room of inner half side `inner` round
/// `middle`, from `from` to `to` (altitudes), 4 steps a side and a landing at each corner. Returns the corner it
/// arrives at.
uint spiralStairs(inout Builder b, float2 middle, float inner, float from, float to, uint look)
{
    float width = 34, rise = 20;
    float alt = from;
    uint side = 0;
    float2 corners[4] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, 1) };
    while (alt + rise <= to && b.at + b.made + 1 < b.end)
    {
        float2 c0 = middle + corners[side % 4] * (inner - width * 0.5);
        float2 c1 = middle + corners[(side + 1) % 4] * (inner - width * 0.5);
        float2 way = normalize(c1 - c0);
        float run = distance(c0, c1) - width;
        for (uint k = 0; k < 4 && alt + rise <= to; k++)
        {
            alt += rise;
            float2 m = c0 + way * (width * 0.5 + run * (float(k) + 0.5) / 4);
            float2 e = abs(way.x) > 0.5 ? float2(run / 8, width * 0.5) : float2(width * 0.5, run / 8);
            block(b, m, e, alt - 16, alt, look);
        }
        // The landing at the next corner, one more step up.
        alt += rise;
        block(b, c1, float2(width * 0.5), alt - 16, alt, look);
        side++;
    }
    return side % 4;
}

/// A hollow square tower: four walls `thick` thick round `middle`, a door in the -z wall, a stair up inside to a
/// floor at its top with a hole where the stair arrives, and battlements round the roof.
void hollowTower(inout Builder b, float2 middle, float outer, float thick, float from, float tall, uint look)
{
    float top = from + tall, inner = outer - thick;
    float door = 36;
    // Walls: the -z one cut for the door.
    block(b, middle + float2(-outer + thick * 0.5, 0), float2(thick * 0.5, outer), from - 80, top, look);
    block(b, middle + float2(outer - thick * 0.5, 0), float2(thick * 0.5, outer), from - 80, top, look);
    block(b, middle + float2(0, outer - thick * 0.5), float2(inner, thick * 0.5), from - 80, top, look);
    block(b, middle + float2(-(inner + door) * 0.5, -outer + thick * 0.5), float2((inner - door) * 0.5, thick * 0.5), from - 80, top, look);
    block(b, middle + float2((inner + door) * 0.5, -outer + thick * 0.5), float2((inner - door) * 0.5, thick * 0.5), from - 80, top, look);
    block(b, middle + float2(0, -outer + thick * 0.5), float2(door, thick * 0.5), from + 92, top, look);
    block(b, middle + float2(0, -outer + thick * 0.5), float2(door + 8, thick * 0.5 + 3), from + 92, from + 100, Timber, Visible | Casts);
    block(b, middle, float2(inner), from - 2, from + 1, Stone, Collides | Visible | Indoors);
    uint arrive = spiralStairs(b, middle, inner, from, top - 4, look);
    // The roof floor, open over the corner the stair comes up at.
    float2 hole = float2[4](float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, 1))[arrive];
    float gap = 40;
    block(b, middle + float2(-hole.x * gap * 0.5, 0), float2(inner - gap * 0.5, inner), top - 16, top, Planks);
    block(b, middle + float2(hole.x * (inner - gap * 0.5), -hole.y * gap * 0.5), float2(gap * 0.5, inner - gap * 0.5), top - 16, top, Planks);
    merlons(b, middle + float2(-outer, -outer + 9), middle + float2(outer, -outer + 9), top, 9, look);
    merlons(b, middle + float2(-outer, outer - 9), middle + float2(outer, outer - 9), top, 9, look);
    merlons(b, middle + float2(-outer + 9, -outer + 18), middle + float2(-outer + 9, outer - 18), top, 9, look);
    merlons(b, middle + float2(outer - 9, -outer + 18), middle + float2(outer - 9, outer - 18), top, 9, look);
}

void buildCastle(inout Builder b)
{
    Place s = sites[Castle];
    float2 c = s.at;
    float a = s.alt, wall = 210, half = 300, thick = 28;
    // The gate faces the town.
    float2 toTown = townAt() - c;
    uint gate = abs(toTown.x) > abs(toTown.y) ? (toTown.x < 0 ? 0u : 1u) : (toTown.y < 0 ? 2u : 3u);
    for (uint side = 0; side < 4; side++)
    {
        float2 outward = -inwardOf(side);
        float2 along = float2(-outward.y, outward.x);
        float2 mid = c + outward * (half - thick * 0.5);
        float2 e = abs(outward.x) > 0.5 ? float2(thick * 0.5, half) : float2(half, thick * 0.5);
        if (side == gate)
        {
            float2 ea = abs(outward.x) > 0.5 ? float2(thick * 0.5, (half - 50) * 0.5) : float2((half - 50) * 0.5, thick * 0.5);
            block(b, mid + along * (half + 50) * 0.5, ea, a - 120, a + wall, Ashlar);
            block(b, mid - along * (half + 50) * 0.5, ea, a - 120, a + wall, Ashlar);
            float2 eg = abs(outward.x) > 0.5 ? float2(thick * 0.5 + 6, 50) : float2(50, thick * 0.5 + 6);
            block(b, mid, eg, a + 140, a + wall + 30, Ashlar);
        }
        else
            block(b, mid, e, a - 120, a + wall, Ashlar);
        // The wall-walk behind the battlements.
        float2 ew = abs(outward.x) > 0.5 ? float2(22, half - thick) : float2(half - thick, 22);
        block(b, mid - outward * (thick * 0.5 + 22), ew, a + wall - 14, a + wall, Planks);
        merlons(b, c + outward * (half - 8) - along * half, c + outward * (half - 8) + along * half, a + wall, 8, Ashlar);
        // The round tower at this side's corner.
        float2 corner = c + (outward + along) * half;
        lay(b, shaped(standing(corner, float2(62), a - 140, a + wall + 90, Ashlar, Whole), ShapeOctagon, 0));
        lay(b, shaped(standing(corner, float2(72), a + wall + 90, a + wall + 116, Ashlar, Whole), ShapeFlare, 0));
        lay(b, shaped(standing(corner, float2(48), a + wall + 116, a + wall + 210, Timber, Whole), ShapeTaper, 0));
    }
    // Steps up to the wall-walk against the wall left of the gate's opposite.
    uint back = gate ^ 1u;
    float2 outward = -inwardOf(back), along = float2(-outward.y, outward.x);
    for (uint k = 0; k < 10; k++)
    {
        float2 m = c + outward * (half - thick - 22) + along * (-half + 70 + float(k) * 30);
        float2 e = abs(outward.x) > 0.5 ? float2(20, 15) : float2(15, 20);
        block(b, m, e, a - 10, a + 21 * float(k + 1), Stone);
    }
    // The keep, its door facing the gate.
    hollowTower(b, c + inwardOf(gate) * 40, 104, 22, a, 520, Ashlar);
}

void buildWatchtower(inout Builder b)
{
    Place s = sites[Tower];
    hollowTower(b, s.at, 84, 18, s.alt, 560, Stone);
    // The beacon's brazier on its roof.
    block(b, s.at + float2(30, 30), float2(5), s.alt + 560, s.alt + 600, Iron);
    lay(b, shaped(standing(s.at + float2(30, 30), float2(18), s.alt + 600, s.alt + 614, Hearth, Whole), ShapeFlare, 0));
}

void buildMill(inout Builder b)
{
    Place s = sites[Windmill];
    float a = s.alt;
    lay(b, shaped(standing(s.at, float2(96), a - 60, a + 300, Plaster, Whole), ShapeTaper, 0));
    lay(b, shaped(standing(s.at, float2(74), a + 300, a + 312, Timber, Whole), ShapeFlare, 0));
    lay(b, shaped(standing(s.at, float2(66), a + 312, a + 380, Planks, Whole), ShapeTaper, 0));
    block(b, s.at + float2(0, -90), float2(24, 8), a, a + 86, Door, Visible | Casts);
    block(b, s.at + float2(0, -82), float2(6, 6), a + 335, a + 350, Timber, Visible | Casts);
}

void buildStones(inout Builder b)
{
    Place s = sites[Stones];
    for (uint k = 0; k < 13; k++)
    {
        float t = float(k) / 13 * TAU + random(float2(k, 3)) * 0.1;
        float2 at = s.at + float2(cos(t), sin(t)) * 175;
        float tall = 110 + random(float2(k, 5)) * 60;
        float2 e = abs(cos(t)) > abs(sin(t)) ? float2(12, 26) : float2(26, 12);
        lay(b, shaped(standing(at, e, s.alt - 40, s.alt + tall, Rock, Whole), ShapeBox, 7));
        if (k % 4 == 0)
        {
            float t2 = float(k + 1) / 13 * TAU;
            float2 to = s.at + float2(cos(t2), sin(t2)) * 175;
            float2 m = (at + to) * 0.5;
            lay(b, shaped(standing(m, abs(to - at) * 0.5 + 16, s.alt + tall - 4, s.alt + tall + 22, Rock, Whole), ShapeBox, 6));
        }
    }
    lay(b, shaped(standing(s.at, float2(40, 22), s.alt - 10, s.alt + 34, Rock, Whole), ShapeBox, 8));
}

void buildRuin(inout Builder b)
{
    Place s = sites[Ruin];
    float2 c = s.at;
    float a = s.alt;
    float2 e = float2(120, 220);
    // Each wall in broken lengths of their own height, gaps where the windows were.
    for (uint side = 0; side < 4; side++)
    {
        bool alongZ = side < 2;
        float span = alongZ ? e.y : e.x;
        float2 line = c + (side == 0 ? float2(-e.x, 0) : side == 1 ? float2(e.x, 0) : side == 2 ? float2(0, -e.y) : float2(0, e.y));
        uint pieces = alongZ ? 5u : 3u;
        for (uint k = 0; k < pieces; k++)
        {
            float t0 = -span + 2 * span * float(k) / float(pieces), t1 = -span + 2 * span * float(k + 1) / float(pieces);
            float gap = side == 2 && k == 1 ? 34 : 12;
            float m = (t0 + t1) * 0.5, w = (t1 - t0) * 0.5 - gap;
            float tall = 50 + random(float2(side * 8 + k, 9)) * 230;
            float2 at = alongZ ? line + float2(0, m) : line + float2(m, 0);
            float2 ext = alongZ ? float2(13, w) : float2(w, 13);
            block(b, at, ext, a - 60, a + tall, Moss);
        }
    }
    // The arch of the east window still standing, pillar stumps down the nave, fallen blocks.
    block(b, c + float2(0, e.y), float2(70, 16), a + 260, a + 290, Moss);
    for (uint k = 0; k < 6; k++)
    {
        float2 at = c + float2((k & 1) != 0 ? 55 : -55, -140 + float(k / 2) * 140);
        lay(b, shaped(standing(at, float2(15), a - 20, a + 40 + random(float2(k, 11)) * 160, Stone, Whole), ShapeOctagon, 0));
    }
    for (uint k = 0; k < 7; k++)
    {
        float2 at = c + (random2(float2(k, 13)) - 0.5) * float2(200, 400);
        block(b, at, float2(14 + random(float2(k, 14)) * 10, 10 + random(float2(k, 15)) * 10), a - 6, a + 14, Moss);
    }
}

void buildTownSquare(inout Builder b)
{
    Place s = sites[Town];
    float2 c = s.at;
    float a = s.alt;
    // The well.
    lay(b, shaped(standing(c, float2(36), a - 30, a + 30, Stone, Whole), ShapeOctagon, 0));
    lay(b, shaped(standing(c, float2(26), a + 28, a + 31, Iron, Visible), ShapeOctagon, 0));
    block(b, c + float2(-30, 0), float2(3), a + 30, a + 118, Timber);
    block(b, c + float2(30, 0), float2(3), a + 30, a + 118, Timber);
    lay(b, shaped(standing(c, float2(46, 30), a + 112, a + 132, Planks, Whole), ShapeTaper, 0));
    // Market stalls round it: a counter, four posts, a striped awning.
    for (uint k = 0; k < 4; k++)
    {
        float t = float(k) * TAU / 4 + 0.6;
        float2 at = c + float2(cos(t), sin(t)) * 200;
        float2 e = float2(46, 26);
        block(b, at, e, a - 2, a + 34, Planks);
        for (uint p = 0; p < 4; p++)
            block(b, at + float2((p & 1) != 0 ? e.x - 3 : -e.x + 3, (p & 2) != 0 ? e.y - 3 : -e.y + 3), float2(2), a + 34, a + 100, Timber);
        lay(b, shaped(standing(at, e + 8, a + 100, a + 108, Cloth, Visible | Casts | Collides), ShapeTaper, 0));
        block(b, at + float2(-20, 0), float2(10, 8), a + 34, a + 46, Hay, Visible);
    }
}

[Pass(8, over: 7)]
void buildLandmarks(uint i)
{
    Builder b = builderFor(landmarkBase(i), landmarkSlots(i));
    switch (i)
    {
        case 0: buildCastle(b); break;
        case 1: buildWatchtower(b); break;
        case 2: buildMill(b); break;
        case 3: buildStones(b); break;
        case 4: buildRuin(b); break;
        case 5: buildTownSquare(b); break;
        default: buildChurchyard(b); break;
    }
    layRest(b);
}

[Pass(8, over: MostBridges)]
void buildBridges(uint i)
{
    Builder b = builderFor(BridgeAt + i * BridgeSlots, BridgeSlots);
    if (i < plan.bridges)
    {
        Bridge br = bridges[i];
        float2 c = br.at;
        float d = br.deck, water = waterAt(c.x);
        float run = br.halfSpan;
        // The deck, its parapets and their copings, the piers standing in the river, posts at the ends.
        block(b, c, float2(42, run), d - 16, d, Stone);
        block(b, c + float2(-38, 0), float2(5, run), d, d + 30, Ashlar);
        block(b, c + float2(38, 0), float2(5, run), d, d + 30, Ashlar);
        block(b, c + float2(-38, 0), float2(7, run + 2), d + 30, d + 35, Stone, Visible | Casts);
        block(b, c + float2(38, 0), float2(7, run + 2), d + 30, d + 35, Stone, Visible | Casts);
        float pier = riverHalf(c.x) * 0.45;
        for (uint k = 0; k < 2; k++)
        {
            float z = c.y + (k == 0 ? -pier : pier);
            block(b, float2(c.x, z), float2(36, 16), water - 80, d - 16, Stone);
            lay(b, shaped(standing(float2(c.x - 40, z), float2(12, 14), water - 80, water + 22, Stone, Whole), ShapeOctagon, 0));
        }
        for (uint k = 0; k < 4; k++)
            block(b, c + float2((k & 1) != 0 ? 38 : -38, (k & 2) != 0 ? run : -run), float2(9), d, d + 46, Ashlar);
    }
    layRest(b);
}

[Pass(64, over: MostPosts)]
void buildPosts(uint i)
{
    uint at = PostAt + i * 2;
    if (i < plan.posts)
    {
        float4 p = posts[i];
        solids[at] = standing(p.xy, float2(2.5), p.z - 20, p.z + 104, Iron, Whole);
        solids[at + 1] = standing(p.xy, float2(7), p.z + 104, p.z + 124, Lantern, Whole);
    }
    else
    {
        solids[at] = noSolid();
        solids[at + 1] = noSolid();
    }
}
