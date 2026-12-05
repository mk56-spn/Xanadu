import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.lavender;
    let box = Box(float2(240, 160), 24);

    // The same box, moved down and right, painted first so the box covers it.
    let shadow = box.moved(float2(12, 16));
    c.paint(shadow, colours.black.withAlpha(0.35));

    c.paint(box, colours.white);
    return c;
}
