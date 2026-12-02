// The arena: a walled pit of boxes, rolled from a seed in one of five biomes, some of them riding the beat. World units,
// y down: the floor's top is y = 0, the roof's underside y = -384, the walls' insides at +-768.
//
// Every box is a pure function of (map, biome, beat), so one pass a frame lays them all out: a new seed is a new map,
// and the lifts and sliders move with the music because their place is read off `beat`, not stepped from last frame.

static const float Inside = 768;
static const float Ceiling = -384;

static const uint MostBoxes = 96;
static const uint FloorBox = 0, RoofBox = 1, FirstWall = 2, SpawnPads = 6, Dais = 8, FirstPiece = 12;
static const uint Pieces = (MostBoxes - FirstPiece) / 4;     // each piece is mirrored into the four quarters

static const uint Hall = 0, Snow = 1, Desert = 2, Lava = 3, Meadow = 4, Biomes = 5;

// What a box is made of. `Gone` boxes are neither drawn nor bumped into.
static const uint Stone = 0, Planks = 1, Brick = 2, Pillar = 3, Plate = 4, Crate = 5, Lift = 6,
    Drift = 7, Ice = 8, SnowRock = 9, Logs = 10,
    Sand = 11, Sandstone = 12, Clay = 13,
    Magma = 14, Basalt = 15, Obsidian = 16,
    Turf = 17, Bark = 18, MossRock = 19, Hedge = 20, Gone = 255;

// What a piece is.
static const uint Column = 0, Block = 1, Cover = 2, Ledge = 3, Riser = 4, Slider = 5;

struct Slab
{
    float3 lo;
    uint look;
    float3 hi;
    uint moves;             // 1: rides the beat; what's on it rides along
    float3 moved;           // how far it went since last frame
    float pad;
};

[Size(MostBoxes)] List<Slab> boxes;

/// The map to start on; N rolls the next.
[Default(1)] uniform int layoutSeed;
/// The biome to start on, 0 = hall, 1 = snow, 2 = desert, 3 = lava, 4 = meadow; B turns to the next.
[Default(3)] uniform int startBiome;

/// The map and biome being played: what the uniforms ask for, moved on by the N and B keys.
uint mapSeed() => uint(max(layoutSeed, 0)) + player.maps;
uint biomeNow() => (uint(clamp(startBiome, 0, 4)) + player.biomeTurns) % Biomes;

/// A number 0..1 for piece `piece`, roll `salt` of this map.
float rolled(uint piece, uint salt) => random(uint3(mapSeed(), piece, salt));

// ---- Riding the beat ------------------------------------------------------------------------------------------------

/// 0 down, 1 up: rises through one beat, holds one, comes down through the next, holds one. It arrives on the beats.
float riser(float b)
{
    float c = frac(b / 4);
    return smoothstep(0.0, 0.25, c) - smoothstep(0.5, 0.75, c);
}

// ---- Laying it out --------------------------------------------------------------------------------------------------

Slab made(float3 lo, float3 hi, uint look)
{
    Slab b = { lo, look, hi, 0, float3(0), 0 };
    return b;
}

Slab gone() => made(float3(1e6), float3(-1e6), Gone);

/// What `biome` makes a role out of: the ground, walls, roof, columns, blocks, cover and ledges.
uint ground(uint b) => uint[5](Stone, Drift, Sand, Magma, Turf)[b];
uint wall(uint b) => uint[5](Brick, SnowRock, Sandstone, Basalt, MossRock)[b];
uint column(uint b) => uint[5](Pillar, Ice, Sandstone, Obsidian, Bark)[b];
uint block(uint b) => uint[5](Crate, SnowRock, Clay, Basalt, Hedge)[b];
uint cover(uint b) => uint[5](Planks, Logs, Clay, Obsidian, Hedge)[b];
uint ledge(uint b) => uint[5](Plate, Ice, Planks, Basalt, Planks)[b];

