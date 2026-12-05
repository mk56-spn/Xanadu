import xanadu;

const uint COUNT = 3000;
const float LIFE = 3.0;                  // seconds
const float2 WALL = float2(240, 125);    // pixels from the middle

const float2 EMITTER = float2(0, 60);   // where they are born
const float GRAVITY = 260;               // pixels a second, every second
const float DRAG = 0.4;                  // share of the speed lost a second
const float WIND = 180;                  // how hard the swirling flow pushes
const float BOUNCE = 0.5;                // share of the speed a wall gives back

// How each one is drawn: particles.GLOW, DOT, RINGED, SPARK or SQUARE.
const uint SHAPE = particles.GLOW;
const float RADIUS = 3;                  // pixels, at birth
const float STRETCH = 0.015;             // seconds of travel a moving one stretches along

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
    s.velocity = particles.forced(s.velocity, float2(0, GRAVITY));
    s.velocity = particles.dragged(s.velocity, DRAG);
    s.velocity = particles.flowed(s.position, s.velocity, WIND, 120, 0.3);
    s.position += s.velocity * dt;
    particles.bounce(s.position, s.velocity, -WALL, WALL, bool4(true), BOUNCE, 0.1);
}

// The quad is turned to lie along the velocity, longer the faster it goes, with room
// round it for the look. uv carries the half length and the radius on to the shade.
// blend: add adds each one's light to what is under it, so crowds burn bright.
system speck each entity e (in Spark s) in living
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float lived = s.lived();
        float size = RADIUS * (1 - 0.7 * lived);
        float speed = length(s.velocity);
        float2 along = speed > 1e-3 ? s.velocity / speed : float2(1, 0);
        float halfLength = speed * STRETCH * 0.5;
        float reach = particles.reachOf(SHAPE, size);

        float2 corner = (v.uv * 2 - 1) * float2(halfLength + reach, reach);
        v.position = v.rest.position + s.position + along * corner.x + float2(-along.y, along.x) * corner.y;
        v.local = corner;
        v.uv = float2(halfLength, size);
        v.colour = lerp(colours.gold, colours.tomato.withAlpha(0), lived);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge look(f) into frame with blend add;
    }
}

float4 look(ItemInput i)
{
    float cover = particles.cover(SHAPE, i.local, i.uv.x, i.uv.y);
    return float4(i.vertexColour.rgb, i.vertexColour.a * cover);
}
