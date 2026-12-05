// Outline layer: crisp inner silhouette stroke near the shape's UV boundary,
// making flat programmer shapes immediately read as cohesive stylized art.
import xanadu;

[Default(0.06)] uniform float outline_width;
[Default(0.015)] uniform float outline_softness;
[Colour] [Default(0.08, 0.07, 0.12, 1)] uniform float4 outline_colour;

float4 shade(ItemInput i)
{
    float2 d = min(i.uv, 1.0 - i.uv);
    float edgeDist = min(d.x, d.y);
    float soft = max(outline_softness, 0.002);
    float stroke = 1.0 - smoothstep(outline_width - soft, outline_width + soft, edgeDist);
    return float4(lerp(i.colour.rgb, outline_colour.rgb, stroke * outline_colour.a), i.colour.a);
}
