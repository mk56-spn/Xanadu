import xanadu;

// One dot: rises from the bottom as the clip plays, with its easing's name under it.
void rise(inout colour c, float x, Ease easing, Text name)
{
    Clip up = clock.looped(2).clip(0.3, 1).eased(easing);
    c.paint(Line(float2(x, 70), float2(x, -100), 2), colours.white.withAlpha(0.15));
    c.paint(Circle(22).moved(float2(x, up.mixed(70, -100))), colours.gold);
    c.paint(Label(name.sans(), 22).moved(float2(x, 105)), colours.white.withAlpha(0.7));
}

float4 shade(ItemInput i)
{
    colour c = colours.midnightBlue;

    // The same clip four times. Only the easing changes, and so does the whole feel.
    rise(c, -180, eases.linear, text("linear"));
    rise(c, -60, eases.outCubic, text("outCubic"));
    rise(c, 60, eases.outBack, text("outBack"));
    rise(c, 180, eases.outBounce, text("outBounce"));
    return c;
}
