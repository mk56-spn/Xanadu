module render.hits;
use render.shapes;
use render.sky.sky;
use render.shadows.shadows;
use render.lights.clustered;

// The direct light at a point a ray found (for the probes and the reflections): the sun and every point light, each
// through the shadow slot as a point (light bounced on is soft enough), on a matt surface of `albedo`. Radiance leaving the point; add albedo / pi * irradiance
// from the ambient slot for the rest.

float3 hitDirect(float3 at, float3 n, float3 albedo, Shape* shapes, uint shapeCount, float4* patchPoints,
    LightPoint* lights, uint lightCount)
{
    float3 sun = skySunToward();
    float ns = saturate(dot(n, sun));
    float3 light = ns > 0.0 ? skySun() * ns * shadowSeen(shapes, shapeCount, patchPoints, at, n, sun, ShapesFar, 0.0, nullptr) : float3(0.0, 0.0, 0.0);
    for (uint i = 0u; i < min(lightCount, LightsMost); i++) {
        LightPoint l = lights[i];
        float3 d = l.at.xyz - at;
        float far = length(d);
        if (far >= l.at.w) continue;
        float3 to = d / far;
        float nl = saturate(dot(n, to));
        if (nl <= 0.0) continue;
        light += l.colour.rgb * lightFalloff(far, l.at.w) * nl * shadowSeen(shapes, shapeCount, patchPoints, at, n, to, far, 0.0, nullptr);
    }
    return albedo / 3.1415927 * light;
}
