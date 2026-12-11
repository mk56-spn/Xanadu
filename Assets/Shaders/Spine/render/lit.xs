module render.lit;

// What every lighting slot shares: a surface's finish, and the point being lit.

/// How a surface takes light: its colour (linear), how rough (0 mirror .. 1 chalk) and how metal (0 .. 1).
public component Finish {
    float4 albedo;
    float roughness;
    float metal;
    float2 pad;
}

/// A point being lit: where, its normal (turned to the eye), the way to the eye, and its finish.
public struct Lit {
    float3 at;
    float3 normal;
    float3 toEye;
    float3 albedo;
    float roughness;
    float metal;
};

Lit litOf(float3 at, float3 normal, float3 toEye, Finish f)
{
    Lit s;
    s.at = at;
    s.normal = normal;
    s.toEye = toEye;
    s.albedo = f.albedo.rgb;
    s.roughness = clamp(f.roughness, 0.03, 1.0);
    s.metal = saturate(f.metal);
    return s;
}

/// Up, in xanadu.space (y down).
public static const float3 LitUp = float3(0.0, -1.0, 0.0);
