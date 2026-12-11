module render.shading.ggx;
use render.lit;

// Metal/rough shading: GGX specular with the height-correlated Smith visibility and Schlick's Fresnel, Lambert
// diffuse; light from around (the ambient slots) through Karis's fit of the split-sum lookup.

static const float GgxPi = 3.1415927;

float3 ggxF0(Lit s) { return lerp(float3(0.04, 0.04, 0.04), s.albedo, s.metal); }

/// Light `light` (radiance) arriving from `toLight`.
float3 ggxLight(Lit s, float3 toLight, float3 light)
{
    float nl = dot(s.normal, toLight);
    if (nl <= 0.0) return float3(0.0, 0.0, 0.0);
    float3 h = normalize(toLight + s.toEye);
    float nv = max(dot(s.normal, s.toEye), 1e-4), nh = saturate(dot(s.normal, h)), vh = saturate(dot(s.toEye, h));
    float a = s.roughness * s.roughness, a2 = a * a;
    float dd = nh * nh * (a2 - 1.0) + 1.0;
    float d = a2 / (GgxPi * dd * dd);
    float gv = nl * sqrt(nv * nv * (1.0 - a2) + a2), gl = nv * sqrt(nl * nl * (1.0 - a2) + a2);
    float vis = 0.5 / max(gv + gl, 1e-6);
    float3 f = ggxF0(s) + (1.0 - ggxF0(s)) * pow(1.0 - vh, 5.0);
    float3 diffuse = (1.0 - f) * (1.0 - s.metal) * s.albedo / GgxPi;
    return (diffuse + f * d * vis) * light * nl;
}

/// Light from all round: `irradiance` (diffuse, already occluded) and `reflected` (radiance along the mirror way).
float3 ggxAround(Lit s, float3 irradiance, float3 reflected)
{
    float nv = saturate(dot(s.normal, s.toEye));
    float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022), c1 = float4(1.0, 0.0425, 1.04, -0.04);
    float4 r = s.roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * nv)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    float3 spec = ggxF0(s) * ab.x + ab.y;
    float3 diffuse = (1.0 - spec) * (1.0 - s.metal) * s.albedo / GgxPi;
    return diffuse * irradiance + spec * reflected;
}
