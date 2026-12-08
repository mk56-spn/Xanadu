import xanadu;

colour shade(Canvas canvas)
{
    float2 p = canvas.centred;
    float2 a = float2(-250, 40);
    float2 b = float2(210, sin(time * 1.3) * 85);

    // laserHit bundles the beam, a travelling pulse, an emitter bloom and an impact sparkle.
    float3 light = beams.laserHit(p, a, b, colour(1, 0.22, 0.55, 1), 6, 34, 26, 0.18);

    colour c = colour(0.015, 0.018, 0.032, 1);
    colour f = flare.toColour(light, flare.edgeFade(canvas, 0.06));
    c.layer(f, blend.add);
    return c;
}
