// Builds the screen copy's blur pyramid: 6 levels of 13-tap Jimenez Gaussian-like halving
// (Jimenez, "Next Generation Post Processing in Call of Duty: Advanced Warfare"), so a frosted
// panel reading a low mip level looks smooth without 2x2 box aliasing.

[Compact] [Scale(0.5)]      Image<float4> mip1;
[Compact] [Scale(0.25)]     Image<float4> mip2;
[Compact] [Scale(0.125)]    Image<float4> mip3;
[Compact] [Scale(0.0625)]   Image<float4> mip4;
[Compact] [Scale(0.03125)]  Image<float4> mip5;
[Compact] [Scale(0.015625)] Image<float4> mip6;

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

[Pixels(over: mip1)]
void halve0(ItemInput i)
{
    float2 texel = 1.0 / frame.screen;
    float2 uv = (float2(group.pixel) + 0.5) * 2.0 * texel;
    float3 centre  = screenTexture.SampleLevel(uv, 0.0).rgb;
    float3 inner   = screenTexture.SampleLevel(uv + texel * float2(-1, -1), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(1, -1), 0.0).rgb
                   + screenTexture.SampleLevel(uv + texel * float2(-1,  1), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(1,  1), 0.0).rgb;
    float3 edges   = screenTexture.SampleLevel(uv + texel * float2( 0, -2), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(-2, 0), 0.0).rgb
                   + screenTexture.SampleLevel(uv + texel * float2( 2,  0), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2( 0, 2), 0.0).rgb;
    float3 corners = screenTexture.SampleLevel(uv + texel * float2(-2, -2), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(2, -2), 0.0).rgb
                   + screenTexture.SampleLevel(uv + texel * float2(-2,  2), 0.0).rgb + screenTexture.SampleLevel(uv + texel * float2(2,  2), 0.0).rgb;
    mip1[group.pixel] = float4(centre * 0.125 + inner * 0.125 + edges * 0.0625 + corners * 0.03125, 1.0);
}

[Pixels(over: mip2)]
void halve1(ItemInput i)
{
    mip2[group.pixel] = float4(jimenez(sampled(mip1), (float2(group.pixel) + 0.5) * 2.0, ceil(frame.screen * 0.5)), 1.0);
}

[Pixels(over: mip3)]
void halve2(ItemInput i)
{
    mip3[group.pixel] = float4(jimenez(sampled(mip2), (float2(group.pixel) + 0.5) * 2.0, ceil(frame.screen * 0.25)), 1.0);
}

[Pixels(over: mip4)]
void halve3(ItemInput i)
{
    mip4[group.pixel] = float4(jimenez(sampled(mip3), (float2(group.pixel) + 0.5) * 2.0, ceil(frame.screen * 0.125)), 1.0);
}

[Pixels(over: mip5)]
void halve4(ItemInput i)
{
    mip5[group.pixel] = float4(jimenez(sampled(mip4), (float2(group.pixel) + 0.5) * 2.0, ceil(frame.screen * 0.0625)), 1.0);
}

[Pixels(over: mip6)]
void halve5(ItemInput i)
{
    mip6[group.pixel] = float4(jimenez(sampled(mip5), (float2(group.pixel) + 0.5) * 2.0, ceil(frame.screen * 0.03125)), 1.0);
}

void graph()
{
    halve0();
    halve1();
    halve2();
    halve3();
    halve4();
    halve5();
}
