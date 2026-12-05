import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // A clock that starts again every 2 seconds, and a clip on it: 0.2 s in, 0.6 s long.
    Clock loop = clock.looped(2);
    Clip grow = loop.clip(0.2, 0.6);

    // progress is 0 before the clip, climbs to 1 through it, and stays at 1 after.
    c.paint(Circle(10 + 50 * grow.progress).moved(float2(0, -30)), colours.gold);

    // Underneath: the clock's 2 seconds as a bar, the clip on it, and where the clock is now.
    float2 left = float2(-200, 100), right = float2(200, 100);
    c.paint(Line(left, right, 6), colours.white.withAlpha(0.2));
    c.paint(Line(lerp(left, right, 0.2 / 2), lerp(left, right, grow.end / 2), 6), colours.gold);
    c.paint(Circle(9).moved(lerp(left, right, loop.now / 2)), colours.white);
    return c;
}
