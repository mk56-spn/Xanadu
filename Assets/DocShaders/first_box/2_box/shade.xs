import xanadu;

colour shade()
{
    colour c = colours.lavender;

    // A box 240 wide and 160 high, centred on the quad.
    let box = Box(float2(240, 160));
    c.paint(box, colours.white);
    return c;
}
