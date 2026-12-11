module render.reflections.rays;
use render.lit;
use render.shapes;
use render.sky.sky;
use render.hits;
use render.diffuse.diffuse;
use render.diffuse.probes;
use render.lights.clustered;

// Reflections by rays: the mirror way off a point, asked of the shapes themselves. What it meets is lit as the probes
// light a hit (direct light plus what the probes hold there); past everything, the sky. Rough surfaces see a blur of
// the light round them instead, by roughness: the irradiance there, spread over the hemisphere.

float3 reflectRays(Lit s, uint self, Shape* shapes, uint shapeCount, float4* patchPoints, LightPoint* lights,
    uint lightCount, ProbeLight* probes, float3 eye)
{
    float3 d = reflect(-s.toEye, s.normal);
    float3 o = s.at + s.normal * 0.002 * max(1.0, length(s.at) * 0.01);
    ShapeHit hit = shapesNearest(shapes, shapeCount, patchPoints, o, d, ShapesFar);
    float3 mirror;
    if (hit.t < 0.0) {
        mirror = sky(d);
    } else {
        float3 hp = o + d * hit.t;
        float3 hn = dot(hit.normal, d) > 0.0 ? -hit.normal : hit.normal;
        float3 albedo = has<Finish>(hit.id) ? get<Finish>(hit.id).albedo.rgb : float3(0.5, 0.5, 0.5);
        float3 lifted = hp + hn * 0.01;
        mirror = hitDirect(lifted, hn, albedo, shapes, shapeCount, patchPoints, lights, lightCount)
            + albedo / 3.1415927 * diffuseAt(probes, eye, lifted, hn);
    }
    float3 blur = diffuseAt(probes, eye, s.at, d) / 3.1415927;
    return lerp(mirror, blur, saturate(s.roughness * s.roughness * 2.0));
}
