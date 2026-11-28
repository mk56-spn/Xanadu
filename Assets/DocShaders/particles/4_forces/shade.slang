import xanadu;

static const uint COUNT = 3000;
static const float LIFE = 3.0;                  // seconds
static const float2 WALL = float2(240, 125);    // pixels from the middle

static const float2 EMITTER = float2(0, 60);   // where they are born
static const float GRAVITY = 260;               // pixels a second, every second
static const float DRAG = 0.4;                  // share of the speed lost a second
static const float WIND = 180;                  // how hard the swirling flow pushes
static const float BOUNCE = 0.5;                // share of the speed a wall gives back

struct Spark
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second

    static Spark born(inout Birth b)
    {
        Spark s;
        s.position = EMITTER;
        s.velocity = float2(b.random(1) * 140 - 70, -180 - 80 * b.random(2));
        b.lasts = LIFE * (0.6 + 0.4 * b.random(3));
        return s;
    }
};

[Size(COUNT)] Lives<Spark> sparks;

[Each]
void move(inout Spark s)
{
    // Each force takes the velocity and gives it back a frame later.
    s.velocity = particles.forced(s.velocity, float2(0, GRAVITY));
    s.velocity = particles.dragged(s.velocity, DRAG);
    s.velocity = particles.flowed(s.position, s.velocity, WIND, 120, 0.3);
    s.position += s.velocity * dt;
    particles.bounce(s.position, s.velocity, -WALL, WALL, bool4(true), BOUNCE, 0.1);
}

[Draw(each: sparks, shade: look)]
ItemVertex speck(Spark s, Life life, ItemVertex v)
{
    float2 offset = (v.uv - 0.5) * 8;
    v.position = v.rest.position + s.position + offset * (1 - life.lived);
    v.local = offset;
    v.colour = lerp(colours.gold, colours.tomato.withAlpha(0), life.lived);
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(4).filled(i.local, 1)); }

void graph()
{
    move();
    speck(frame);
}
