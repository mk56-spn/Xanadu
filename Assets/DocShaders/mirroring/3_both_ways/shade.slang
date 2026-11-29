import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    let wing = Box(float2(110, 46), 23).rotated(-0.5).moved(float2(65, 45));

    // mirrored(x, y): the right half is copied to the left, and the bottom half
    // to the top. So the wing starts low and to the right.
    let wings = wing.mirrored(true, true);

    // The folded thing is a shape like any other, so it can be moved and turned.
    c.paint(wings.rotated(time * 0.5), colours.hotPink);
    return c;
}
