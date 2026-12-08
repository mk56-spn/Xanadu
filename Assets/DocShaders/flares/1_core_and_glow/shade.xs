import xanadu;

colour shade(Canvas canvas)
{
    float2 p = canvas.centred;

    // A tight hot core plus a long-tailed atmospheric glow, added in linear HDR.
    float core = flare.core(p, 22);
    float glow = flare.glow(p, 90, 1.6) * 0.6;
    float3 light = flare.hotTint(core + glow, colours.gold, 0.85) * (core * 2.4 + glow);

    // Tonemap the HDR energy back to sRGB so the middle goes hot white cleanly.
    colour c = colour(0.02, 0.025, 0.04, 1);
    colour f = flare.toColour(light, flare.edgeFade(canvas));
    c.layer(f, blend.add);
    return c;
}
