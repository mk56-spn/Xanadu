import xanadu;

colour shade()
{
    colour c = colours.lavender;

    // The second number rounds the corners: 24 pixels.
    let box = Box(float2(240, 160), 24);
    c.paint(box, colours.white);
    return c;
}
