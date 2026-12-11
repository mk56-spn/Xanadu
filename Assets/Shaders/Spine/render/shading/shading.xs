module render.shading.shading;
use render.lit;
use render.shading.ggx;
use render.shading.phong;

// Slot: how a surface turns light into colour.

[Options("ggx|phong")] [Default(1)] uniform uint shadingTechnique;

/// Light `light` arriving from `toLight` (unit), as seen from the eye.
float3 shadeLight(Lit s, float3 toLight, float3 light)
{
    switch (shadingTechnique) {
    case 1u: return phongLight(s, toLight, light);
    default: return ggxLight(s, toLight, light);
    }
}

/// Light from all round: diffuse `irradiance` and `reflected` radiance from the mirror way.
float3 shadeAround(Lit s, float3 irradiance, float3 reflected)
{
    switch (shadingTechnique) {
    case 1u: return phongAround(s, irradiance, reflected);
    default: return ggxAround(s, irradiance, reflected);
    }
}
