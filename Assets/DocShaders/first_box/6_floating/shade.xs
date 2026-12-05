import xanadu;

float4 shade(ItemInput i)
{
    colour c = colours.lavender;

    // lift goes 0 → 1 → 0 every few seconds.
    float lift = sin(time * 2) * 0.5 + 0.5;

    // The box rises; its shadow stays behind, grows softer and fainter.
    let box = Box(float2(240, 160), 24).moved(float2(0, -10 * lift));
    let shadow = Box(float2(240, 160), 24).moved(float2(12, 16 + 6 * lift));
    c.paint(shadow.filled(30 + 30 * lift), colours.black.withAlpha(0.4 - 0.15 * lift));

    c.paint(box, colours.white);
    return c;
}
