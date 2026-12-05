// The particle lab's FOUNTAIN on the GPU world (xanadu.world): every particle is an entity with a
// Particle and the Fountain tag. A frame plans its births, spawns RATE a second, and steps each
// live one, which despawns when it dies; the draw's list is a query. Modules, in the lab's
// order: gravity, drag, a pusher (the lab's pointer; drag its dot), then the walls.
import xanadu;

// Where the particles come from, in pixels from the middle: drag its dot on the preview.
uniform float2 emitter = float2(0, 150);
// The lab's pointer: it pushes particles away within its reach.
uniform float2 pusher = float2(160, -40);
uniform float push = 450;
uniform float reach = 110;
uniform float gravity = 260;
uniform float drag = 0.15;
// How much speed a wall bounce keeps, and how much the slide along it loses.
uniform float bounce = 0.35;
uniform float friction = 0.2;
// The room the walls stand round, centred on the middle.
uniform float2 room = float2(640, 360);

// The emitter, as the lab sets it: straight up, 18° wide, 260 to 320 px/s, 2.2 to 3 s.
const float Heading = -PI / 2;
const float Spread = 18 * PI / 180;
const float2 Speed = float2(260, 320);
const float2 Life = float2(2.2, 3);

component Particle
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    float age;          // seconds
    float life;         // seconds it lives
    float hue;          // turns its colour is nudged by
    float pad;

    /// A newborn at the emitter, with its own direction, speed and length of life.
    static Particle born(Entity e)
    {
        Particle p;
        p.position = emitter;
        p.velocity = fromPolar(lerp(Speed.x, Speed.y, e.random(14)), Heading + (e.random(13) - 0.5) * Spread);
        p.age = 0;
        p.life = lerp(Life.x, Life.y, e.random(15));
        p.hue = (e.random(17) - 0.5) * 0.04;
        p.pad = 0;
        return p;
    }
}

/// What the fountain made: the draw's and the step's.
tag Fountain;

// At most 8000 at once, 2500 births a second: the longest life (3 s) fits.
const uint MOST = 8000;
const float RATE = 2500;

/// This frame's births, the fraction carried.
resource Births births;

/// The live ones, listed at Sim's end: the draw's copies.
query shown = entity with Particle, Fountain max MOST;

/// One thread, first: this frame's births.
system plan in Sim once writes births
{
    births.step(RATE, MOST);
}

/// This frame's births: live once Sim ends, stepped from the next frame on.
system bear in Sim each i < births.due max MOST reads births
{
    Entity e = spawn;
    if (e is none)
        return;
    add Particle.born(e) to e;
    add Fountain to e;
}

/// Every live particle a frame on: dying despawns it.
system step in Sim each entity e (inout Particle p) with Fountain
{
    if (!moved(p))
        despawn e;
}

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
    float2 low = -room * 0.5, high = room * 0.5;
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
