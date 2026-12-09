// Tints white text along a line in the item's own space, from color_from at
// point_from to color_to at point_to, clamped beyond either end. The text's own
// colour still supplies the alpha, so fades keep working.
import xanadu;

[Default(1, 1, 1, 1)] uniform colour color_from;
[Default(1, 1, 1, 1)] uniform colour color_to;
uniform float2 point_from;
[Default(1, 0)] uniform float2 point_to;

float4 shade(ItemInput i)
{
    float4 tint = Linear(point_from, point_to).coloured(i.local, color_from, color_to);
    return float4(tint.rgb * i.colour.rgb, tint.a * i.colour.a);
}
