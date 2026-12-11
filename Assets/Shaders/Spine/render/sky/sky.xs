module render.sky.sky;
use render.lit;
use render.sky.gradient;
use render.sky.scattering;

// Slot: the sky. What a ray that meets nothing sees, and the sun every slot lights by.

/// The sky's technique.
[Options("gradient|scattering")] [Default(1)] uniform uint skyTechnique;
/// The sun: round from +z (radians, turning towards +x), up from the horizon, its colour and strength.
[Default(0.6, 0.75)] uniform float2 sunAngles;
[Default(1.0, 0.95, 0.85)] uniform float3 sunColour;
[Default(3.0)] uniform float sunPower;
/// The sun's radius as seen from the ground (radians; the real one is 0.0047): how soft its shadows are.
[Default(0.03)] uniform float sunSize;

/// Towards the sun.
float3 skySunToward()
{
    float c = cos(sunAngles.y);
    return normalize(float3(c * sin(sunAngles.x), -sin(sunAngles.y), c * cos(sunAngles.x)));
}

/// The sun's radius as an angle, for the shadow slot.
float skySunSpread() { return sunSize; }

/// The sun's light where nothing blocks it.
float3 skySun() { return sunColour * sunPower; }

/// What is seen along `dir` past everything.
float3 sky(float3 dir)
{
    switch (skyTechnique) {
    case 1u: return skyScattering(dir, skySunToward(), skySun());
    default: return skyGradient(dir, skySunToward(), skySun());
    }
}
