import xanadu;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;
    colour tint = colour(1, 0.8, 0.42, 1);

    float core = flare.core(p, 26, 2.2);
    float glow = flare.glow(p, 115, 1.5) * 0.65;

    // A shimmering corona and drifting volumetric-style god rays.
    float cor = flare.corona(p, 190, 14, 0.4);
    float rays = flare.godRays(p, 310, 8, 0.25) * 0.5;

    float3 light = flare.hotTint(core + glow + cor, tint, 0.9) * (core * 2.4 + glow);
    light += colours.toLinear(tint.rgb) * (cor * 0.85 + rays);

    // Two small twinkling glints floating nearby.
    light += flare.glint(p - float2(-150, -65), 44, colours.white, time);
    light += flare.glint(p - float2(170, 55), 34, colours.skyBlue, time + 1.4);

    colour c = colour(0.02, 0.025, 0.04, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
