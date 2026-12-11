module render.sky.gradient;
use render.lit;

// The sky as a gradient: a deep zenith fading to a pale horizon, the ground's colour below it, and the sun's disc
// with a glow round it. Radiance, linear.

[Default(0.18, 0.32, 0.62)] uniform float3 skyZenith;
[Default(0.62, 0.72, 0.85)] uniform float3 skyHorizon;
[Default(0.20, 0.18, 0.16)] uniform float3 skyGround;

float3 skyGradient(float3 dir, float3 toSun, float3 sun)
{
    float up = dot(dir, LitUp);
    float3 c = up >= 0.0 ? lerp(skyHorizon, skyZenith, pow(saturate(up), 0.5)) : lerp(skyHorizon, skyGround, saturate(-up * 4.0));
    float near = dot(dir, toSun);
    c += sun * (smoothstep(0.9995, 0.9998, near) * 40.0 + pow(saturate(near), 64.0) * 0.08);
    return c;
}
