// Gloss band layer: angled specular sheen across visors, metal plates, and blades.
import xanadu;

[Default(0)] uniform float xif_facing;
[Default(0.55)] uniform float gloss_angle;
[Default(0.35)] uniform float gloss_offset;
[Default(0.14)] uniform float gloss_width;
[Default(0.75)] uniform float gloss_strength;
[Colour] [Default(1, 1, 1, 1)] uniform float4 gloss_colour;

float4 shade(ItemInput i)
{
    float2 centered = i.uv - 0.5;
    float2 dir = float2(cos(gloss_angle), sin(gloss_angle));
    float along = dot(centered, dir) + xif_facing * 0.18;
    float w = max(gloss_width, 0.01);
    float primary = 1.0 - smoothstep(w * 0.5, w, abs(along - (gloss_offset - 0.5)));
    float secondary = 1.0 - smoothstep(w * 0.2, w * 0.45, abs(along - (gloss_offset - 0.5 + w * 1.45)));
    float sheen = saturate(primary + secondary * 0.55) * saturate(gloss_strength);
    return float4(lerp(i.colour.rgb, gloss_colour.rgb, sheen), i.colour.a);
}
