import xanadu;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;

    // Twin sweeping stage rigs plus a concert beam fan rising from the floor.
    float3 light = beams.stageShow(p, i.canvas.size, colours.cyan, colours.hotPink, 1);
    float floorFan = beams.fan(p, float2(0, 175), 5, -PI * 0.5, 1.3, 0.07, 420, 0.9);
    light += colours.toLinear(colours.gold.rgb) * floorFan * 0.5;

    colour c = colour(0.015, 0.018, 0.032, 1);
    colour f = flare.toColour(light, flare.edgeFade(i.canvas, 0.06));
    c.paint(f.a, f.withAlpha(1), blend.add);
    return c;
}
