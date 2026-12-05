import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // An Outline: a closed shape through corners you add, in order. Here a little house.
    Outline house;
    house.add(float2(-60, 50)); house.add(float2(60, 50)); house.add(float2(60, -10));
    house.add(float2(0, -60)); house.add(float2(-60, -10));
    c.paint(house.moved(float2(-140, 0)), colours.gold);
    c.paint(house.moved(float2(-140, 0)).hollowed(3), colours.white);

    // A Polyline: an open path through points, any thickness. Points worked out each frame make
    // a moving graph: a sound wave, a heart monitor, a level meter.
    Polyline wave = Polyline(3);
    for (int k = 0; k < 24; k++)
    {
        float x = k / 23.0;
        float y = sin(x * 12 + time * 4) * 30 + sin(x * 31 - time * 7) * 12;
        wave.add(float2(-10 + 230 * x, y));
    }
    c.paint(wave.haloed(14, 2), colours.cyan.withAlpha(0.5), blend.add);
    c.paint(wave, colours.cyan);
    return c;
}
