import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // A trip that takes 3 seconds, then comes back the same way (bounced).
    Clip trip = clock.looped(6).clip(0, 3).bounced();

    // Keys: a value at points along the clip. Each easing shapes the stretch arriving at its key.
    Keys<float2> path = Keys<float2>(float2(-200, 80))
        .to(0.3, float2(-70, -80), eases.outQuad)
        .to(0.6, float2(70, 80), eases.inOutCubic)
        .to(1, float2(200, -80), eases.outBack);

    // Keys can hold any value that mixes: here a size.
    Keys<float> size = Keys<float>(14).to(0.5, 40, eases.inOutSine).to(1, 14, eases.inOutSine);

    float2 corners[4] = { float2(-200, 80), float2(-70, -80), float2(70, 80), float2(200, -80) };
    for (int k = 0; k < 4; k++)
        c.paint(Circle(8).moved(corners[k]).hollowed(2), colours.white.withAlpha(0.5));

    c.paint(Circle(size.at(trip)).moved(path.at(trip)), colours.cyan);
    return c;
}
