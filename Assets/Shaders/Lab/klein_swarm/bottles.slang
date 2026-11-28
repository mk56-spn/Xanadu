// 1000 Klein bottles drifting through a box and tumbling as they go. `move` scatters them after
// every compile (`made` says whether they exist yet), then moves and turns each one once a frame;
// `bottle` bends a grid into each one and lights it (look.slang).
import xanadu;

// How fast they tumble, in turns a second at most.
[Default(0.25)] uniform float spin;
// How fast they drift, in pixels a second at most.
[Default(60)] uniform float drift;

struct Bottle
{
    float3 position;    // pixels from the middle of the box (y down, z away)
    float3 velocity;    // a unit direction; drift sets the speed
    float3 angles;      // how it's turned, in radians
    float3 turning;     // turns a second, each from -1 to 1
    float3x3 turn;      // the same turn as a matrix, made once a frame here so no corner works out its sines
    float size;         // the ring's radius, in pixels
    float hue;
};

static const uint BOTTLES = 1000;

// The box they drift in, in pixels: they wrap round from one side to the other.
static const float3 Box = float3(1500, 860, 900);

/// A turn by x, then y, then z, in radians, as a matrix.
Bottle start(uint i)
{
    Bottle b;
    b.position = (random3(float3(i, 1, 0)) - 0.5) * Box;
    b.velocity = normalize(random3(float3(i, 2, 0)) - 0.5 + 0.001);
    b.angles = random3(float3(i, 3, 0)) * TAU;
    b.turn = rotation3(b.angles);
    b.turning = random3(float3(i, 4, 0)) * 2 - 1;
    b.size = lerp(12, 26, random(float2(i, 5)));
    b.hue = random(float2(i, 6));
    return b;
}

[Size(BOTTLES)] List<Bottle> bottles;
Stored<uint> made;

[Pass(over: BOTTLES)]
void move(uint i)
{
    Bottle b = bottles[i];
    if (made == 0)
        b = start(i);
    b.angles += b.turning * spin * TAU * dt;
    b.turn = rotation3(b.angles);
    b.position += b.velocity * drift * dt;
    // Out of one side, in at the other.
    b.position = (frac(b.position / Box + 0.5) - 0.5) * Box;
    bottles[i] = b;
}

[Pass(1, over: 1)]
void ready(uint i) { made = 1; }

void graph()
{
    move();
    ready();
    bottle(frame);
}
