// Depth shade layer: automatically darkens and cools parts sitting behind the plane
// (`xif_depth < 0`), giving instant front/back limb separation in 2.5D poses.
import xanadu;

[Default(0)] uniform float xif_depth;
[Default(0.45)] uniform float depth_darken;
[Default(0.35)] uniform float depth_desat;
[Colour] [Default(0.45, 0.50, 0.72, 1)] uniform float4 depth_tint;

float4 shade(ItemInput i)
{
    // Receding parts have negative xif_depth; front parts stay untouched.
    float back = saturate(-xif_depth);
    if (back <= 0.0)
        return i.colour;

    float luma = dot(i.colour.rgb, float3(0.299, 0.587, 0.114));
    float3 muted = lerp(i.colour.rgb, float3(luma, luma, luma), saturate(depth_desat) * back);
    float3 darkened = muted * lerp(float3(1.0, 1.0, 1.0), depth_tint.rgb, saturate(depth_darken) * back);
    return float4(darkened, i.colour.a);
}
