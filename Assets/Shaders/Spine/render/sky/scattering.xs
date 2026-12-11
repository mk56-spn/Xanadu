module render.sky.scattering;
use render.lit;

// The sky by scattering (Nishita's single-scattering model, which CryEngine 2's sky was built on): sunlight scattered
// towards the eye by the air (Rayleigh: blue, all round) and by haze (Mie: white, round the sun), summed over 12
// steps of the view ray through a 60 km shell of air over a planet, each step lit through 4 steps towards the sun.
// Below the horizon, the ground lit by the same sky. Radiance, linear.

static const float ScatterPlanet = 6360000.0;
static const float ScatterAir = 6420000.0;
static const float3 ScatterRayleigh = float3(5.8e-6, 13.5e-6, 33.1e-6);
static const float ScatterMie = 21e-6;

/// How bright the scattered sky is for a sun of strength 1, and the haze (Mie) against the air.
[Default(8)] uniform float scatterStrength;
[Default(1)] uniform float scatterHaze;

float2 scatterShell(float3 o, float3 d, float r)
{
    float b = dot(o, d), c = dot(o, o) - r * r, h = b * b - c;
    if (h < 0.0) return float2(-1.0, -1.0);
    h = sqrt(h);
    return float2(-b - h, -b + h);
}

float3 skyScattering(float3 dir, float3 toSun, float3 sun)
{
    float3 d = normalize(float3(dir.x, max(-dir.y, 0.002), dir.z));   // up is +y in here
    float3 s = float3(toSun.x, -toSun.y, toSun.z);
    float3 o = float3(0.0, ScatterPlanet + 2.0, 0.0);
    float far = scatterShell(o, d, ScatterAir).y;
    float step = far / 12.0;
    float mu = dot(d, s);
    float rayleighPhase = 3.0 / (16.0 * 3.1415927) * (1.0 + mu * mu);
    float g = 0.76;
    float miePhase = 3.0 / (8.0 * 3.1415927) * ((1.0 - g * g) * (1.0 + mu * mu)) / ((2.0 + g * g) * pow(1.0 + g * g - 2.0 * g * mu, 1.5));
    float3 rayleigh = float3(0.0, 0.0, 0.0), mie = rayleigh;
    float depthR = 0.0, depthM = 0.0;
    for (uint i = 0u; i < 12u; i++) {
        float3 p = o + d * (step * (float(i) + 0.5));
        float h = length(p) - ScatterPlanet;
        float hr = exp(-h / 8000.0) * step, hm = exp(-h / 1200.0) * step;
        depthR += hr;
        depthM += hm;
        float lightFar = scatterShell(p, s, ScatterAir).y;
        if (scatterShell(p, s, ScatterPlanet).x > 0.0) continue;   // the planet shades this step
        float ls = lightFar / 4.0, lr = 0.0, lm = 0.0;
        for (uint j = 0u; j < 4u; j++) {
            float lh = length(p + s * (ls * (float(j) + 0.5))) - ScatterPlanet;
            lr += exp(-lh / 8000.0) * ls;
            lm += exp(-lh / 1200.0) * ls;
        }
        float3 through = exp(-(ScatterRayleigh * (depthR + lr) + ScatterMie * scatterHaze * 1.1 * (depthM + lm)));
        rayleigh += through * hr;
        mie += through * hm;
    }
    float3 sky = (rayleigh * ScatterRayleigh * rayleighPhase + mie * ScatterMie * scatterHaze * miePhase) * sun * scatterStrength;
    float near = dot(dir, toSun);
    sky += sun * smoothstep(0.9995, 0.9998, near) * 40.0 * exp(-(ScatterRayleigh * depthR + ScatterMie * depthM) * 0.5);
    if (dot(dir, LitUp) < 0.0) {
        float3 ground = 0.3 / 3.1415927 * (sun * saturate(dot(toSun, LitUp)) + sky * 3.1415927 * 0.5);
        sky = lerp(sky, ground, saturate(-dot(dir, LitUp) * 20.0));
    }
    return sky;
}
