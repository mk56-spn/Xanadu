import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // One wing: a rounded box, tilted, then pushed off to the right.
    let wing = Box(float2(150, 60), 30).rotated(-0.5).moved(float2(85, -20));

    c.paint(wing, colours.hotPink);
    return c;
}
