import xanadu;

static const float SPACING = 90;   // pixels from one copy to the next

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    let star = Star6(14).rotated(time);
    let bright = Star6(14).rotated(-time);

    // tiled(spacing) copies over a grid for ever. A second number keeps
    // only that many either side of the middle.
    c.paint(star.tiled(SPACING), colours.slateBlue);
    c.paint(bright.tiled(SPACING, 1), colours.gold);
    return c;
}
