import xanadu;

static const uint COUNT = 1500;
static const float LIFE = 2.0;                  // seconds

static const float2 EMITTER = float2(0, 100);  // where they are born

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
    s.velocity.y += 220 * dt;
    s.position += s.velocity * dt;
    living.add(e);
}

[Draw(shade: look, copies: living)]
ItemVertex speck(ItemVertex v)
{
    Spark s = world.get<Spark>(living[copy]);
    float lived = s.lived();               // 0 at birth, 1 at death
    float2 offset = (v.uv - 0.5) * 8;
    v.position = v.rest.position + s.position + offset * (1 - lived);
    v.local = offset;
    v.colour = lerp(colours.gold, colours.tomato.withAlpha(0), lived);
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(4).filled(i.local, 1)); }

void graph()
{
    speck(frame);
}
