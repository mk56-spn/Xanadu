// Phase 4 proving ground: global Vulkan bindless descriptor set (set 4).
// Composes two procedural graph images (bindlessSampled / bindlessStorage) and
// two [Asset] textures via dynamic TextureHandle indexing with zero per-pass
// image or sampler bindings in the compose pass.
import xanadu;

[Asset("Assets/star.svg")] uniform TextureHandle starTex;
[Asset("Assets/Icons/play.svg")] uniform TextureHandle playTex;

Image<float4> stripes;
Image<float4> rings;
Image<float4> output;

[Pixels]
void makePatterns(ItemInput i)
{
    float s = 0.5 + 0.5 * sin((i.uv.x + i.uv.y) * 32.0 + time * 2.0);
    stripes[group.pixel] = float4(lerp(float3(0.15, 0.25, 0.55), float3(0.95, 0.65, 0.20), s), 1.0);

    float d = length(i.uv - 0.5) * 28.0 - time * 3.0;
    float r = 0.5 + 0.5 * cos(d);
    rings[group.pixel] = float4(lerp(float3(0.08, 0.35, 0.30), float3(0.40, 0.95, 0.70), r), 1.0);
}

[Pixels]
void composeBindless(ItemInput i)
{
    uint qx = i.uv.x >= 0.5 ? 1 : 0;
    uint qy = i.uv.y >= 0.5 ? 1 : 0;
    uint quad = qy * 2 + qx;
    float2 qUv = frac(i.uv * 2.0);

    TextureHandle picked;
    uint samp = SamplerLinearClamp;
    if (quad == 0)
        picked = bindlessSampled(stripes);
    else if (quad == 1)
        picked = bindlessSampled(rings);
    else if (quad == 2)
        picked = starTex;
    else
        picked = playTex;

    float4 tex = sampleBindlessLevel(picked, qUv, 0.0, samp);
    float3 bg = quad >= 2 ? float3(0.12, 0.14, 0.20) : float3(0.0);
    float3 col = quad >= 2 ? lerp(bg, tex.rgb, tex.a) : tex.rgb;
    storeBindless(bindlessStorage(output), group.pixel, float4(col, 1.0));
}

void graph()
{
    makePatterns();
    composeBindless();
    present(output);
}
