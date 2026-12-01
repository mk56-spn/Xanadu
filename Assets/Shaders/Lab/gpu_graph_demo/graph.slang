// GPU render graph showcase (Slices 4-6):
// - [Size(512, 512)] [Depth] Image<float> shadow: hardware depth-only [Draw]
// - [Size(16, 16, 8)] Image3D<float4> volume: 3D volume filled by [Pass]
// - [Draw] reading sampled(shadow, ...) + [Pixels] sampling volume + exit [Draw] reading sampleScreen
import xanadu;

[Size(512, 512)] [Depth] Image<float> shadow;
[Size(16, 16, 8)] Image3D<float4> volume;
Image<float4> lit;
Image<float4> shown;

[Pass(64, over: 2048)]
void fillVolume(uint idx)
{
    uint x = idx % 16;
    uint y = (idx / 16) % 16;
    uint z = idx / 256;
    float3 uvw = (float3(x, y, z) + 0.5) / float3(16.0, 16.0, 8.0);
    float3 c = 0.5 + 0.5 * cos(uvw * 6.2831 + float3(0.0, 2.1, 4.2) + time * 0.6);
    volume[uint3(x, y, z)] = float4(c, 1.0);
}

[Draw(32, 32)]
ItemVertex castShadow(ItemVertex v)
{
    float2 p = v.uv * 2.0 - 1.0;
    float wave = 0.5 + 0.5 * sin(length(p) * 8.0 - time * 2.0);
    v.depth = lerp(-200.0, 200.0, wave);
    return v;
}

float4 litShade(ItemInput i)
{
    float d = sampled(shadow, i.uv * 512.0, float2(512, 512)).r;
    float3 warm = float3(1.0, 0.72, 0.28);
    float3 cool = float3(0.12, 0.24, 0.48);
    return float4(lerp(warm, cool, saturate(d)), 1.0);
}

[Draw(shade: litShade)]
ItemVertex shadeLit(ItemVertex v) => v;

[Pixels]
void compose(ItemInput i)
{
    float4 s = lit[group.pixel];
    float4 vol = sampled(volume, float3(i.uv, 0.5 + 0.4 * sin(time)), 0.0);
    shown[group.pixel] = i.uv.x < 0.5 ? s : lerp(s, vol, 0.75);
}

float4 glassShade(ItemInput i)
{
    float2 p = i.uv * 2.0 - 1.0;
    float r = length(p);
    if (r > 0.32)
        discard;
    float2 offset = normalize(p + 1e-4) * (0.32 - r) * 0.06;
    float4 bg = sampleScreen(i.screenUv + offset);
    float rim = smoothstep(0.26, 0.32, r);
    return float4(bg.rgb * 1.15 + float3(0.4, 0.85, 1.0) * rim, 0.92);
}

[Draw(shade: glassShade, blend: mix)]
ItemVertex glassLens(ItemVertex v) => v;

void graph()
{
    fillVolume();
    castShadow(shadow);
    shadeLit(lit);
    compose();
    present(shown);
    glassLens(frame);
}
