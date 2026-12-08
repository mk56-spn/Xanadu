module engine.screen_mips;

// Full 13-tap Jimenez Gaussian-like downsampler (Jimenez, COD:AW) on the 3-Doll Spine.
// Produces a 7-level mip pyramid on a pooled screen-sized Surface for frosted glass and bloom.

pool Surface screenMips[2] { format: rgba16f, size: screen, mips: 7, life: one_frame };

float3 jimenez13(float2 uv, float2 texel, float srcLod)
{
    float3 centre  = backdrop.sampleLod(uv, srcLod).rgb;
    float3 inner   = backdrop.sampleLod(uv + texel * float2(-1.0, -1.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2( 1.0, -1.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2(-1.0,  1.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2( 1.0,  1.0), srcLod).rgb;
    float3 edges   = backdrop.sampleLod(uv + texel * float2( 0.0, -2.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2(-2.0,  0.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2( 2.0,  0.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2( 0.0,  2.0), srcLod).rgb;
    float3 corners = backdrop.sampleLod(uv + texel * float2(-2.0, -2.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2( 2.0, -2.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2(-2.0,  2.0), srcLod).rgb
                   + backdrop.sampleLod(uv + texel * float2( 2.0,  2.0), srcLod).rgb;
    return centre * 0.125 + inner * 0.125 + edges * 0.0625 + corners * 0.03125;
}

system build_screen_mips
    repeat m < 6
    each pixel px in screenMips.mip[m + 1]
{
    float scale = exp2(float(m + 1u));
    float2 mipSize = max(floor(screenSize / scale), float2(1.0, 1.0));
    if (float(px.at.x) >= mipSize.x || float(px.at.y) >= mipSize.y)
        return;

    float2 uv = (float2(px.at) + 0.5) / mipSize;
    float2 srcTexel = 1.0 / max(mipSize * 2.0, float2(1.0, 1.0));
    float3 filtered = jimenez13(uv, srcTexel, float(m));
    storeSurface(screenMips.claim(), px.at, float4(filtered, 1.0));
}
