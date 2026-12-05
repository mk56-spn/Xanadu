import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    let wing = Box(float2(150, 60), 30).rotated(-0.5).moved(float2(85, -20));

    // Folded down the middle: the right half is copied over the left.
    let wings = wing.mirrored();

    c.paint(wings, colours.hotPink);
    return c;
}
