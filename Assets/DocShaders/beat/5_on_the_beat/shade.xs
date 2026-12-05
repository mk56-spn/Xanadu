import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // beat counts music beats: the song's in a level, the editor's timeline (120 a minute) here.
    // beats. turns it into moves that land on them.

    // A thump on every beat: 1 right on it, dying away fast.
    c.paint(Circle(40 + 20 * beats.pulse()), colours.hotPink);

    // A bop: tilted left, then right, one way each beat.
    c.paint(Box(float2(70), 14).rotated(0.35 * beats.alternate()).moved(float2(-170, -10)), colours.cyan);

    // A spring let go once a bar (every 4 beats): it overshoots and settles.
    c.paint(Star(5, 42).scaled(1 + 0.4 * beats.bounce(4)).moved(float2(170, -10)), colours.gold);

    // Four lights, one for each beat of the bar.
    float which = beats.index() % 4;
    for (int k = 0; k < 4; k++)
    {
        colour light = k == which ? colours.white : colours.white.withAlpha(0.15);
        c.paint(Circle(12).moved(float2(-90 + 60 * k, 100)), light);
    }
    return c;
}
