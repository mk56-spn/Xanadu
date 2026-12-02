// The arena: a large walled multi-tier arena (2560 x 2560, ceiling -448), solved into a resident VRAM world buffer
// across seven biomes (Hall, Snow, Desert, Lava, Meadow, City, Sewer), with beat-synced lifts and sliders.

static const float Inside = 1280;
static const float Ceiling = -448;

static const uint MostBoxes = 160;
static const uint FloorBox = 0, RoofBox = 1, FirstWall = 2, SpawnPads = 6, Dais = 8, FirstPiece = 12;
static const uint Pieces = (MostBoxes - FirstPiece) / 4;     // 37 pieces mirrored into the four quarters = 148 pieces!

static const uint Hall = 0, Snow = 1, Desert = 2, Lava = 3, Meadow = 4, City = 5, Sewer = 6, Biomes = 7;

// What a box is made of. `Gone` boxes are neither drawn nor bumped into.
static const uint Stone = 0, Planks = 1, Brick = 2, Pillar = 3, Plate = 4, Crate = 5, Lift = 6,
    Drift = 7, Ice = 8, SnowRock = 9, Logs = 10,
    Sand = 11, Sandstone = 12, Clay = 13,
    Magma = 14, Basalt = 15, Obsidian = 16,
    Turf = 17, Bark = 18, MossRock = 19, Hedge = 20,
    Asphalt = 21, Concrete = 22, Tenement = 23, RustedIron = 24, Sludge = 25, SewerBrick = 26, Gone = 255;

// What a piece is.
static const uint Column = 0, Block = 1, Cover = 2, Ledge = 3, Riser = 4, Slider = 5, Bridge = 6;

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
/// The biome to start on: 0=hall, 1=snow, 2=desert, 3=lava, 4=meadow, 5=city, 6=sewer; B turns to the next.
[Default(5)] uniform int startBiome;

/// The map and biome being played: what the uniforms ask for, moved on by N/B or the Arena Menu.
uint mapSeed() => uint(max(layoutSeed, 0)) + player.maps;
uint biomeNow() => (uint(clamp(startBiome, 0, 6)) + player.biomeTurns) % Biomes;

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

/// What `biome` makes a role out of: ground, walls, columns, blocks, cover and ledges.
uint ground(uint b) => uint[7](Stone, Drift, Sand, Magma, Turf, Asphalt, Sludge)[b];
uint wall(uint b) => uint[7](Brick, SnowRock, Sandstone, Basalt, MossRock, Concrete, SewerBrick)[b];
uint column(uint b) => uint[7](Pillar, Ice, Sandstone, Obsidian, Bark, Tenement, Concrete)[b];
uint block(uint b) => uint[7](Crate, SnowRock, Clay, Basalt, Hedge, Concrete, SewerBrick)[b];
uint cover(uint b) => uint[7](Planks, Logs, Clay, Obsidian, Hedge, RustedIron, RustedIron)[b];
uint ledge(uint b) => uint[7](Plate, Ice, Planks, Basalt, Planks, RustedIron, RustedIron)[b];

/// What piece `piece` is: guaranteed lift, upper ledge, slider, perimeter catwalk, and stair-step, then varied mix.
uint pieceKind(uint piece)
{
    if (piece == 0) return Riser;
    if (piece == 1) return Ledge;
    if (piece == 2) return Slider;
    if (piece == 3) return Bridge;
    if (piece == 4) return Riser;
    if (piece == 5) return Ledge;
    float r = rolled(piece, 1);
    return r < 0.20 ? Column : r < 0.50 ? Block : r < 0.74 ? Cover : r < 0.88 ? Ledge : r < 0.94 ? Bridge : Riser;
}

