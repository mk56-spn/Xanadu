// Cel shade layer: 2- or 3-band stylized directional lighting across the shape's UV,
// automatically tracking the rig's facing angle (`xif_facing`) and bone orientation.
import xanadu;

[Default(0)] uniform float xif_facing;
[Default(-0.6)] uniform float cel_angle;
[Default(0.45)] uniform float cel_split;
[Default(0.04)] uniform float cel_softness;
[Options("2-band|3-band")] [Default(0)] uniform float cel_bands;
[Colour] [Default(0.55, 0.52, 0.68, 1)] uniform float4 cel_shadow;
[Colour] [Default(1.18, 1.15, 1.08, 1)] uniform float4 cel_highlight;

float4 shade(ItemInput i)
{
    float2 centered = i.uv * 2.0 - 1.0;
    float a = cel_angle + xif_facing * 0.65;
    float2 lightDir = float2(cos(a), sin(a));
    float lit = dot(centered, lightDir) * 0.5 + 0.5;
    float soft = max(cel_softness, 0.002);

    float band = smoothstep(cel_split - soft, cel_split + soft, lit);
    float3 shaded = lerp(i.colour.rgb * cel_shadow.rgb, i.colour.rgb, band);

    if (cel_bands > 0.5)
    {
        float hi = smoothstep(cel_split + 0.25 - soft, cel_split + 0.25 + soft, lit);
        shaded = lerp(shaded, i.colour.rgb * cel_highlight.rgb, hi * 0.7);
    }
    return float4(shaded, i.colour.a);
}
