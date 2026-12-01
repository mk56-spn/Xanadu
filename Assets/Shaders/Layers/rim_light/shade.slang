// Rim light layer: crisp directional edge highlight around the shape's boundary,
// shifting automatically with the rig's facing direction (`xif_facing`).
import xanadu;

[Default(0)] uniform float xif_facing;
[Default(-0.5)] uniform float rim_angle;
[Default(0.16)] uniform float rim_width;
[Default(0.85)] uniform float rim_strength;
[Colour] [Default(1, 0.96, 0.85, 1)] uniform float4 rim_colour;

float4 shade(ItemInput i)
{
    float2 centered = i.uv * 2.0 - 1.0;
    float edge = saturate(length(centered));
    float band = smoothstep(1.0 - max(rim_width, 0.01), 1.0, edge);

    float a = rim_angle + xif_facing * 0.65;
    float2 dir = float2(cos(a), sin(a));
    float side = smoothstep(0.0, 0.65, dot(normalize(centered + float2(1e-5, 0.0)), dir));

    float amount = band * side * saturate(rim_strength);
    return float4(lerp(i.colour.rgb, rim_colour.rgb, amount), i.colour.a);
}
