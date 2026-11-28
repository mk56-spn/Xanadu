// The particle lab's FOUNTAIN, cut down to one pool that runs itself: Particle is IPooled, so
// the pool's own passes (xanadu.particles) bear RATE a second into free places, step every
// held one with lived, free the dead and list the living for the draw. Modules, in the lab's
// order: gravity, drag, a pusher (the lab's pointer; drag its dot), then the walls.
import xanadu;

// Where the particles come from, in pixels from the middle: drag its dot on the preview.
[Default(0, 150)] uniform float2 emitter;
// The lab's pointer: it pushes particles away within its reach.
[Default(160, -40)] uniform float2 pusher;
[Default(450)] uniform float push;
[Default(110)] uniform float reach;
[Default(260)] uniform float gravity;
[Default(0.15)] uniform float drag;
// How much speed a wall bounce keeps, and how much the slide along it loses.
[Default(0.35)] uniform float bounce;
[Default(0.2)] uniform float friction;
// The world the walls stand round, centred on the middle.
[Default(640, 360)] uniform float2 world;

// The emitter, as the lab sets it: straight up, 18° wide, 260 to 320 px/s, 2.2 to 3 s.
static const float Heading = -PI / 2;
static const float Spread = 18 * PI / 180;
static const float2 Speed = float2(260, 320);
static const float2 Life = float2(2.2, 3);

struct Particle : IPooled
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    float age;          // seconds
    float life;         // seconds it lives
    float hue;          // turns its colour is nudged by
    float pad;

    /// A newborn at the emitter, with its own direction, speed and length of life.
    static Particle born(inout Birth b)
    {
        Particle p;
        p.position = emitter;
        p.velocity = fromPolar(lerp(Speed.x, Speed.y, b.random(14)), Heading + (b.random(13) - 0.5) * Spread);
        p.age = 0;
        p.life = lerp(Life.x, Life.y, b.random(15));
        p.hue = (b.random(17) - 0.5) * 0.04;
        p.pad = 0;
        return p;
    }

    /// One frame of its life; false once it dies.
    [mutating] bool lived() => moved(this);
};

// 8000 places, 2500 births a second: the longest life (3 s) fits.
static const uint SLOTS = 8000;
static const float RATE = 2500;

[Size(SLOTS)] Pool<Particle> fountain;

/// One frame of a live particle; false once it dies.
bool moved(inout Particle p)
{
    p.age += dt;
    if (p.age >= p.life || any(isnan(p.position)))
        return false;

    // Gravity, then drag.
    p.velocity.y += gravity * dt;
    p.velocity *= exp(-drag * dt);

    // The pusher: away from it, strongest close in.
    float2 to = pusher - p.position;
    float r = length(to);
    float near = saturate(1 - r / max(reach, 1));
    p.velocity -= to / max(r, 1) * push * near * near * dt;

    p.position += p.velocity * dt;

    // The walls: bounce off, losing some speed, and slide along them.
    float2 low = -world * 0.5, high = world * 0.5;
    for (int k = 0; k < 2; k++)
    {
        if (p.position[k] >= low[k] && p.position[k] <= high[k])
            continue;
        p.position[k] = clamp(p.position[k], low[k], high[k]);
        p.velocity[k] = -p.velocity[k] * bounce;
        p.velocity[1 - k] *= 1 - friction;
    }
    return true;
}

void graph()
{
    fountain.begin(RATE);
    fountain.bear();
    fountain.retire();
    particle(frame);
}
