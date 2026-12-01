// [Draw] into [Size(512, 512)] and [Scale(0.5)] targets in one graph:
// `fixedPass` draws a rotating geometric star into a fixed 512×512 target,
// `halfPass` draws a half-resolution 2-target G-buffer ([Scale(0.5)] albedo + normal),
// and `compose` samples both onto the full-res output side-by-side.
import xanadu;

[Size(512, 512)] Image<float4> stamp;
[Scale(0.5)] Image<float4> halfAlbedo;
[Scale(0.5)] Image<float4> halfMask;
Image<float4> shown;

float4 stampShade(ItemInput i)
{
    float2 p = i.uv * 2.0 - 1.0;
    float a = atan2(p.y, p.x) + time * 0.8;
    float r = length(p);
    float star = 0.55 + 0.22 * cos(a * 6.0);
    float fill = smoothstep(star + 0.02, star - 0.02, r);
    float3 col = lerp(float3(0.08, 0.1, 0.18), float3(1.0, 0.72, 0.2), fill);
    float ring = smoothstep(0.03, 0.0, abs(r - 0.88));
    return float4(col + float3(0.3, 0.7, 1.0) * ring, 1.0);
}

[Draw(shade: stampShade)]
ItemVertex fixedPass(ItemVertex v) => v;

struct HalfOut
{
    float4 albedo;
    float4 mask;
};

HalfOut halfShade(ItemInput i)
{
    float2 p = i.uv * 2.0 - 1.0;
    float wave = 0.5 + 0.5 * sin(p.x * 10.0 + time * 2.0) * cos(p.y * 8.0 - time * 1.5);
    float3 col = lerp(float3(0.12, 0.28, 0.55), float3(0.25, 0.9, 0.65), wave);
    float circle = smoothstep(0.62, 0.58, length(p));
    return { float4(col, 1.0), float4(circle, circle, circle, 1.0) };
}

[Draw(shade: halfShade)]
ItemVertex halfPass(ItemVertex v) => v;

[Pixels]
void compose(ItemInput i, Canvas canvas)
{
    float2 halfSize = ceil(canvas.size * 0.5);
    float2 halfAt = (float2(group.pixel) + 0.5) * 0.5;
    if (i.uv.x < 0.5)
    {
        float2 uv = float2(i.uv.x * 2.0, i.uv.y);
        shown[group.pixel] = sampled(stamp, uv * 512.0, float2(512, 512));
    }
    else
    {
        float4 a = sampled(halfAlbedo, halfAt, halfSize);
        float4 m = sampled(halfMask, halfAt, halfSize);
        shown[group.pixel] = float4(lerp(a.rgb * 0.35, a.rgb, m.r), 1.0);
    }
}

void graph()
{
    fixedPass(stamp);
    halfPass(halfAlbedo, halfMask);
    compose();
    present(shown);
}
