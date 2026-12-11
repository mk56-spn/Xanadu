module render.fog.fog;
use render.sky.sky;
use render.fog.height;

// Slot: the air between the eye and what it sees.

[Options("none|height")] [Default(1)] uniform uint fogTechnique;

/// How far the sky is taken to be, for the fog in front of it (m).
public const float FogSkyReach = 2000.0;

/// `light` from `at`, as it reaches the eye at `eye`.
float3 fogged(float3 light, float3 eye, float3 at)
{
    switch (fogTechnique) {
    case 1u: return fogHeight(light, eye, at, skySunToward(), skySun());
    default: return light;
    }
}
