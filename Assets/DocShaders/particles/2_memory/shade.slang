import xanadu;

static const uint COUNT = 400;
static const float2 WALL = float2(240, 125);    // pixels from the middle

struct Dot
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    uint made;
};

// The list lives on the graphics card and keeps what it holds from frame to frame.
[Size(COUNT)] List<Dot> dots;

// [Each] runs once for every dot, all at once, before the draw: d is that dot, and
// whatever move changes is kept. place says which dot it is.
[Each]
void move(inout Dot d, uint place)
{
    if (d.made == 0)                // the list starts as zeros
    {
        d.position = float2(0, 0);
        d.velocity = (random2(float2(place, 1)) - 0.5) * 300;
        d.made = 1;
    }

    // dt is the seconds this frame took.
    d.position += d.velocity * dt;
    if (abs(d.position.x) > WALL.x)
        d.velocity.x = -sign(d.position.x) * abs(d.velocity.x);
    if (abs(d.position.y) > WALL.y)
        d.velocity.y = -sign(d.position.y) * abs(d.velocity.y);
}

// each: dots draws one quad for every dot, handed the dot it shows.
[Draw(each: dots, shade: look)]
ItemVertex speck(Dot d, uint place, ItemVertex v)
{
    float2 offset = (v.uv - 0.5) * 8;
    v.position = v.rest.position + d.position + offset;
    v.local = offset;
    v.colour = colours.hsv(0.55 + 0.15 * random(float2(place, 4)), 0.6, 1);
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, Circle(4).filled(i.local, 1)); }

void graph()
{
    move();
    speck(frame);
}
