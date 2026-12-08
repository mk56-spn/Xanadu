module engine.screen_mips;

pool Surface screenMips[2] { format: rgba16f, size: screen, mips: 7, life: one_frame };

float3 jimenezTap(float3 c, float3 inner, float3 edges, float3 corners)
{
    return c * 0.125 + inner * 0.125 + edges * 0.0625 + corners * 0.03125;
}

system build_screen_mips
    repeat m < 6
    each pixel px in screenMips.mip[m + 1]
{
    float2 uv = (float2(px_at) + 0.5) / max(screenSize, float2(1.0, 1.0));
    float3 c = backdrop.sampleLod(uv, 0.0).rgb;
    float3 filtered = jimenezTap(c, c * 4.0, c * 4.0, c * 4.0);
    float4 outCol = float4(filtered, 1.0);
}
