import xanadu;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;
    colour tint = colour(1, 0.72, 0.38, 1);

    float core = flare.core(p, 18);
    float glow = flare.glow(p, 80, 1.65) * 0.5;
    float3 light = flare.hotTint(core + glow, tint, 0.85) * (core * 2.2 + glow);
    light += flare.anamorphic(p, 400, 6, colours.skyBlue) * 0.75;

    // 6-blade aperture diffraction spikes and a chromatic halo ring.
    float spikes = flare.starburst(p, 210, 6, 10, time * 0.12);
    light += colours.toLinear(tint.rgb) * spikes * 0.95;
    light += flare.rainbowRing(p, 130, 14, 0.08) * 0.3;

    colour c = colour(0.02, 0.025, 0.04, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
