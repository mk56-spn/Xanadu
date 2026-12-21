module render.sky;

// The sky by scattering (Nishita's single-scattering model): sunlight scattered towards the eye by the air (Rayleigh:
// blue, all round) and by haze (Mie: white, round the sun), summed over 12 steps of the view ray through a shell of air
// over a planet, each step lit through 4 steps towards the sun. Below the horizon, ground lit by the same sky. The sky
// without the sun's disc is worked out once a frame into a table, which rays and pixels read. Radiance, linear.

/// The sun: round from +z (radians, turning towards +x), then up from the horizon.
[Default(0.6, 0.75)] uniform float2 sunAngles;
/// The sun's colour and strength.
[Default(1.0, 0.95, 0.85)] uniform float3 sunColour;
[Default(3)] uniform float sunPower;
/// The sun's radius as seen from the ground (radians; the real one is 0.0047): how soft its shadows are.
[Default(0.03)] public uniform float sunSize;
/// How bright the scattered sky is for a sun of strength 1, and the haze against the air.
[Default(8)] uniform float skyStrength;
[Default(1)] uniform float skyHaze;

/// Up, in xanadu.space (y down).
public static const float3 WorldUp = float3(0, -1, 0);

const uint SkyAcross = 128, SkyDown = 64;
const float Planet = 6360000, AirTop = 6420000;
static const float3 Rayleigh = float3(5.8e-6, 13.5e-6, 33.1e-6);
const float Mie = 21e-6;

[Scratch] singleton SkyTable { float4 colour[SkyAcross * SkyDown]; }

/// Towards the sun.
public float3 sunToward()
{
    float c = cos(sunAngles.y);
    return normalize(float3(c * sin(sunAngles.x), -sin(sunAngles.y), c * cos(sunAngles.x)));
}

/// The sun's light where nothing blocks it.
public float3 sunLight() { return sunColour * sunPower; }

/// After this, skyAlong shows the sky of this frame's sun.
public void FillSky() { FillSkyTable(); }

[Threads(SkyAcross * SkyDown)]
void FillSkyTable(uint i)
{
    float2 uv = (float2(i % SkyAcross, i / SkyAcross) + 0.5) / float2(SkyAcross, SkyDown);
    SkyTable.colour[i] = float4(scattered(skyDirection(uv)), 1);
}

/// The direction a table cell stands for: u goes round, v from straight down to straight up, more cells near the horizon.
float3 skyDirection(float2 uv)
{
    float up = uv.y * 2 - 1;
    float elevation = up * abs(up) * 1.5707963;
    float around = uv.x * 6.2831853;
    return float3(sin(around) * cos(elevation), -sin(elevation), cos(around) * cos(elevation));
}

/// The table read along unit `d`, smoothed between cells.
float3 tableAlong(float3 d)
{
    float elevation = asin(clamp(-d.y, -1.0, 1.0)) / 1.5707963;
    float2 uv = float2(frac(atan2(d.x, d.z) / 6.2831853 + 1), 0.5 + 0.5 * sign(elevation) * sqrt(abs(elevation)));
    float2 at = uv * float2(SkyAcross, SkyDown) - 0.5;
    int2 low = int2(floor(at));
    float2 f = at - float2(low);
    uint x0 = uint(low.x + int(SkyAcross)) % SkyAcross, x1 = (x0 + 1) % SkyAcross;
    uint y0 = uint(clamp(low.y, 0, int(SkyDown) - 1)), y1 = uint(clamp(low.y + 1, 0, int(SkyDown) - 1));
    float3 top = lerp(SkyTable.colour[y0 * SkyAcross + x0].rgb, SkyTable.colour[y0 * SkyAcross + x1].rgb, f.x);
    float3 bottom = lerp(SkyTable.colour[y1 * SkyAcross + x0].rgb, SkyTable.colour[y1 * SkyAcross + x1].rgb, f.x);
    return lerp(top, bottom, f.y);
}

/// What is seen along unit `d` past everything, the sun's disc included.
public float3 skyAlong(float3 d)
{
    float3 toSun = sunToward();
    float disc = smoothstep(0.9995, 0.9998, dot(d, toSun));
    return tableAlong(d) + sunLight() * disc * 40 * saturate(dot(toSun, WorldUp) * 8);
}

float2 shell(float3 o, float3 d, float r)
{
    float b = dot(o, d), c = dot(o, o) - r * r, h = b * b - c;
    if (h < 0) return float2(-1, -1);
    h = sqrt(h);
    return float2(-b - h, -b + h);
}

float3 scattered(float3 dir)
{
    float3 toSun = sunToward(), sun = sunLight();
    float3 d = normalize(float3(dir.x, max(-dir.y, 0.002), dir.z));   // up is +y from here
    float3 s = float3(toSun.x, -toSun.y, toSun.z);
    float3 o = float3(0, Planet + 2, 0);
    float far = shell(o, d, AirTop).y;
    float step = far / 12;
    float mu = dot(d, s);
    float rayleighPhase = 3.0 / (16 * 3.1415927) * (1 + mu * mu);
    float g = 0.76;
    float miePhase = 3.0 / (8 * 3.1415927) * ((1 - g * g) * (1 + mu * mu)) / ((2 + g * g) * pow(1 + g * g - 2 * g * mu, 1.5));
    float3 rayleigh = float3(0, 0, 0), mie = rayleigh;
    float depthR = 0, depthM = 0;
    for (uint i = 0; i < 12; i++) {
        float3 p = o + d * (step * (i + 0.5));
        float h = length(p) - Planet;
        float hr = exp(-h / 8000) * step, hm = exp(-h / 1200) * step;
        depthR += hr;
        depthM += hm;
        if (shell(p, s, Planet).x > 0) continue;   // the planet shades this step
        float ls = shell(p, s, AirTop).y / 4, lr = 0, lm = 0;
        for (uint j = 0; j < 4; j++) {
            float lh = length(p + s * (ls * (j + 0.5))) - Planet;
            lr += exp(-lh / 8000) * ls;
            lm += exp(-lh / 1200) * ls;
        }
        float3 through = exp(-(Rayleigh * (depthR + lr) + Mie * skyHaze * 1.1 * (depthM + lm)));
        rayleigh += through * hr;
        mie += through * hm;
    }
    float3 sky = (rayleigh * Rayleigh * rayleighPhase + mie * Mie * skyHaze * miePhase) * sun * skyStrength;
    if (dot(dir, WorldUp) < 0) {
        float3 ground = 0.3 / 3.1415927 * (sun * saturate(dot(toSun, WorldUp)) + sky * 3.1415927 * 0.5);
        sky = lerp(sky, ground, saturate(-dot(dir, WorldUp) * 20));
    }
    return sky;
}
