// The houses, a thread each: a stone plinth down into the ground (the plot is levelled, and the plinth hides what's
// left of any slope), a plank floor, four walls each cut round a real door or window (lintel, sill, glass, shutters,
// an open door leaf), a chimney with its hearth, and a room to walk into: a table and bench, a bed, a shelf, a barrel
// and a chest. The roof is its own mesh (roofs.slang); here it is only a box that casts the shadow.

static const float WallThick = 10;

float wallHeight(House h) => h.style == Church ? ChurchWalls : h.style == Timbered ? float(h.storeys) * 118 + 12 : h.style == Barn ? 190 : h.style == Hut ? 112 : 128;
float floorAlt(House h) => h.alt + 10;
/// Whether the ridge runs along x.
bool ridgeAlongX(House h) => h.extent.x >= h.extent.y;
float ridgeRise(House h) => (ridgeAlongX(h) ? h.extent.y : h.extent.x) * (h.style == Timbered ? 1.35 : h.style == Hut ? 0.8 : h.style == Church ? 1.25 : 1.05);
uint wallLook(House h) => h.style == Church ? Ashlar : h.style == Timbered ? Framed : h.style == Barn ? Planks : h.style == Hut ? Stone : Plaster;

/// Into the house from wall `side`, on the ground.
float2 inwardOf(uint side) => float2[4](float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1))[side];

/// A box in wall `side`'s own terms: `a0..a1` along it (world), altitudes `y0..y1`, `d0..d1` in from its outer face.
Solid wallBox(House h, uint side, float a0, float a1, float y0, float y1, float d0, float d1, uint look, uint flags)
{
    float outer = side == 0 ? h.at.x - h.extent.x : side == 1 ? h.at.x + h.extent.x : side == 2 ? h.at.y - h.extent.y : h.at.y + h.extent.y;
    float inward = side == 0 || side == 2 ? 1 : -1;
    float p0 = outer + inward * d0, p1 = outer + inward * d1;
    Solid s = side < 2 ? solid(float3(p0, -y1, a0), float3(p1, -y0, a1), look, flags) : solid(float3(a0, -y1, p0), float3(a1, -y0, p1), look, flags);
    s.bevel = 0.8;
    return s;
}

void put(uint base, inout uint n, Solid s, uint owner)
{
    if (n >= HouseSlots)
        return;
    s.owner = owner;
    s.seed = random(float2(owner, n));
    solids[base + n] = s;
    n++;
}

/// A box of the room, `uv` its middle (u in from the door's wall, v along it) and `extent` half its size the same way.
Solid furnished(House h, float2 uv, float2 extent, float bottom, float top, uint look, uint flags)
{
    float2 u = inwardOf(h.door), v = float2(u.y, -u.x);
    float2 middle = h.at + v * uv.y + u * uv.x;
    float2 e = abs(u.x) > 0.5 ? extent : extent.yx;
    float f = floorAlt(h);
    return standing(middle, e, f + bottom, f + top, look, flags);
}

