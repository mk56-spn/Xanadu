module render.fog;
using render.sky as sky;

// Height fog: air that thins exponentially going up, integrated in closed form along the ray from the eye. What it hides
// of the light behind it, it replaces with the fog's own colour, which brightens towards the sun.

/// How thick the fog is at the ground (per metre; 0: none), how fast it thins going up (per metre), its colour.
[Default(0.003)] uniform float fogDensity;
[Default(0.12)] uniform float fogFalloff;
[Default(0.55, 0.62, 0.72)] uniform float3 fogColour;

/// How far the sky is taken to be, for the fog in front of it (m).
public static const float FogSkyReach = 2000.0;

/// `light` from `at`, as it reaches the eye at `eye`.
public float3 fogged(float3 light, float3 eye, float3 at)
{
    float3 d = at - eye;
    float far = length(d);
    float height = dot(eye, sky.WorldUp), rise = dot(d, sky.WorldUp);
    float k = fogFalloff * rise;
    float along = abs(k) > 1e-4 ? (1 - exp(-k)) / k : 1;
    float through = exp(-fogDensity * far * exp(-fogFalloff * height) * along);
    float forward = pow(saturate(dot(d / max(far, 1e-6), sky.sunToward())), 8.0);
    return light * through + (fogColour + sky.sunLight() * forward * 0.15) * (1 - through);
}
