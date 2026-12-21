module render.shading;
using render.shapes;

// How a surface turns light into colour: GGX specular with the height-correlated Smith visibility and Schlick's Fresnel,
// Lambert diffuse; light from all round through Karis's fit of the split-sum lookup.

/// A point being lit: where it is, its normal (turned to the eye), the way to the eye, and its material.
public struct LitPoint {
    float3 position;
    float3 normal;
    float3 toEye;
    float3 albedo;
    float roughness;
    float metal;
};

public LitPoint litPoint(float3 position, float3 normal, float3 eye, Material m)
{
    LitPoint s;
    s.position = position;
    s.toEye = normalize(eye - position);
    s.normal = dot(normal, s.toEye) < 0 ? -normal : normal;
    s.albedo = m.colour;
    s.roughness = clamp(m.roughness, 0.03, 1.0);
    s.metal = saturate(m.metal);
    return s;
}

float3 specularColour(LitPoint s) { return lerp(float3(0.04, 0.04, 0.04), s.albedo, s.metal); }

/// What `light` (radiance) arriving from unit `toLight` sends to the eye.
public float3 shadeLight(LitPoint s, float3 toLight, float3 light)
{
    float nl = dot(s.normal, toLight);
    if (nl <= 0) return float3(0, 0, 0);
    float3 h = normalize(toLight + s.toEye);
    float nv = max(dot(s.normal, s.toEye), 1e-4), nh = saturate(dot(s.normal, h)), vh = saturate(dot(s.toEye, h));
    float a = s.roughness * s.roughness, a2 = a * a;
    float spread = nh * nh * (a2 - 1) + 1;
    float d = a2 / (3.1415927 * spread * spread);
    float gv = nl * sqrt(nv * nv * (1 - a2) + a2), gl = nv * sqrt(nl * nl * (1 - a2) + a2);
    float visible = 0.5 / max(gv + gl, 1e-6);
    float3 f = specularColour(s) + (1 - specularColour(s)) * pow(1 - vh, 5);
    float3 diffuse = (1 - f) * (1 - s.metal) * s.albedo / 3.1415927;
    return (diffuse + f * d * visible) * light * nl;
}

/// What light from all round sends to the eye: `irradiance` (diffuse) and `reflected` (radiance along the mirror way).
public float3 shadeAround(LitPoint s, float3 irradiance, float3 reflected)
{
    float nv = saturate(dot(s.normal, s.toEye));
    float4 c0 = float4(-1, -0.0275, -0.572, 0.022), c1 = float4(1, 0.0425, 1.04, -0.04);
    float4 r = s.roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * nv)) * r.x + r.y;
    float2 ab = float2(-1.04, 1.04) * a004 + r.zw;
    float3 spec = specularColour(s) * ab.x + ab.y;
    float3 diffuse = (1 - spec) * (1 - s.metal) * s.albedo / 3.1415927;
    return diffuse * irradiance + spec * reflected;
}
