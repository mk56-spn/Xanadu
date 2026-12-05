import xanadu;

const uint COUNT = 1500;
const float LIFE = 2.0;                  // seconds

const float2 EMITTER = float2(0, 100);  // where they are born

// A spark is an entity of the world, which every stack shares: this is what one carries.
component Spark
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    float age;          // seconds since its birth
    float life;         // seconds it lives

    // 0 at birth, 1 at death.
    float lived() { return saturate(age / life); }
}

// How many are born this frame (about COUNT alive at once).
resource Births births;

// Every live entity with a Spark, listed again at the end of Sim: what the draw runs over.
query living = entity with Spark max COUNT;

// One thread, first thing each frame: this frame's births.
system plan in Sim once writes births
{
    births.step(COUNT / LIFE, COUNT);
}

// Each birth a new spark, live from the end of Sim. e.random(n) is new every life, so no two
// lives are alike.
system bear in Sim each i < births.due max COUNT reads births
{
    Entity e = spawn;
    Spark s;
    s.position = EMITTER;
    s.velocity = float2(e.random(1) * 140 - 70, -180 - 80 * e.random(2));
    s.life = LIFE * (0.6 + 0.4 * e.random(3));
    s.age = 0;
    add s to e;
}

// Every spark, every frame: a frame older, gone at the end of its life, else moved.
system move in Sim each entity e (inout Spark s)
{
    s.age += dt;
    if (s.age >= s.life)
    {
        despawn e;
        return;
    }
    s.velocity.y += 220 * dt;
    s.position += s.velocity * dt;
}

// speck draws one quad for every spark living lists.
system speck each entity e (in Spark s) in living
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float lived = s.lived();               // 0 at birth, 1 at death
        float2 offset = (v.uv - 0.5) * 8;
        v.position = v.rest.position + s.position + offset * (1 - lived);
        v.local = offset;
        v.colour = lerp(colours.gold, colours.tomato.withAlpha(0), lived);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge look(f) into frame;
    }
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(4).filled(i.local, 1)); }
