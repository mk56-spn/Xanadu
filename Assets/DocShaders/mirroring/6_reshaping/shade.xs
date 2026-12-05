import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;
    float wave = sin01(time * 2);

    // elongated pulls a shape apart and fills the gap straight.
    let pill = Circle(40).elongated(float2(160 * wave, 0)).moved(float2(0, -90));

    // hollowed leaves just a shell round the edge. Do it twice for two rings.
    let rings = Circle(55).hollowed(16).hollowed(4);

    // grown pushes the edge outwards, rounding sharp corners as it goes.
    let star = Star6(24).grown(12 * wave).moved(float2(0, 92));

    c.paint(pill, colours.hotPink);
    c.paint(rings, colours.white);
    c.paint(star, colours.gold);
    return c;
}