/// What piece `piece` is: the first three always give a lift, a ledge beside it and a slider, so every map has a way up.
uint pieceKind(uint piece)
{
    if (piece < 3)
        return uint3(Riser, Ledge, Slider)[piece];
    float r = rolled(piece, 1);
    return r < 0.22 ? Column : r < 0.55 ? Block : r < 0.8 ? Cover : r < 0.9 ? Ledge : Riser;
}

/// Piece `piece` in the +x +z quarter, its moving ones where they are at beat `b`.
Slab piece(uint piece, uint bi, float b)
{
    uint kind = pieceKind(piece);
    float2 size = float2(48 + rolled(piece, 2) * 112, 48 + rolled(piece, 3) * 112);
    float2 middle = float2(120 + rolled(piece, 4) * 520, 120 + rolled(piece, 5) * 520);
    float lift = 0;
    // The first lift and its ledge sit by the arena's middle of each side, so they're found.
    if (piece == 0)
        middle = float2(260, 300);
    if (piece == 1)
    {
        middle = float2(260 + 48 + 96 + 8, 300);
        size = float2(192, 160);
        lift = 168;
    }
    middle = max(middle, size * 0.5 + 72);      // clear of the axes: the spawns and the dais stay open
    if (middle.y > 440)
        middle.x = max(middle.x, size.x * 0.5 + 240);   // and the view from the spawns
    float height = 40 + rolled(piece, 6) * 80;
    uint look = block(bi);
    uint moves = 0;
    switch (kind)
    {
        case Column:
            size = float2(64 + rolled(piece, 7) * 40);
            height = bi == Hall || bi == Lava ? -Ceiling : 200 + rolled(piece, 8) * 140;
            look = column(bi);
            // Snow grows pines among its ice, the meadow is all trees: a trunk here, its crown drawn round its top.
            if (bi == Meadow || (bi == Snow && rolled(piece, 13) < 0.6))
            {
                look = Bark;
                size = float2(22 + rolled(piece, 7) * 14);
                height = 150 + rolled(piece, 8) * 110;
            }
            break;
        case Cover:
            size = rolled(piece, 9) < 0.5 ? float2(220, 28) : float2(28, 220);
            height = 64 + rolled(piece, 10) * 24;
            look = cover(bi);
            break;
        case Ledge:
            if (piece != 1)
                lift = 140 + rolled(piece, 11) * 60;
            height = 16;
            look = ledge(bi);
            size = max(size, float2(120));
            break;
        case Riser:
            size = float2(96);
            height = 16;
            lift = 16 + 160 * riser(b + (piece & 1) * 2);
            look = Lift;
            moves = 1;
            break;
        case Slider:
            size = float2(128);
            height = 16;
            lift = 56;
            middle.x += 140 * (riser(b + 1) - 0.5);
            look = Lift;
            moves = 1;
            break;
    }
    if (bi == Lava && kind == Block)
    {
        // Lava wants islands: wide and low enough to stand on.
        size = size * 1.6 + 40;
        height = 12 + rolled(piece, 12) * 20;
    }
    float3 lo = float3(middle.x - size.x * 0.5, -lift - height, middle.y - size.y * 0.5);
    float3 hi = float3(middle.x + size.x * 0.5, -lift, middle.y + size.y * 0.5);
    Slab box = made(lo, hi, look);
    box.moves = moves;
    return box;
}

