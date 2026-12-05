// 1000 Klein bottles drifting through a box and tumbling as they go. `move` scatters each one on
// its first frame (a bottle of no size is not made yet), then moves and turns each one once a frame;
// `bottle` bends a grid into each one and lights it (look.xs).
import xanadu;

// How fast they tumble, in turns a second at most.
uniform float spin = 0.25;
// How fast they drift, in pixels a second at most.
uniform float drift = 60;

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

const uint BOTTLES = 1000;

// The box they drift in, in pixels: they wrap round from one side to the other.
const float3 Box = float3(1500, 860, 900);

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

list Bottle bottles[BOTTLES];

system move each row k (inout Bottle b) in bottles
{
    // The list starts zeroed: a bottle of no size isn't made yet.
    if (b.size == 0)
        b = start(k);
    b.angles += b.turning * spin * TAU * dt;
    b.turn = rotation3(b.angles);
    b.position += b.velocity * drift * dt;
    b.position = (frac(b.position / Box + 0.5) - 0.5) * Box;
}
