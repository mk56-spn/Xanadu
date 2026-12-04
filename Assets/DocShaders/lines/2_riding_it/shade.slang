import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;
    Bezier curve = Bezier(float2(-210, 70), float2(-90, -160), float2(90, 160), float2(210, -70));
    c.paint(BezierLine(curve, 3), colours.white.withAlpha(0.25));

    // at(t) is where the curve is, t of the way along; tangent(t) is which way it heads there.
    Clip ride = clock.looped(4).clip(0, 2).bounced().eased(eases.inOutSine);
    float t = ride.progress;
    float2 where = curve.at(t);
    float2 heading = curve.tangent(t);

    // An arrow points right until it's turned, so turn it to face along the curve.
    float facing = atan2(heading.y, heading.x);
    c.paint(Arrow(56, 7, 22).moved(float2(-28, 0)).rotated(facing).moved(where), colours.cyan);

    // Little ticks every tenth of the way, to show t isn't spread evenly along the length.
    for (int k = 0; k <= 10; k++)
        c.paint(Circle(4).moved(curve.at(k / 10.0)), colours.gold);
    return c;
}
