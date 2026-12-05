import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // time counts seconds since the start. sin turns it into a swing: -1, up to 1 and back.
    float swing = sin(time * 3);

    c.paint(Circle(30).moved(float2(0, 100 * swing)), colours.gold);
    return c;
}
