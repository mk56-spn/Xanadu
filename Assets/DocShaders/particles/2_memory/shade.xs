import xanadu;

const uint COUNT = 400;
const float2 WALL = float2(240, 125);    // pixels from the middle

struct Dot
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    uint made;
};

// The list lives on the graphics card and keeps what it holds from frame to frame.
list Dot dots[COUNT];

// move runs once for every dot, all at once: d is that dot, and whatever move
// changes is kept. place says which dot it is.
system move each row place (inout Dot d) in dots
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

// speck draws one quad for every dot, after move (it reads the dots move writes).
system speck each row place (in Dot d) in dots
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float2 offset = (v.uv - 0.5) * 8;
        v.position = v.rest.position + d.position + offset;
        v.local = offset;
        v.colour = colours.hsv(0.55 + 0.15 * random(float2(place, 4)), 0.6, 1);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge look(f) into frame;
    }
}

float4 look(ItemInput i) { return float4(i.colour.rgb, Circle(4).filled(i.local, 1)); }
