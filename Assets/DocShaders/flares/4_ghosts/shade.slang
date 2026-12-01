import xanadu;

float4 shade(ItemInput i)
{
    float2 pos = i.canvas.centred;
    // Swing the light around the frame so the optical axis comes alive.
    float2 origin = float2(cos(time * 0.6) * 230, sin(time * 0.4) * 110);
    float2 p = pos - origin;
    colour tint = colour(1, 0.72, 0.38, 1);

    float core = flare.core(p, 18);
    float glow = flare.glow(p, 78, 1.65) * 0.55;
    float3 light = flare.hotTint(core + glow, tint, 0.85) * (core * 2.2 + glow);
    light += flare.anamorphic(p, 380, 6, colours.skyBlue) * 0.8;
    light += colours.toLinear(tint.rgb) * flare.starburst(p, 200, 6, 10) * 0.85;
    light += flare.rainbowRing(p, 125, 14, 0.075) * 0.25;

    // Hexagonal iris ghosts and a lens-edge caustic arc mirror across (0, 0).
    light += flare.ghosts(pos, origin, 6, 3.17, 6) * 0.5;
    light += flare.causticArc(pos, origin, 185, 22, 0.09) * 0.25;

    colour c = colour(0.02, 0.025, 0.04, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
