module render.forward;
use engine.view;
use engine.mesh;
use render.lit;
use render.shapes;
use render.sky.sky;
use render.shading.shading;
use render.shadows.shadows;
use render.lights.lights;
use render.lights.clustered;
use render.ao.ao;
use render.diffuse.diffuse;
use render.diffuse.probes;
use render.reflections.reflections;
use render.fog.fog;

// The one forward look: every shape that wears a Finish, lit in one pass. The point and normal are the shape's own at
// the pixel's (u, v) (meshPointAt), never the triangle's. Then each slot in turn: the sun through the shadow slot,
// the point lights of the pixel's cluster, light from all round (diffuse slot, times the AO slot) and the mirror way
// (reflection slot), all through the shading slot; then the fog slot, for the air between it and the eye.

[Opaque]
system forward_look
    each fragment px of entity e (in Finish f, in Transform t)
{
    MeshPoint p = meshPointAt(e.id, px.uv);
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);
    float3 toEye = normalize(v.eye.xyz - p.at);
    float3 n = dot(p.normal, toEye) < 0.0 ? -p.normal : p.normal;
    Lit s = litOf(p.at, n, toEye, f);

    uint shapeCount = min(shapes_clear.count[0], ShapesMost);
    uint lightCount = min(lights_clear.count[0], LightsMost);
    float3 sun = skySunToward();
    float3 light = shadeLight(s, sun, skySun())
        * shadowSeen(shapes_clear.shapes, shapeCount, shapes_clear.patchPoints, s.at, n, sun, ShapesFar,
            skySunSpread(), view_find.drawing);

    float ahead = dot(v.row3, float4(p.at, 1.0));
    light += lightsOn(s, px.screenUv, ahead, lights_bin.counts, lights_bin.indices, lights_clear.lights,
        shapes_clear.shapes, shapeCount, shapes_clear.patchPoints);

    float shown = aoAt(shapes_clear.shapes, shapeCount, shapes_clear.patchPoints, s.at, n, e.id, px.screenUv);
    float3 irradiance = diffuseAt(probes_update.probes, v.eye.xyz, s.at, n) * shown;
    float3 reflected = reflectedAt(s, e.id, shapes_clear.shapes, shapeCount, shapes_clear.patchPoints,
        lights_clear.lights, lightCount, probes_update.probes, v.eye.xyz) * shown;
    light += shadeAround(s, irradiance, reflected);
    merge float4(fogged(light, v.eye.xyz, s.at), 1.0) into e.target;
}
