module render.fog.height;
use render.lit;

// Height fog, CryEngine 2's global fog: air whose thickness falls off exponentially with height, integrated in closed
// form along the ray from the eye; what it hides of the light behind it, it replaces with the fog's own colour, which
// brightens towards the sun (light scattered forward).

/// How thick the fog is at the ground (per m), how fast it thins going up (per m), its colour (radiance).
[Default(0.003)] uniform float fogDensity;
[Default(0.12)] uniform float fogFalloff;
[Default(0.55, 0.62, 0.72)] uniform float3 fogColour;

float3 fogHeight(float3 light, float3 eye, float3 at, float3 toSun, float3 sun)
{
    float3 d = at - eye;
    float far = length(d);
    float h0 = dot(eye, LitUp), dh = dot(d, LitUp);
    float k = fogFalloff * dh;
    float along = abs(k) > 1e-4 ? (1.0 - exp(-k)) / k : 1.0;
    float depth = fogDensity * far * exp(-fogFalloff * h0) * along;
    float through = exp(-depth);
    float forward = pow(saturate(dot(d / max(far, 1e-6), toSun)), 8.0);
    return light * through + (fogColour + sun * forward * 0.15) * (1.0 - through);
}