/// Slab `i` of the map at beat `b`.
Slab boxAt(uint i, float b)
{
    uint bi = biomeNow();
    bool outdoor = bi == Snow || bi == Desert || bi == Meadow;
    if (i == FloorBox)
        return made(float3(-800, 0, -800), float3(800, 32, 800), ground(bi));
    if (i == RoofBox)
        return outdoor ? gone() : made(float3(-800, -416, -800), float3(800, -384, 800), bi == Lava ? Basalt : Planks);
    if (i < SpawnPads)
    {
        uint w = i - FirstWall;
        float3 lo = float3[4](float3(-800, -384, -800), float3(768, -384, -800), float3(-768, -384, -800), float3(-768, -384, 768))[w];
        float3 hi = float3[4](float3(-768, 0, 800), float3(800, 0, 800), float3(768, 0, -768), float3(768, 0, 800))[w];
        return made(lo, hi, wall(bi));
    }
    if (i < Dais)
    {
        // Where you come back to: a slab at each end, safe ground even over lava.
        float z = i == SpawnPads ? 620 : -620;
        return made(float3(-96, -12, z - 96), float3(96, 0, z + 96), ledge(bi));
    }
    if (i == Dais)
    {
        float half = 120 + rolled(99, 1) * 80;
        float height = 24 + rolled(99, 2) * 48;
        return made(float3(-half, -height, -half), float3(half, 0, half), bi == Hall ? Plate : bi == Meadow ? MossRock : column(bi));
    }
    if (i < FirstPiece)
        return gone();
    uint n = i - FirstPiece, p = n / 4, quarter = n % 4;
    if (p >= Pieces)
        return gone();
    Slab box = piece(p, bi, b + float(quarter >> 1) * 2);
    // Mirror into the quarter: x for bit 0, z for bit 1.
    float3 flip = float3((quarter & 1) != 0 ? -1 : 1, 1, (quarter & 2) != 0 ? -1 : 1);
    float3 a = box.lo * flip, c = box.hi * flip;
    box.lo = min(a, c);
    box.hi = max(a, c);
    return box;
}

[Pass(over: MostBoxes)]
void layout(uint i)
{
    Slab was = boxes[i];
    Slab now = boxAt(i, beat);
    float3 moved = now.lo - was.lo;
    // A new map, or the clock jumping back, is a jump, not a ride.
    now.moved = now.moves != 0 && was.moves != 0 && dot(moved, moved) < 60 * 60 ? moved : float3(0);
    boxes[i] = now;
}

// ---- Bumping into it ------------------------------------------------------------------------------------------------

bool overlaps(float3 lo, float3 hi)
{
    for (uint b = 0; b < MostBoxes; b++)
    {
        Slab box = boxes[b];
        if (box.look != Gone && all(lo < box.hi) && all(hi > box.lo))
            return true;
    }
    return false;
}

bool solid(float3 p) => overlaps(p, p);

/// The box with the highest top overlapping lo..hi (MostBoxes when none): what a fall lands on, what you stand on.
uint under(float3 lo, float3 hi)
{
    uint found = MostBoxes;
    float top = 1e9;
    for (uint b = 0; b < MostBoxes; b++)
    {
        Slab box = boxes[b];
        if (box.look != Gone && all(lo < box.hi) && all(hi > box.lo) && box.lo.y < top)
        {
            top = box.lo.y;
            found = b;
        }
    }
    return found;
}

float landing(float3 lo, float3 hi)
{
    uint b = under(lo, hi);
    return b < MostBoxes ? boxes[b].lo.y : 1e9;
}

/// The lowest underside of the boxes overlapping lo..hi: where a jump bumps its head.
float bump(float3 lo, float3 hi)
{
    float below = -1e9;
    for (uint b = 0; b < MostBoxes; b++)
    {
        Slab box = boxes[b];
        if (box.look != Gone && all(lo < box.hi) && all(hi > box.lo))
            below = max(below, box.hi.y);
    }
    return below;
}

/// A ball of `radius` at `c` pushed out of every box it sinks into.
float3 pushedOut(float3 c, float radius)
{
    for (uint b = 0; b < MostBoxes; b++)
    {
        Slab box = boxes[b];
        if (box.look == Gone)
            continue;
        float3 near = clamp(c, box.lo, box.hi);
        float3 d = c - near;
        float s = dot(d, d);
        if (s < radius * radius)
            c = s > 1e-4 ? near + d * (radius / sqrt(s)) : float3(c.x, box.lo.y - radius, c.z);
    }
    return c;
}
