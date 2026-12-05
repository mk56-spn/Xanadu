import xanadu;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;

    // Two dusty volumetric spotlights crossing from the top corners.
    float leftAngle = 1.05 + sin(time * 0.8) * 0.3;
    float rightAngle = PI - 1.05 - cos(time * 0.7) * 0.3;

    float3 light = beams.lightCone(p, float2(-240, -165), leftAngle, colours.cyan, 0.2, 520, 0.45, 0.2);
    light += beams.lightCone(p, float2(240, -165), rightAngle, colours.hotPink, 0.2, 520, 0.45, 0.7);

    colour c = colour(0.015, 0.018, 0.032, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas, 0.06));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
