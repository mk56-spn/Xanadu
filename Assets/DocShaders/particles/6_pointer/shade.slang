import xanadu;

static const uint COUNT = 20000;
static const float LIFE = 3.0;                  // seconds
static const float2 WALL = float2(240, 125);    // pixels from the middle

static const float2 EMITTER = float2(-100, 60);
static const float2 WHIRL = float2(110, -20);   // spins particles round itself and drags them in
static const float SPIN = 900;                  // how hard it spins them
static const float PULL = 350;                  // how hard it drags them in
static const float REACH = 160;                 // how far it is felt, in pixels
static const float GRAVITY = 150;
static const float DRAG = 0.6;
static const float WIND = 120;
static const float BOUNCE = 0.5;

// How each one is drawn: particles.GLOW, DOT, RINGED, SPARK or SQUARE.
static const uint SHAPE = particles.GLOW;
static const float RADIUS = 1.5;
static const float STRETCH = 0.015;

struct Spark
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second

    // A new spark, and how long it lasts. b.random(n) is new every life, so no two
    // lives are alike.
    static Spark born(inout Birth b)
    {
        Spark s;
        s.position = EMITTER;
        s.velocity = float2(b.random(1) * 160 - 40, -170 - 90 * b.random(2));
        b.lasts = LIFE * (0.6 + 0.4 * b.random(3));
        return s;
    }
};

// COUNT places that live, die and are born again for ever.
[Size(COUNT)] Lives<Spark> sparks;

[Each]
void move(inout Spark s)
{
    s.velocity = particles.forced(s.velocity, float2(0, GRAVITY));
    s.velocity = particles.dragged(s.velocity, DRAG);
    s.velocity = particles.flowed(s.position, s.velocity, WIND, 120, 0.3);
    s.velocity = particles.swirled(s.position, s.velocity, WHIRL, SPIN, REACH, PULL);
    s.position += s.velocity * dt;
    particles.bounce(s.position, s.velocity, -WALL, WALL, bool4(true), BOUNCE, 0.1);
}

[Draw(each: sparks, shade: look, blend: add)]
ItemVertex speck(Spark s, Life life, ItemVertex v)
{
    float lived = life.lived;
    float size = RADIUS * (1 - 0.7 * lived);
    float speed = length(s.velocity);
    float2 along = speed > 1e-3 ? s.velocity / speed : float2(1, 0);
    float halfLength = speed * STRETCH * 0.5;
    float reach = particles.reachOf(SHAPE, size);

    float2 corner = (v.uv * 2 - 1) * float2(halfLength + reach, reach);
    v.position = v.rest.position + s.position + along * corner.x + float2(-along.y, along.x) * corner.y;
    v.local = corner;
    v.uv = float2(halfLength, size);
    // Blue when slow, white hot when fast, fainter with so many on top of each other.
    colour c = lerp(colours.skyBlue, colours.white, saturate(speed / 500));
    v.colour = c.withAlpha(0.15 * (1 - lived));
    return v;
}

float4 look(ItemInput i)
{
    float cover = particles.cover(SHAPE, i.local, i.uv.x, i.uv.y);
    return float4(i.vertexColour.rgb, i.vertexColour.a * cover);
}

void graph()
{
    move();
    speck(frame);
}
