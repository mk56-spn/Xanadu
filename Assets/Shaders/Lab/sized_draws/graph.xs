// Draws into a fixed 512 x 512 image and into half-size images in one stack:
// `fixedPass` draws a rotating geometric star into `stamp`, a fixed 512 x 512 image,
// `halfPass` draws a half-resolution two-image G-buffer (albedo and mask, scale 0.5) from one fragment,
// and `compose` samples both onto the full-size output side by side.
import xanadu;

image float4 stamp[512, 512];
image float4 halfAlbedo scale 0.5;
image float4 halfMask scale 0.5;
image float4 shown;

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

system fixedPass once writes stamp
{
    ItemVertex corner(uint k) { return item.corner(k); }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge stampShade(f) into stamp;
    }
}

system halfPass once writes halfAlbedo, halfMask
{
    ItemVertex corner(uint k) { return item.corner(k); }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        float2 p = f.uv * 2.0 - 1.0;
        float wave = 0.5 + 0.5 * sin(p.x * 10.0 + time * 2.0) * cos(p.y * 8.0 - time * 1.5);
        float3 col = lerp(float3(0.12, 0.28, 0.55), float3(0.25, 0.9, 0.65), wave);
        float circle = smoothstep(0.62, 0.58, length(p));
        merge float4(col, 1.0) into halfAlbedo;
        merge float4(circle, circle, circle, 1.0) into halfMask;
    }
}

system compose each pixel px in shown reads stamp, halfAlbedo, halfMask
{
    float2 halfSize = ceil(px.size * 0.5);
    float2 halfAt = (float2(px.at) + 0.5) * 0.5;
    if (px.uv.x < 0.5)
    {
        float2 uv = float2(px.uv.x * 2.0, px.uv.y);
        px.value = sampled(stamp, uv * 512.0, float2(512, 512));
    }
    else
    {
        float4 a = sampled(halfAlbedo, halfAt, halfSize);
        float4 m = sampled(halfMask, halfAt, halfSize);
        px.value = float4(lerp(a.rgb * 0.35, a.rgb, m.r), 1.0);
    }
}

present(shown);
