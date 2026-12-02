// Everything built: one list of boxes (`solids`), each a look and what it does (stops you, gets drawn, casts a
// shadow), made once from the plan by a thread a house, a bridge, a landmark. A grid of 256-unit cells lists the boxes
// touching it, so bumping into the world reads a cell or four, never the whole list.

static const uint MostSolids = 4096;
static const uint HouseSlots = 48;                 // boxes a house may use
static const uint BridgeAt = 3072;                 // MostHouses * HouseSlots
static const uint BridgeSlots = 16;
static const uint LandmarkAt = 3200;               // BridgeAt + MostBridges * BridgeSlots
static const uint PostAt = 3968;
static const uint MostPosts = 64;                  // two boxes each

// What a box does.
static const uint Collides = 1, Visible = 2, Casts = 4, Indoors = 8;
static const uint Whole = 7;                        // Collides | Drawn | Casts

// The loft a box is drawn as.
static const uint ShapeBox = 0, ShapeOctagon = 1, ShapeTaper = 2, ShapeFlare = 3;

// What a box is made of.
static const uint Stone = 0, Plaster = 1, Framed = 2, Planks = 3, Timber = 4, Glass = 5, Door = 6, Shutter = 7,
    Brick = 8, Cloth = 9, Iron = 10, Lantern = 11, Hearth = 12, Rock = 13, Hay = 14, Ashlar = 15, Moss = 16, Stained = 17;
static const uint Gone = 255;

struct Solid
{
    float3 lo;
    uint look;
    float3 hi;
    uint flags;
    float bevel;
    uint shape;
    float seed;
    uint owner;             // the house it belongs to, or MostHouses
};

[Cached] [Size(MostSolids)] List<Solid> solids;

Solid solid(float3 lo, float3 hi, uint look, uint flags)
{
    Solid s = { min(lo, hi), look, max(lo, hi), flags, 2.5, ShapeBox, 0, MostHouses };
    return s;
}

Solid noSolid() => solid(float3(1e6), float3(1e6), Gone, 0);

/// A box from ground point `xz`'s altitude range: `bottom` and `top` are altitudes, `extent` half its size.
Solid standing(float2 xz, float2 extent, float bottom, float top, uint look, uint flags) =>
    solid(float3(xz.x - extent.x, -top, xz.y - extent.y), float3(xz.x + extent.x, -bottom, xz.y + extent.y), look, flags);

Solid shaped(Solid s, uint shape, float bevel) { s.shape = shape; s.bevel = bevel; return s; }

// ---- The grid ------------------------------------------------------------------------------------------------------------

static const uint GridSide = 64;
static const float CellSide = 256;
static const uint Cells = 4096;                     // GridSide squared
static const uint CellHolds = 64;
static const uint CellSlots = 262144;              // Cells * CellHolds

[Cached] [Size(Cells)] List<uint> cellCount;
[Cached] [Size(CellSlots)] List<uint> cellItems;

int2 cellOf(float2 xz) => clamp(int2(floor((xz + WorldHalf) / CellSide)), int2(0), int2(int(GridSide) - 1));

[Pass(64, over: Cells)]
void fillGrid(uint i)
{
    float2 lo = float2(i % GridSide, i / GridSide) * CellSide - WorldHalf;
    float2 hi = lo + CellSide;
    uint n = 0;
    for (uint k = 0; k < MostSolids && n < CellHolds; k++)
    {
        Solid s = solids[k];
        if (s.look == Gone || (s.flags & Collides) == 0)
            continue;
        if (all(s.lo.xz < hi) && all(s.hi.xz > lo))
            cellItems[i * CellHolds + n++] = k;
    }
    cellCount[i] = n;
}

/// Calls the box test over every colliding box near lo..hi. Written out per query, since Slang has no closures.
bool overlaps(float3 lo, float3 hi)
{
    if (treeOverlaps(lo, hi) || rockOverlaps(lo, hi) || propsOverlap(lo, hi))
        return true;
    int2 a = cellOf(lo.xz), b = cellOf(hi.xz);
    for (int z = a.y; z <= b.y; z++)
        for (int x = a.x; x <= b.x; x++)
        {
            uint c = uint(z) * GridSide + uint(x);
            uint n = cellCount[c];
            for (uint k = 0; k < n; k++)
            {
                Solid s = solids[cellItems[c * CellHolds + k]];
                if (all(lo < s.hi) && all(hi > s.lo))
                    return true;
            }
        }
    return false;
}

bool solidAt(float3 p) => overlaps(p, p) || p.y > groundY(p.xz);

/// The highest top among the boxes overlapping lo..hi (1e9 when none): what a fall lands on.
float landing(float3 lo, float3 hi)
{
    float top = 1e9;
    int2 a = cellOf(lo.xz), b = cellOf(hi.xz);
    for (int z = a.y; z <= b.y; z++)
        for (int x = a.x; x <= b.x; x++)
        {
            uint c = uint(z) * GridSide + uint(x);
            uint n = cellCount[c];
            for (uint k = 0; k < n; k++)
            {
                Solid s = solids[cellItems[c * CellHolds + k]];
                if (all(lo < s.hi) && all(hi > s.lo))
                    top = min(top, s.lo.y);
            }
        }
    return top;
}

/// The lowest underside among the boxes overlapping lo..hi: where a jump bumps its head.
float bump(float3 lo, float3 hi)
{
    float below = -1e9;
    int2 a = cellOf(lo.xz), b = cellOf(hi.xz);
    for (int z = a.y; z <= b.y; z++)
        for (int x = a.x; x <= b.x; x++)
        {
            uint c = uint(z) * GridSide + uint(x);
            uint n = cellCount[c];
            for (uint k = 0; k < n; k++)
            {
                Solid s = solids[cellItems[c * CellHolds + k]];
                if (all(lo < s.hi) && all(hi > s.lo))
                    below = max(below, s.hi.y);
            }
        }
    return below;
}

/// A ball of `radius` at `c` pushed out of the boxes near it and up out of the ground.
float3 pushedOut(float3 c, float radius)
{
    int2 a = cellOf(c.xz - radius), b = cellOf(c.xz + radius);
    for (int z = a.y; z <= b.y; z++)
        for (int x = a.x; x <= b.x; x++)
        {
            uint cell = uint(z) * GridSide + uint(x);
            uint n = cellCount[cell];
            for (uint k = 0; k < n; k++)
            {
                Solid s = solids[cellItems[cell * CellHolds + k]];
                float3 near = clamp(c, s.lo, s.hi);
                float3 d = c - near;
                float q = dot(d, d);
                if (q < radius * radius)
                    c = q > 1e-4 ? near + d * (radius / sqrt(q)) : float3(c.x, s.lo.y - radius, c.z);
            }
        }
    int2 ta = treeCellOf(c.xz - radius - 16), tb = treeCellOf(c.xz + radius + 16);
    for (int z = ta.y; z <= tb.y; z++)
        for (int x = ta.x; x <= tb.x; x++)
        {
            Tree t = trees[treeIndex(int2(x, z))];
            if (t.tall <= 0 || -c.y > trunkTop(t) + radius)
                continue;
            float2 d = c.xz - t.at;
            float reach = t.trunk + radius;
            if (dot(d, d) < reach * reach)
                c.xz = t.at + (dot(d, d) > 1e-4 ? normalize(d) : float2(1, 0)) * reach;
        }
    c.y = min(c.y, groundY(c.xz) - radius);
    return c;
}
