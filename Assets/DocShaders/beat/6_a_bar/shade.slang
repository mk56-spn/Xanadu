import xanadu;

float4 shade(ItemInput i)
{
    // A clock counting beats, starting again every bar of four.
    Clock bar = clock.beats.looped(4);

    // The background breathes once a bar.
    colour c = colours.midnightBlue.mixed(colours.indigo, beats.pulse(4, 0.6));

    // Eight dots round a ring, each popping in half a beat after the one before. The last
    // lands as the bar ends, and the next bar starts them all again.
    for (int k = 0; k < 8; k++)
    {
        Clip pop = bar.clip(0, 0.5).staggered(k, 0.5).eased(eases.outBack);
        float a = k * TAU / 8 - PI / 2;
        float2 at = float2(cos(a), sin(a)) * 105;
        c.paint(Circle(16 * pop.progress).moved(at), colours.oklch(0.8, 0.15, k / 8.0));
    }

    // On the first beat of each bar, a ring rushes out and fades.
    Clip ring = bar.clip(0, 1.5).eased(eases.outCubic);
    c.paint(Circle(30 + 220 * ring.progress).hollowed(4), colours.white.withAlpha(1 - ring.progress));

    // And a heart in the middle on every beat.
    c.paint(Circle(32 + 10 * beats.pulse()), colours.hotPink);
    return c;
}
