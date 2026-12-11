module render.lights.lights;
use render.lit;
use render.shapes;
use render.shading.shading;
use render.shadows.shadows;
use render.lights.clustered;

// Slot: the point lights on a pixel. Clustered: the lights in the list of the cluster the pixel falls in.

[Options("clustered")] [Default(0)] uniform uint lightsTechnique;

/// The point lights' light on `s`, its pixel at `screenUv` and `ahead` of the eye: each through the shading slot and
/// the shadow slot.
float3 lightsOn(Lit s, float2 screenUv, float ahead, uint* counts, uint* indices, LightPoint* lights,
    Shape* shapes, uint shapeCount, float4* patchPoints)
{
    float3 light = float3(0.0, 0.0, 0.0);
    switch (lightsTechnique) {
    default:
        uint c = clusterAt(screenUv, ahead);
        for (uint k = 0u; k < counts[c]; k++) {
            LightPoint l = lights[indices[c * ClusterMostLights + k]];
            float3 d = l.at.xyz - s.at;
            float far = length(d);
            if (far >= l.at.w) continue;
            float3 to = d / far;
            if (dot(s.normal, to) <= 0.0) continue;
            float seen = shadowSeen(shapes, shapeCount, patchPoints, s.at, s.normal, to, far, atan(l.colour.w / far), nullptr);
            light += shadeLight(s, to, l.colour.rgb * lightFalloff(far, l.at.w)) * seen;
        }
        break;
    }
    return light;
}
