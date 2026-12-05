import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // A Spline goes through every point it's given (a Bézier only passes near its handles).
    Spline s = Spline(5);
    float2 points[8] = { float2(-210, 30), float2(-145, -70), float2(-80, 30), float2(-25, -85),
                         float2(30, -20), float2(10, 50), float2(105, 25), float2(210, -50) };
    for (int k = 0; k < 8; k++)
        s.add(points[k]);

    // Draw it on: tracedTo shows the first part of it. Two seconds to draw, one to hold.
    Clip draw = clock.looped(3).clip(0, 2).eased(eases.inOutSine);
    c.paint(s.tracedTo(draw.progress), colours.gold);

    // A glowing pen tip where the drawing has got to.
    let tip = Circle(4).moved(s.at(draw.progress));
    c.paint(tip.haloed(30, 3), colours.orange, blend.add);
    c.paint(tip, colours.white);
    return c;
}
