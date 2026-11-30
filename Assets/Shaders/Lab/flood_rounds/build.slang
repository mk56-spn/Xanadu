// BUILD, a loop the GPU ends: a flood fill from a wandering source through a field of walls, one
// ring of cells a round. Each round `spread` runs over exactly the last ring (its size known only
// on the GPU), then `decide` sizes the next round from the ring it found, or runs nothing once the
// ring is empty. graph() allows ROUNDS rounds a frame; the rounds past the end cost an empty run.
import xanadu;
import debug;

static const uint W = 192;
static const uint H = 108;
static const uint CELLS = W * H;
static const uint ROUNDS = 320;
static const uint UNREACHED = 0xFFFFFFFF;

struct Rounds
{
    uint round;      // the ring spread reads: the cells round steps from the source
    uint ring[2];    // how many cells each half of `rings` holds
    uint ran;        // the rounds that found cells, this frame
};

[Size(CELLS)] List<uint> steps;          // each cell's steps from the source; UNREACHED until the fill finds it
[Size(2 * CELLS)] List<uint> rings;      // two halves: the ring spread reads, and the one it finds
Stored<Rounds> book;
[Size(1)] Commands next;

/// A wall: blobs of noise, with the border closed.
bool wall(uint2 c)
{
    if (c.x == 0 || c.y == 0 || c.x == W - 1 || c.y == H - 1)
        return true;
    return Perlin(9).local(float2(c)) > 0.62;
}

/// Where the fill starts, wandering slowly over open cells.
uint source()
{
    float2 at = float2(0.5 + 0.35 * cos(time * 0.3), 0.5 + 0.3 * sin(time * 0.47)) * float2(W, H);
    for (uint k = 0; k < 64; k++)
    {
        uint2 c = uint2(at) + uint2(k % 8, k / 8);
        if (!wall(c))
            return c.y * W + c.x;
    }
    return (H / 2) * W + W / 2;
}

[Pass(over: CELLS)]
void clear(uint i) { steps[i] = UNREACHED; }

/// From one thread: the source is the first ring, one cell; the first round runs over it.
[Pass(1, groups: 1)]
void seed(uint i)
{
    uint s = source();
    steps[s] = 0;
    rings[0] = s;
    book.round = 0;
    book.ring[0] = 1;
    book.ring[1] = 0;
    book.ran = 0;
    next.set(0, 0, uint3(1, 1, 1));
    next.use(1);
}

/// Each cell of this round's ring reaches its open neighbours not reached yet: they are the next ring.
[Pass(groups: 1)]
void spread(uint i)
{
    uint at = book.round & 1;
    if (i >= book.ring[at])
        return;
    uint cell = rings[at * CELLS + i];
    uint2 c = uint2(cell % W, cell / W);
    int2 around[4] = { int2(1, 0), int2(-1, 0), int2(0, 1), int2(0, -1) };
    for (uint k = 0; k < 4; k++)
    {
        uint2 n = uint2(int2(c) + around[k]);
        if (wall(n))
            continue;
        uint was;
        InterlockedCompareExchange(steps[n.y * W + n.x], UNREACHED, book.round + 1, was);
        if (was != UNREACHED)
            continue;
        uint slot;
        InterlockedAdd(book.ring[at ^ 1], 1, slot);
        check(slot < CELLS, "ring {} overflows at slot {}", at ^ 1, slot);  // a problem on this line in the IDE while it fails
        rings[(at ^ 1) * CELLS + slot] = n.y * W + n.x;
    }
}

/// From one thread, after a round: the ring it found is the next round's, sized to it, or nothing runs once it is empty.
[Pass(1, groups: 1)]
void decide(uint i)
{
    uint at = book.round & 1;
    uint found = book.ring[at ^ 1];
    if (book.ring[at] == 0)
        return;                                  // already done: next holds no command
    book.ring[at] = 0;
    if (book.round % 40 == 0)
        print("round {} found {} cells", book.round, found);  // OUTPUT in the shader IDE; nothing anywhere else
    book.round += 1;
    book.ran = book.round;
    next.set(0, 0, uint3((found + 63) / 64, 1, 1));
    next.use(found > 0 ? 1 : 0);
}

void graph()
{
    clear();
    seed();
    for (uint r = 0; r < ROUNDS; r++)
    {
        next.run(spread);
        decide();
    }
}
