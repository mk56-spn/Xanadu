// Builds the screen copy's blur pyramid: 6 levels of 13-tap Jimenez Gaussian-like halving
// (Jimenez, "Next Generation Post Processing in Call of Duty: Advanced Warfare"), so a frosted
// panel reading a low mip level looks smooth without 2x2 box aliasing.

[Scale(0.5)] [Compact] image float4 mip1;
[Scale(0.25)] [Compact] image float4 mip2;
[Scale(0.125)] [Compact] image float4 mip3;
[Scale(0.0625)] [Compact] image float4 mip4;
[Scale(0.03125)] [Compact] image float4 mip5;
[Scale(0.015625)] [Compact] image float4 mip6;

float3 jimenez(Sampled src, float2 at, float2 size)
{
    float3 centre  = src.at(at, size).rgb;
    float3 inner   = src.at(at + float2(-1, -1), size).rgb + src.at(at + float2(1, -1), size).rgb
                   + src.at(at + float2(-1,  1), size).rgb + src.at(at + float2(1,  1), size).rgb;
    float3 edges   = src.at(at + float2( 0, -2), size).rgb + src.at(at + float2(-2, 0), size).rgb
                   + src.at(at + float2( 2,  0), size).rgb + src.at(at + float2( 0, 2), size).rgb;
    float3 corners = src.at(at + float2(-2, -2), size).rgb + src.at(at + float2(2, -2), size).rgb
                   + src.at(at + float2(-2,  2), size).rgb + src.at(at + float2(2,  2), size).rgb;
    return centre * 0.125 + inner * 0.125 + edges * 0.0625 + corners * 0.03125;
}

system halve0 each pixel p in mip1
{
    float2 texel = 1.0 / frame.screen;
    float2 uv = (float2(p.at) + 0.5) * 2.0 * texel;
    float3 centre  = screenTexture.SampleLevel(uv, 0.0).rgb;
    float3 inner   = screenTexture.SampleLevel(uv + texel * float2(-1, -1), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(1, -1), 0.0).rgb
                   + screenTexture.SampleLevel(uv + texel * float2(-1,  1), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(1,  1), 0.0).rgb;
    float3 edges   = screenTexture.SampleLevel(uv + texel * float2( 0, -2), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(-2, 0), 0.0).rgb
                   + screenTexture.SampleLevel(uv + texel * float2( 2,  0), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2( 0, 2), 0.0).rgb;
    float3 corners = screenTexture.SampleLevel(uv + texel * float2(-2, -2), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(2, -2), 0.0).rgb
                   + screenTexture.SampleLevel(uv + texel * float2(-2,  2), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(2,  2), 0.0).rgb;
    p.value = float4(centre * 0.125 + inner * 0.125 + edges * 0.0625 + corners * 0.03125, 1.0);
}

system halve1 each pixel p in mip2 reads mip1
{
    p.value = float4(jimenez(sampled(mip1), (float2(p.at) + 0.5) * 2.0, ceil(frame.screen * 0.5)), 1.0);
}

system halve2 each pixel p in mip3 reads mip2
{
    p.value = float4(jimenez(sampled(mip2), (float2(p.at) + 0.5) * 2.0, ceil(frame.screen * 0.25)), 1.0);
}

system halve3 each pixel p in mip4 reads mip3
{
    p.value = float4(jimenez(sampled(mip3), (float2(p.at) + 0.5) * 2.0, ceil(frame.screen * 0.125)), 1.0);
}

system halve4 each pixel p in mip5 reads mip4
{
    p.value = float4(jimenez(sampled(mip4), (float2(p.at) + 0.5) * 2.0, ceil(frame.screen * 0.0625)), 1.0);
}

system halve5 each pixel p in mip6 reads mip5
{
    p.value = float4(jimenez(sampled(mip5), (float2(p.at) + 0.5) * 2.0, ceil(frame.screen * 0.03125)), 1.0);
}
