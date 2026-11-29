import xanadu;

static const float SIZE = 14;      // the dot's radius, pixels

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 200, sin(t * 2.3) * 110); }

float4 shade(ItemInput i)
{
    colour c = colours.black;
    c.paint(Circle(SIZE).moved(dotAt(time)), colours.cyan);
    return c;
}
