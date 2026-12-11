module render.ao.ao;
use render.shapes;
use render.ao.shapes;
use render.ao.ssao;

// Slot: how much of the light from all round reaches a point past what stands near it (1 all).

[Options("shapes|ssao")] [Default(1)] uniform uint aoTechnique;
/// How strongly occlusion darkens (0 off .. 1 fully).
[Default(1)] uniform float aoStrength;

/// How much sky shows at `at` (normal `n`, on entity `self`, its pixel at `screenUv`).
float aoAt(Shape* shapes, uint count, float4* patchPoints, float3 at, float3 n, uint self, float2 screenUv)
{
    float shown;
    switch (aoTechnique) {
    case 1u: shown = aoSsaoRead(screenUv); break;
    default: shown = aoShapes(shapes, count, patchPoints, at, n, self); break;
    }
    return lerp(1.0, shown, saturate(aoStrength));
}
