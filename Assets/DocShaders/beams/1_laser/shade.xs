import xanadu;

colour shade(Canvas canvas)
{
    float2 p = canvas.centred;
    float2 a = float2(-240, 50);
    float2 b = float2(240, -50);

    // A sharp laser beam: hot white core inside a wide inverse-power glow.
    float beam = beams.laser(p, a, b, 6, 36, 0.15);
    float3 light = flare.hotTint(beam, colours.hotPink, 0.88) * beam;

    colour c = colour(0.015, 0.018, 0.032, 1);
    colour f = flare.toColour(light, flare.edgeFade(canvas, 0.06));
    c.layer(f, blend.add);
    return c;
}
