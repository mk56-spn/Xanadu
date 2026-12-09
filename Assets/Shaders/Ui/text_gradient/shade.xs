// Tints white text along a line in the item's own space, from startColour at
// start to endColour at end, clamped beyond either end. The text's own
// colour still supplies the alpha, so fades keep working.
import xanadu;

[Default(1, 1, 1, 1)] uniform colour startColour;
[Default(1, 1, 1, 1)] uniform colour endColour;
uniform float2 start;
[Default(1, 0)] uniform float2 end;

float4 shade(ItemInput i)
{
    float4 tint = Linear(start, end).coloured(i.local, startColour, endColour);
    return float4(tint.rgb * i.colour.rgb, tint.a * i.colour.a);
}
