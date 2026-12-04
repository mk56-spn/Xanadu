import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // Text: a line of up to 20 characters. Start from a literal, then add numbers worked out here.
    Text score = text("SCORE ").sans();
    score.append(int(time * 1234) % 100000);

    // A Label draws it as a shape, centred: fill it, halo it, move it like any other.
    let label = Label(score, 56).moved(float2(0, -60));
    c.paint(label.haloed(16, 2), colours.gold.withAlpha(0.5), blend.add);
    c.paint(label, colours.white);

    // A Letter is one character on its own, so each can move its own way. letterAt says
    // where it sits in the line; this wave bounces them one after another.
    Text word = text("ON BEAT!").sans();
    for (uint k = 0; k < word.count; k++)
    {
        Clip hop = clock.looped(1.6).clip(0, 0.3).staggered(k, 0.08).bounced().eased(eases.outQuad);
        float2 at = word.letterAt(k, 64) + float2(0, 70 - 30 * hop.progress);
        c.paint(Letter(word, k, 64).moved(at), colours.oklch(0.8, 0.16, k / 8.0));
    }
    return c;
}
