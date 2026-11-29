import xanadu;

static const float COUNT = 9;      // copies round the ring
static const float RADIUS = 90;    // how far out they sit, pixels

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    let petal = Box(float2(80, 34), 17).rotated(0.4);

    // repeated(count, radius): copies in a ring, each facing outwards.
    let flower = petal.repeated(COUNT, RADIUS).rotated(time * 0.4);

    c.paint(flower, colours.hotPink);
    return c;
}
