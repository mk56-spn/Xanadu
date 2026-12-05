import xanadu;

float4 shade(ItemInput i)
{
    float2 pos = i.canvas.centred;
    float2 origin = float2(cos(time * 0.45) * 220, sin(time * 0.3) * 100);

    // One call gives you the whole cinematic lens flare — try flare.sun instead!
    float3 light = flare.cinematic(pos, origin, colour(1, 0.72, 0.38, 1));

    // Layer a second, smaller glint on top just by adding its energy.
    light += flare.glint(pos - float2(-180, -80), 40, colours.cyan, time * 1.2) * 0.8;

    colour c = looks.starfield(pos, 0.45, 3);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
