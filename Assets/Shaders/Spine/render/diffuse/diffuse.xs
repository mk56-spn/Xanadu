module render.diffuse.diffuse;
use render.diffuse.probes;
use render.diffuse.hemisphere;

// Slot: the light falling on a point from all round (irradiance), before occlusion.

[Options("probes|hemisphere")] [Default(1)] uniform uint diffuseTechnique;

float3 diffuseAt(ProbeLight* probes, float3 eye, float3 at, float3 n)
{
    switch (diffuseTechnique) {
    case 1u: return diffuseHemisphere(n);
    default: return probesIrradiance(probes, eye, at, n);
    }
}
