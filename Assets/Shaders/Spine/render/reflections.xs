module render.reflections;
using render.shading as shading;
using render.shapes as shapes;
using render.probes as probes;

// Reflections by rays: the mirror way off a point, asked of the shapes themselves. What it meets is lit as the probes
// light what their rays meet; past everything, the sky. Rough surfaces see a blur of the light round them instead, by
// roughness, and past the roughness where that is all they see no ray is cast.

/// What `s` sees the mirror way (radiance, before Fresnel), `eye` the camera's place.
public float3 reflectedLight(shading.LitPoint s, float3 eye)
{
    float3 d = reflect(-s.toEye, s.normal);
    float blurred = saturate(s.roughness * s.roughness * 2);
    float3 blur = probes.irradianceAt(eye, s.position, d) / 3.1415927;
    if (blurred >= 1) return blur;
    float3 mirror = probes.lightAlong(shapes.liftedFrom(s.position, s.normal), d, eye);
    return lerp(mirror, blur, blurred);
}
