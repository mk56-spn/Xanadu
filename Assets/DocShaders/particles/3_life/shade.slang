import xanadu;

static const uint COUNT = 1500;
static const float LIFE = 2.0;                  // seconds

static const float2 EMITTER = float2(0, 100);  // where they are born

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
        s.velocity = float2(b.random(1) * 140 - 70, -180 - 80 * b.random(2));
        b.lasts = LIFE * (0.6 + 0.4 * b.random(3));
        return s;
    }
};

// COUNT places that live, die and are born again for ever.
[Size(COUNT)] Lives<Spark> sparks;

[Each]
void move(inout Spark s)
{
    s.velocity.y += 220 * dt;
    s.position += s.velocity * dt;
}

[Draw(each: sparks, shade: look)]
ItemVertex speck(Spark s, Life life, ItemVertex v)
{
    float lived = life.lived;               // 0 at birth, 1 at death
    float2 offset = (v.uv - 0.5) * 8;
    v.position = v.rest.position + s.position + offset * (1 - lived);
    v.local = offset;
    v.colour = lerp(colours.gold, colours.tomato.withAlpha(0), lived);
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(4).filled(i.local, 1)); }

void graph()
{
    move();
    speck(frame);
}