/// Piece `piece` in the +x +z quarter at rest (beat motion applied live in `layout`).
Slab piece(uint piece, uint bi, float b)
{
    uint kind = pieceKind(piece);
    float2 size = float2(64 + rolled(piece, 2) * 140, 64 + rolled(piece, 3) * 140);
    float2 middle = float2(160 + rolled(piece, 4) * 920, 160 + rolled(piece, 5) * 920);
    float lift = 0;

    // Guaranteed landmarks: inner lift + high sniper ledge, outer lift + perimeter catwalk bridge.
    if (piece == 0)
        middle = float2(340, 380);
    if (piece == 1)
    {
        middle = float2(340 + 56 + 112 + 12, 380);
        size = float2(224, 184);
        lift = 168;
    }
    if (piece == 3)
    {
        // High perimeter industrial catwalk / aqueduct bridge running along the outer lane.
        middle = float2(960, 520);
        size = float2(140, 360);
        lift = 176;
    }
    if (piece == 4)
        middle = float2(810, 520);
    if (piece == 5)
    {
        middle = float2(640, 880);
        size = float2(210, 160);
        lift = 152;
    }

    float height = 44 + rolled(piece, 6) * 92;
    uint look = block(bi);
    uint moves = 0;
    switch (kind)
    {
        case Column:
            size = float2(72 + rolled(piece, 7) * 52);
            height = (bi == Hall || bi == Lava || bi == Sewer) ? -Ceiling : 230 + rolled(piece, 8) * 170;
            look = column(bi);
            if (bi == Meadow || (bi == Snow && rolled(piece, 13) < 0.6))
            {
                look = Bark;
                size = float2(24 + rolled(piece, 7) * 14);
                height = 170 + rolled(piece, 8) * 120;
            }
            break;
        case Cover:
            size = rolled(piece, 9) < 0.5 ? float2(260, 32) : float2(32, 260);
            height = 68 + rolled(piece, 10) * 28;
            look = cover(bi);
            break;
        case Ledge:
            if (piece != 1 && piece != 5)
                lift = 144 + rolled(piece, 11) * 72;
            height = 18;
            look = ledge(bi);
            size = max(size, float2(140));
            break;
        case Bridge:
            if (piece != 3)
            {
                lift = 152 + rolled(piece, 11) * 56;
                size = rolled(piece, 9) < 0.5 ? float2(300, 108) : float2(108, 300);
            }
            height = 18;
            look = ledge(bi);
            break;
        case Riser:
            size = float2(108);
            height = 16;
            lift = 16;
            look = Lift;
            moves = 1;
            break;
        case Slider:
            size = float2(144);
            height = 16;
            lift = 60;
            look = Lift;
            moves = 1;
            break;
    }
    if ((bi == Lava || bi == Sewer) && kind == Block)
    {
        // Lava & Sewer want broad raised concrete/basalt walkways and islands above the melt/sludge.
        size = size * 1.65 + 56;
        height = 16 + rolled(piece, 12) * 24;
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
    bool outdoor = bi == Snow || bi == Desert || bi == Meadow || bi == City;
    float outer = Inside + 48;
    if (i == FloorBox)
        return made(float3(-outer, 0, -outer), float3(outer, 36, outer), ground(bi));
    if (i == RoofBox)
        return outdoor ? gone() : made(float3(-outer, Ceiling - 36, -outer), float3(outer, Ceiling, outer),
            bi == Lava ? Basalt : bi == Sewer ? Concrete : Planks);
    if (i < SpawnPads)
    {
        uint w = i - FirstWall;
        float3 lo = float3[4](float3(-outer, Ceiling, -outer), float3(Inside, Ceiling, -outer), float3(-Inside, Ceiling, -outer), float3(-Inside, Ceiling, Inside))[w];
        float3 hi = float3[4](float3(-Inside, 0, outer), float3(outer, 0, outer), float3(Inside, 0, -Inside), float3(Inside, 0, outer))[w];
        return made(lo, hi, wall(bi));
    }
    if (i < Dais)
    {
        // Safe spawn platforms at each end, well above lava/sewage.
        float z = i == SpawnPads ? 1080 : -1080;
        return made(float3(-140, -16, z - 120), float3(140, 0, z + 120), ledge(bi));
    }
    if (i == Dais)
    {
        float half = 170 + rolled(99, 1) * 90;
        float height = 28 + rolled(99, 2) * 48;
        return made(float3(-half, -height, -half), float3(half, 0, half),
            bi == Hall ? Plate : bi == Meadow ? MossRock : bi == City ? Concrete : bi == Sewer ? SewerBrick : column(bi));
    }
    if (i == Dais + 1)
    {
        // Sewer & Lava central walkway spine connecting both spawns to the central dais over the canal!
        if (bi == Sewer || bi == Lava)
            return made(float3(-84, -14, -1040), float3(84, 0, 1040), bi == Sewer ? Concrete : Basalt);
        // City: central raised concrete median / storm-drain grate overpass.
        if (bi == City)
            return made(float3(-64, -10, -960), float3(64, 0, 960), Concrete);
        return gone();
    }
    if (i == Dais + 2)
    {
        // Cross-walkway over the sewer/lava canal along X!
        if (bi == Sewer || bi == Lava)
            return made(float3(-1040, -14, -84), float3(1040, 0, 84), bi == Sewer ? RustedIron : Basalt);
        return gone();
    }
    if (i < FirstPiece)
        return gone();
    uint n = i - FirstPiece, p = n / 4, quarter = n % 4;
    if (p >= Pieces)
        return gone();
    Slab box = piece(p, bi, 0.0);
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
    Slab base = vramBoxes[i];
    Slab now = base;
    // Static geometry comes straight from the solved VRAM buffer; only beat-synced lifts/sliders animate.
    if (base.moves != 0u && i >= FirstPiece)
    {
        uint n = i - FirstPiece, p = n / 4, quarter = n % 4;
        float bPhase = beat + float(quarter >> 1) * 2;
        if (pieceKind(p) == Riser)
        {
            float dy = -168.0 * riser(bPhase + (p & 1) * 2);
            now.lo.y += dy;
            now.hi.y += dy;
        }
        else if (pieceKind(p) == Slider)
        {
            float flipX = (quarter & 1) != 0 ? -1.0 : 1.0;
            float dx = flipX * 190.0 * (riser(bPhase + 1) - 0.5);
            now.lo.x += dx;
            now.hi.x += dx;
        }
    }
    float3 moved = now.lo - was.lo;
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
