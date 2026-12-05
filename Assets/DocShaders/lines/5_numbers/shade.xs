import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // A number worked out on the GPU, shown in seven-segment digits like a scoreboard.
    // Here it counts up eight a second; in a level it'd be the combo or the score.
    float combo = floor(time * 8) % 1000;

    // A pop each time it changes: a clip on a clock that loops every eighth of a second.
    Clip pop = clock.looped(0.125).clip(0, 0.1).eased(eases.outQuad).reversed();

    // Digits(value, height, thickness, places): places 4 always shows four, zeros in front.
    let digits = Digits(combo, 80, 8, 4).scaled(1 + 0.08 * pop.progress);
    c.paint(digits.haloed(24, 2), colours.hotPink.withAlpha(0.5), blend.add);
    c.paint(digits, colours.white);

    // The same number with no places, as small as it can be.
    c.paint(Digits(combo, 30, 4).moved(float2(0, 95)), colours.gold);
    return c;
}
