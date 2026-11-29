import xanadu;

static const float SLICES = 8;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // Space itself folded into slices: whatever we draw at slice.local turns up in all of them.
    let slice = pattern.slice(SLICES);

    // And a mirror inside each slice, so neighbours meet seamlessly.
    float2 p = slice.local;
    p.x = abs(p.x);

    // In a slice, up (negative y) points away from the middle.
    let leaf = Box(float2(56, 16), 8).rotated(time).moved(float2(20, -75));
    let bead = Circle(10).moved(float2(0, -45 - 55 * sin01(time * 1.3)));
    let spike = Star6(14).rotated(-time * 0.7).moved(float2(28, -112));

    c.paint(leaf.filled(p), colours.hotPink);
    c.paint(bead.filled(p), colours.white);
    c.paint(spike.filled(p), colours.gold);
    return c;
}
