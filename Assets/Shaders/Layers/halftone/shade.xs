// Halftone layer: comic/manga dot-screen shading driven by vertical gradient and `xif_depth`.
import xanadu;

[Default(0)] uniform float xif_depth;
[Default(10)] uniform float halftone_spacing;
[Default(0.45)] uniform float halftone_amount;
[Default(0.45)] uniform float halftone_angle;
[Colour] [Default(0.15, 0.14, 0.24, 1)] uniform float4 halftone_colour;

float4 shade(ItemInput i)
{
    float s = sin(halftone_angle);
    float c = cos(halftone_angle);
    float2 p = i.local / max(halftone_spacing * unit, 1e-3);
    float2 rotated = float2(p.x * c - p.y * s, p.x * s + p.y * c);
    float2 cell = frac(rotated) - 0.5;
    float dist = length(cell);

    float shadeBias = saturate(i.uv.y * 0.75 + saturate(-xif_depth) * 0.35);
    float radius = shadeBias * saturate(halftone_amount) * 0.55;
    float dotMask = 1.0 - smoothstep(radius - 0.06, radius + 0.06, dist);

    return float4(lerp(i.colour.rgb, halftone_colour.rgb, dotMask * halftone_colour.a), i.colour.a);
}
