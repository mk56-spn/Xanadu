module render.shading.phong;
use render.lit;

// Phong shading, as CryEngine 2 lit its surfaces: a Lambert diffuse and a Phong lobe round the mirror way, its power
// from the roughness (energy kept by the (p + 2) / 2pi factor). The specular colour is the finish's (0.04 for
// non-metals) without Fresnel, as was usual then; light from around takes the same colour.

static const float PhongPi = 3.1415927;

float3 phongSpecular(Lit s) { return lerp(float3(0.04, 0.04, 0.04), s.albedo, s.metal); }

float phongPower(Lit s) { float r = s.roughness * s.roughness; return max(2.0 / max(r * r, 1e-4) - 2.0, 1.0); }

float3 phongLight(Lit s, float3 toLight, float3 light)
{
    float nl = dot(s.normal, toLight);
    if (nl <= 0.0) return float3(0.0, 0.0, 0.0);
    float p = phongPower(s);
    float3 mirror = reflect(-s.toEye, s.normal);
    float lobe = (p + 2.0) / (2.0 * PhongPi) * pow(saturate(dot(mirror, toLight)), p);
    return ((1.0 - s.metal) * s.albedo / PhongPi * nl + phongSpecular(s) * lobe * nl) * light;
}

float3 phongAround(Lit s, float3 irradiance, float3 reflected)
{
    return (1.0 - s.metal) * s.albedo / PhongPi * irradiance + phongSpecular(s) * reflected;
}
