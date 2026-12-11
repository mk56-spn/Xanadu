module render.reflections.reflections;
use render.lit;
use render.shapes;
use render.diffuse.probes;
use render.lights.clustered;
use render.reflections.rays;
use render.reflections.cubemap;

// Slot: the light a point sees the mirror way (before Fresnel: the shading slot weighs it).

[Options("rays|cubemap")] [Default(1)] uniform uint reflectionTechnique;

float3 reflectedAt(Lit s, uint self, Shape* shapes, uint shapeCount, float4* patchPoints, LightPoint* lights,
    uint lightCount, ProbeLight* probes, float3 eye)
{
    switch (reflectionTechnique) {
    case 1u: return reflectCubemap(s);
    default: return reflectRays(s, self, shapes, shapeCount, patchPoints, lights, lightCount, probes, eye);
    }
}
