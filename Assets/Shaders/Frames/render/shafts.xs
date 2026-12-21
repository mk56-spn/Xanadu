module render.shafts;
using engine.view as view;
using render.sky as sky;

// Sun shafts: a blur towards the sun's place on screen of where the sky shows, so open sky bleeds light outwards past
// whatever stands in front of it. Drawn at a quarter of the screen.

/// How strong the shafts are (0: none), and how far along the way to the sun each pixel looks (share of that way).
[Default(0.4)] uniform float shaftsStrength;
[Default(0.7)] uniform float shaftsReach;

const uint Steps = 64;

/// The shafts' light at `uv`. `shapes` is the surface the shapes are drawn in, x > 0 where one covers the sky. Nothing
/// when the sun is behind the eye.
public float3 sunShafts(view.View v, Entity shapes, float2 uv)
{
    float4 sun = float4(v.position + sky.sunToward() * 1000, 1);
    float w = dot(v.row3, sun);
    if (w <= 0) return float3(0, 0, 0);
    float2 sunUv = float2(dot(v.row0, sun) / w * 0.5 + 0.5, 0.5 - dot(v.row1, sun) / w * 0.5);
    float near = saturate(1 - length((sunUv - uv) * float2(16.0 / 9.0, 1)) * 0.8);
    if (near <= 0 || shaftsStrength <= 0) return float3(0, 0, 0);
    float2 step = (sunUv - uv) * shaftsReach / Steps;
    float sum = 0, weight = 1, total = 0;
    for (uint i = 0; i < Steps; i++) {
        float2 at = uv + step * i;
        bool open = all(at >= 0) && all(at <= 1) && sampleSurface(shapes, at).x <= 0;
        sum += open ? weight : 0;
        total += weight;
        weight *= 0.98;
    }
    return sky.sunLight() * shaftsStrength * (sum / total) * near * near;
}
