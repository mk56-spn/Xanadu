import xanadu;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;

    float core = flare.core(p, 20);
    float glow = flare.glow(p, 85, 1.65) * 0.55;
    float3 light = flare.hotTint(core + glow, colours.gold, 0.85) * (core * 2.2 + glow);

    // An anamorphic streak sweeps across the frame with a cool chromatic fringe.
    light += flare.anamorphic(p, 420, 6, colours.skyBlue, 0, 0.14) * 0.9;

    colour c = colour(0.02, 0.025, 0.04, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
