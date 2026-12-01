// Smear fade layer: directional alpha and energy streaking fade along UV or `xif_speed`.
import xanadu;

[Default(0, 0)] uniform float2 xif_speed;
[Default(0)] uniform float smear_angle;
[Default(0.75)] uniform float smear_fade;
[Default(6)] uniform float smear_streaks;
[Colour] [Default(1, 0.85, 0.5, 1)] uniform float4 smear_tint;

float4 shade(ItemInput i)
{
    float speedMag = length(xif_speed);
    float2 dir = speedMag > 1.0
        ? xif_speed / speedMag
        : float2(cos(smear_angle), sin(smear_angle));
    float2 perp = float2(-dir.y, dir.x);

    float2 centered = i.uv - 0.5;
    float along = saturate(dot(centered, dir) + 0.5);
    float across = dot(centered, perp);
    float streak = 0.75 + 0.25 * sin(across * max(smear_streaks, 1.0) * 6.2831853);

    float alpha = pow(along, max(smear_fade * 2.0, 0.1)) * streak;
    float3 col = lerp(smear_tint.rgb, i.colour.rgb, along);
    return float4(col, i.colour.a * saturate(alpha));
}
