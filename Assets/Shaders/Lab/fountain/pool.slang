// The particle lab's FOUNTAIN on the GPU world (xanadu.world): every particle is an entity with a
// Particle and the Fountain tag. A frame plans its births, spawns RATE a second, and steps each
// live one, which despawns when it dies and lists itself for the draw. Modules, in the lab's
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
// The room the walls stand round, centred on the middle.
[Default(640, 360)] uniform float2 room;

// The emitter, as the lab sets it: straight up, 18° wide, 260 to 320 px/s, 2.2 to 3 s.
static const float Heading = -PI / 2;
static const float Spread = 18 * PI / 180;
static const float2 Speed = float2(260, 320);
static const float2 Life = float2(2.2, 3);

[Component]
struct Particle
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
};

/// What the fountain made: the draw's and the step's.
[Tag]
struct Fountain {};

// At most 8000 at once, 2500 births a second: the longest life (3 s) fits.
static const uint MOST = 8000;
static const float RATE = 2500;

/// The births owed (a fraction carries) and due this frame.
struct Owed
{
    float owed;
    uint due;
};
Stored<Owed> births;

/// The live ones this frame, for the draw.
[Size(MOST)] Gathered<Entity> shown;

/// One thread, first: this frame's births, and nothing shown yet.
[System(Sim, 1, over: 1)]
void plan(uint i)
{
    float owed = births.owed + RATE * dt;
    births.due = uint(owed);
    births.owed = min(owed - births.due, float(MOST));
    shown.clear();
}

/// This frame's births: live once Sim ends, stepped from the next frame on.
[System(Sim, over: MOST)]
void bear(uint i)
{
    if (i >= births.due)
        return;
    Entity e = world.spawn();
    if (e.isNone)
        return;
    world.set(e, Particle.born(e));
    world.tag<Fountain>(e);
}

/// Every live particle a frame on: dying despawns it, living shows it.
[System(Sim)] [With(Fountain)]
void step(Entity e, inout Particle p)
{
    if (!moved(p))
    {
        world.despawn(e);
        return;
    }
    shown.add(e);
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

void graph()
{
    particle(frame);
}
