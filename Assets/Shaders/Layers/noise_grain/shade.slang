// Noise grain layer: procedural paper/cloth/stipple texture with zero image assets needed.
import xanadu;

[Default(12)] uniform float grain_scale;
[Default(0.14)] uniform float grain_strength;
[Default(0.5)] uniform float grain_contrast;

float4 shade(ItemInput i)
{
    float2 p = i.local / max(grain_scale * unit, 1e-3);
    float n = noise.fbm(p, 3);
    float delta = (n - 0.5) * 2.0 * grain_contrast;
    float3 textured = saturate(i.colour.rgb + delta * grain_strength);
    return float4(textured, i.colour.a);
}