[Pass(64, over: MostHouses)]
void buildHouses(uint i)
{
    uint base = i * HouseSlots, n = 0;
    if (i < plan.houses)
    {
        House h = houses[i];
        if (h.style == Church)
        {
            buildChurch(h, i, base, n);
            for (uint k = n; k < HouseSlots; k++)
                solids[base + k] = noSolid();
            return;
        }
        float f = floorAlt(h), top = f + wallHeight(h), rise = ridgeRise(h);
        uint look = wallLook(h);
        bool barn = h.style == Barn;
        float salt = h.seed * 100;

        // The plinth reaches well under the plot, the floor sits on it.
        put(base, n, standing(h.at, h.extent + 6, h.alt - 140, f, h.style == Timbered ? Ashlar : Stone, Whole), i);
        put(base, n, standing(h.at, h.extent - WallThick, f - 1, f + 1.5, Planks, Collides | Visible | Indoors), i);

        // The chimney goes in a gable wall, never the door's.
        uint chimney = ridgeAlongX(h) ? (h.door == 1 ? 0u : 1u) : (h.door == 3 ? 2u : 3u);
        for (uint side = 0; side < 4; side++)
        {
            float a0 = side < 2 ? h.at.y - h.extent.y : h.at.x - h.extent.x + WallThick;
            float a1 = side < 2 ? h.at.y + h.extent.y : h.at.x + h.extent.x - WallThick;
            float mid = (a0 + a1) * 0.5;
            bool door = side == h.door;
            if (side == chimney && !door)
            {
                put(base, n, wallBox(h, side, a0, a1, f, top, 0, WallThick, look, Whole), i);
                put(base, n, wallBox(h, side, mid - 22, mid + 22, f, top + rise + 46, -14, WallThick + 26, Brick, Whole), i);
                put(base, n, wallBox(h, side, mid - 30, mid + 30, f, f + 42, WallThick + 26, WallThick + 34, Hearth, Collides | Visible | Indoors), i);
                put(base, n, wallBox(h, side, mid - 36, mid + 36, f + 42, f + 48, WallThick + 20, WallThick + 40, Timber, Visible | Indoors), i);
                continue;
            }
            float width = door ? (barn ? 110 : 48) : (h.style == Timbered ? 44 : 34);
            float at = clamp(mid + (random(float2(salt, side)) - 0.5) * (a1 - a0) * 0.3, a0 + width * 0.5 + 20, a1 - width * 0.5 - 20);
            float o0 = at - width * 0.5, o1 = at + width * 0.5;
            float sill = door ? f : f + 38, head = door ? f + (barn ? 140 : 86) : f + 82;
            put(base, n, wallBox(h, side, a0, o0, f, top, 0, WallThick, look, Whole), i);
            put(base, n, wallBox(h, side, o1, a1, f, top, 0, WallThick, look, Whole), i);
            put(base, n, wallBox(h, side, o0, o1, head, top, 0, WallThick, look, Whole), i);
            put(base, n, wallBox(h, side, o0 - 7, o1 + 7, head, head + 8, -2.5, WallThick + 1.5, Timber, Visible | Casts), i);
            if (door)
            {
                // The door stands open into the room, a step up to it outside.
                put(base, n, wallBox(h, side, o0, o0 + 4, f, head - 1, WallThick, WallThick + width - 4, Door, Collides | Visible | Casts), i);
                put(base, n, wallBox(h, side, o0 - 8, o1 + 8, h.alt - 30, h.alt + 5, -6 - 22, -6, Stone, Whole), i);
                continue;
            }
            put(base, n, wallBox(h, side, o0, o1, f, sill, 0, WallThick, look, Whole), i);
            put(base, n, wallBox(h, side, o0 - 4, o1 + 4, sill - 4, sill, -4, WallThick, Stone, Visible | Casts), i);
            put(base, n, wallBox(h, side, o0, o1, sill, head, WallThick * 0.4, WallThick * 0.6, Glass, Collides | Visible), i);
            if (!barn)
            {
                put(base, n, wallBox(h, side, o0 - 18, o0 - 1.5, sill - 3, head + 3, -3.5, -0.6, Shutter, Visible), i);
                put(base, n, wallBox(h, side, o1 + 1.5, o1 + 18, sill - 3, head + 3, -3.5, -0.6, Shutter, Visible), i);
            }
        }

        // The roof's shadow, over the walls: two steps of a gable kept just under the slopes and inside the gable
        // walls, so the roof never sits in its own shadow.
        bool alongX = ridgeAlongX(h);
        float th = h.style == Cottage ? 18 : 7;
        for (uint step = 0; step < 2; step++)
        {
            float share = step == 0 ? 0.62 : 0.3;
            float2 reach = alongX ? float2(h.extent.x - 2, h.extent.y * share) : float2(h.extent.x * share, h.extent.y - 2);
            put(base, n, standing(h.at, reach, top - 2, top + rise * (1 - share) - th - 3, Timber, Casts), i);
        }

        // The room.
        float2 inner = (abs(inwardOf(h.door).x) > 0.5 ? h.extent : h.extent.yx) - WallThick - 3;
        if (barn)
        {
            for (uint k = 0; k < 5; k++)
            {
                float2 uv = float2(inner.x * (0.2 + 0.15 * float(k % 3)), inner.y * (float(k) / 4 * 1.6 - 0.8));
                put(base, n, furnished(h, uv, float2(16, 26), 0, 30 + 30 * float(k / 3), Hay, Whole | Indoors), i);
            }
        }
        else
        {
            put(base, n, furnished(h, float2(inner.x * 0.95 - 26, -inner.y + 45), float2(26, 45), 0, 16, Timber, Whole | Indoors), i);
            put(base, n, furnished(h, float2(inner.x * 0.95 - 26, -inner.y + 50), float2(24, 38), 16, 22, Cloth, Collides | Visible | Indoors), i);
            put(base, n, furnished(h, float2(inner.x * 0.2, inner.y * 0.25), float2(20, 30), 26, 30, Planks, Whole | Indoors), i);
            put(base, n, furnished(h, float2(inner.x * 0.2, inner.y * 0.25), float2(16, 24), 0, 26, Timber, Visible | Indoors), i);
            put(base, n, furnished(h, float2(inner.x * 0.2 - 30, inner.y * 0.25), float2(6, 26), 0, 16, Timber, Whole | Indoors), i);
            put(base, n, furnished(h, float2(inner.x - 4, inner.y * 0.4), float2(5, 28), 62, 65, Planks, Visible | Indoors), i);
            put(base, n, shaped(furnished(h, float2(14, inner.y - 16), float2(12, 12), 0, 32, Planks, Whole | Indoors), ShapeOctagon, 0), i);
            put(base, n, furnished(h, float2(inner.x * 0.95 - 82, -inner.y + 45), float2(12, 18), 0, 15, Door, Whole | Indoors), i);
        }

        // Out by the door, on the yard: a barrel or two, a stack of crates, a bench against the wall; over a town
        // house's door its sign on a bracket.
        float out = (abs(inwardOf(h.door).x) > 0.5 ? h.extent.x : h.extent.y) + 16;
        float side = random(float2(i, 71)) < 0.5 ? -1 : 1;
        float ground = h.alt - 4 - f;
        put(base, n, shaped(furnished(h, float2(-out, side * 58), float2(11, 11), ground, ground + 32, Planks, Whole), ShapeOctagon, 0), i);
        if (random(float2(i, 72)) < 0.6)
            put(base, n, shaped(furnished(h, float2(-out - 4, side * 82), float2(10, 10), ground, ground + 28, Planks, Whole), ShapeOctagon, 0), i);
        put(base, n, furnished(h, float2(-out + 2, -side * 62), float2(13, 13), ground, ground + 26, Timber, Whole), i);
        if (random(float2(i, 73)) < 0.5)
            put(base, n, furnished(h, float2(-out + 2, -side * 62), float2(9, 9), ground + 26, ground + 42, Planks, Whole), i);
        if (!barn)
        {
            put(base, n, furnished(h, float2(-out + 4, -side * 112), float2(7, 30), ground, ground + 17, Timber, Whole), i);
        }
        if (h.style == Timbered)
        {
            put(base, n, furnished(h, float2(-out - 4, side * 30), float2(24, 2), 150, 154, Timber, Visible | Casts), i);
            put(base, n, furnished(h, float2(-out - 8, side * 30), float2(15, 1.5), 118, 146, Shutter, Visible | Casts), i);
        }
    }
    for (uint k = n; k < HouseSlots; k++)
        solids[base + k] = noSolid();
}
