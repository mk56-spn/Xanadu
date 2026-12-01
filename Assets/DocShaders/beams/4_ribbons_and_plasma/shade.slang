import xanadu;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;
    float2 a = float2(-240, 0);
    float2 b = float2(240, 0);

    // A waving energy ribbon above, and a braided plasma arc below.
    float rib = beams.ribbon(p, a - float2(0, 75), b - float2(0, 75), 10, 22, 3, 3.5);
    float3 light = flare.hotTint(rib, colours.gold, 0.8) * rib;
    light += beams.plasma(p, a + float2(0, 70), b + float2(0, 70), colours.skyBlue, 8, 26, 4);

    colour c = colour(0.015, 0.018, 0.032, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas, 0.06));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
