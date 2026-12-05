import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // A Bézier curve: it starts at a, ends at d, and is pulled towards b and c without touching them.
    float2 a = float2(-210, 70);
    float2 b = float2(-100, -110 + 30 * sin(time));
    float2 cc = float2(100, 110 - 30 * sin(time * 1.3));
    float2 d = float2(210, -70);
    Bezier curve = Bezier(a, b, cc, d);

    // The pulls, as thin lines from each end to its handle.
    c.paint(Line(a, b, 1.5), colours.white.withAlpha(0.3));
    c.paint(Line(d, cc, 1.5), colours.white.withAlpha(0.3));
    c.paint(Circle(7).moved(b).hollowed(2), colours.white.withAlpha(0.6));
    c.paint(Circle(7).moved(cc).hollowed(2), colours.white.withAlpha(0.6));

    // The curve itself, 4 px thick.
    c.paint(BezierLine(curve, 4), colours.gold);
    c.paint(Circle(8).moved(a), colours.white);
    c.paint(Circle(8).moved(d), colours.white);
    return c;
}
