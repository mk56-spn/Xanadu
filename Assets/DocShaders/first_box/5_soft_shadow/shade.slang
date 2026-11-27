import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.lavender;
    let box = Box(float2(240, 160), 24);

    // filled(40) smooths the shadow's edge over 40 pixels instead of 1.
    let shadow = box.moved(float2(12, 16));
    c.paint(shadow.filled(40), colours.black.withAlpha(0.35));

    c.paint(box, colours.white);
    return c;
}
