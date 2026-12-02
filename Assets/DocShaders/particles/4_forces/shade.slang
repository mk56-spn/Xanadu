import xanadu;

static const uint COUNT = 3000;
static const float LIFE = 3.0;                  // seconds
static const float2 WALL = float2(240, 125);    // pixels from the middle

static const float2 EMITTER = float2(0, 60);   // where they are born
static const float GRAVITY = 260;               // pixels a second, every second
static const float DRAG = 0.4;                  // share of the speed lost a second
static const float WIND = 180;                  // how hard the swirling flow pushes
static const float BOUNCE = 0.5;                // share of the speed a wall gives back

// A spark is an entity of the world, which every stack shares: this is what one carries.
[Component]
struct Spark
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    float age;          // seconds since its birth
    float life;         // seconds it lives

    // 0 at birth, 1 at death.
    float lived() { return saturate(age / life); }
};

// How many are born this frame (about COUNT alive at once), and the living, for the draw.
Stored<Births> births;
[Size(COUNT)] Gathered<Entity> living;

// One thread, first thing each frame: this frame's births, and nobody listed yet.
[System(Sim, 1, over: 1)]
void plan(uint i)
{
    births.step(COUNT / LIFE, COUNT);
    living.clear();
}

// Each birth a new spark, live from the end of Sim. e.random(n) is new every life, so no two
// lives are alike.
[System(Sim, over: COUNT)]
void bear(uint i)
{
    if (i >= births.due)
        return;
    Entity e = world.spawn();
    Spark s;
    s.position = EMITTER;
    s.velocity = float2(e.random(1) * 140 - 70, -180 - 80 * e.random(2));
    s.life = LIFE * (0.6 + 0.4 * e.random(3));
    s.age = 0;
    world.set(e, s);
}

// Every spark, every frame: a frame older, gone at the end of its life, else moved and listed.
[System(Sim)]
void move(Entity e, inout Spark s)
{
    s.age += dt;
    if (s.age >= s.life)
    {
        world.despawn(e);
        return;
    }
    // Each force takes the velocity and gives it back a frame later.
    s.velocity = particles.forced(s.velocity, float2(0, GRAVITY));
    s.velocity = particles.dragged(s.velocity, DRAG);
    s.velocity = particles.flowed(s.position, s.velocity, WIND, 120, 0.3);
    s.position += s.velocity * dt;
    particles.bounce(s.position, s.velocity, -WALL, WALL, bool4(true), BOUNCE, 0.1);
    living.add(e);
}

[Draw(shade: look, copies: living)]
ItemVertex speck(ItemVertex v)
{
    Spark s = world.get<Spark>(living[copy]);
    float2 offset = (v.uv - 0.5) * 8;
    v.position = v.rest.position + s.position + offset * (1 - s.lived());
    v.local = offset;
    v.colour = lerp(colours.gold, colours.tomato.withAlpha(0), s.lived());
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(4).filled(i.local, 1)); }

void graph()
{
    speck(frame);
}
