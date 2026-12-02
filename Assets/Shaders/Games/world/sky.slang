// The day: the hour turns the sun over the world and the moon after it. One thread a frame (`weather`) works out what
// the hour makes of the air (the sky's colours, the light and the way it comes from, the fill from the sky, the haze)
// into `sky`, and everything that lights or fogs reads it from there. The sky itself is drawn wherever nothing was:
// its gradient, the sun's disc and halo, moving clouds lit from the sun's side, and at night the moon and the stars.

/// The hour the world starts at (0..24).
[Default(21.8)] uniform float startHour;
/// Seconds a whole day takes. T fast-forwards.
[Default(720)] uniform float dayLength;
/// How much of the sky the clouds cover (0..1).
[Default(0.5)] uniform float clouds;

struct Sky
{
    float4 sunWay;          // toward the sun (y down), w = the hour
    float4 lightWay;        // toward whichever lights the world, sun or moon, w = how much night it is (0..1)
    float4 light;           // its light, w = the sun's height (-1..1)
    float4 zenith;
    float4 horizon;
    float4 ambient;         // the sky's fill, w = how warm the low sun is (0..1)
    float4 fog;             // w = how thick, per unit
    float4 moonWay;
};

Stored<Sky> sky;

/// The hour now: the start, the clock turned on by T, and the time gone by.
float hourNow() => frac((startHour + player.clock) / 24 + time / max(dayLength, 1)) * 24;

[Pass(1, groups: 1)]
void weather(uint i)
{
    Sky s;
    float hour = hourNow();
    float turn = (hour - 6) / 24 * TAU;
    float3 sun = normalize(float3(cos(turn), -sin(turn) * 0.86, 0.36));
    float3 moon = normalize(float3(-cos(turn) * 0.9, sin(turn) * 0.8, -0.3));
    float up = -sun.y;
    float day = smoothstep(-0.14, 0.16, up);
    float low = smoothstep(-0.12, 0.02, up) * (1 - smoothstep(0.04, 0.42, up));
    float night = 1 - smoothstep(-0.2, 0.02, up);

    float3 dayZenith = float3(0.15, 0.27, 0.50), dayHorizon = float3(0.56, 0.62, 0.67);
    float3 lowZenith = float3(0.17, 0.19, 0.33), lowHorizon = float3(0.92, 0.50, 0.27);
    float3 nightZenith = float3(0.004, 0.007, 0.02), nightHorizon = float3(0.022, 0.03, 0.055);
    float3 zenith = lerp(lerp(nightZenith, dayZenith, day), lowZenith, low * 0.75);
    float3 horizon = lerp(lerp(nightHorizon, dayHorizon, day), lowHorizon, low);

    float3 sunLight = lerp(float3(1.45, 0.62, 0.28), float3(1.75, 1.6, 1.38), smoothstep(0.02, 0.45, up)) * smoothstep(-0.05, 0.08, up);
    float3 moonLight = float3(0.16, 0.2, 0.3) * smoothstep(-0.04, -0.2, up) * smoothstep(-0.05, 0.2, -moon.y);
    bool sunUp = up > -0.05;
    s.sunWay = float4(sun, hour);
    s.moonWay = float4(moon, 0);
    s.lightWay = float4(sunUp ? sun : moon, night);
    s.light = float4(sunUp ? sunLight : moonLight, up);
    s.zenith = float4(zenith, 0);
    s.horizon = float4(horizon, 0);
    float3 fill = lerp(float3(0.016, 0.022, 0.042), float3(0.2, 0.235, 0.29), day);
    s.ambient = float4(lerp(fill, float3(0.2, 0.15, 0.14), low * 0.6), low);
    // A haze over everything, thicker in the morning hours.
    float morning = smoothstep(4.5, 6.5, hour) * (1 - smoothstep(8, 10.5, hour));
    s.fog = float4(lerp(horizon, zenith, 0.15) * (1 - night * 0.3), 0.000085 + 0.00012 * morning);
    sky = s;
}

/// How much cloud covers the deck 5200 above the eye at `at` (world x, z): drifting with the wind. `body` is how thick.
float cloudCover(float2 at, uint detail, out float body)
{
    at += float2(time * 22, time * 9);
    body = noise.fbm(at / 3600, detail, 0.52);
    float wisp = noise.fbm(at / 900 + 3.3, 3);
    return smoothstep(0.66 - clouds * 0.36, 0.86 - clouds * 0.3, body * 0.85 + wisp * 0.22);
}

/// How much of the sun (or moon) the clouds let down to `p`: their shadows sweeping over the land.
float cloudShade(float3 p, Sky s)
{
    float3 way = s.lightWay.xyz;
    if (way.y > -0.04)
        return 1;
    float deck = -eyeOn(float2(1)).position.y + 5200;
    float2 at = p.xz + way.xz * ((deck + p.y) / -way.y);
    float body;
    float cover = cloudCover(at, 4, body);
    return 1 - cover * (0.55 + 0.25 * smoothstep(0.5, 0.95, body));
}

/// Clouds that way: how much (0..1) and their colour, lit from the sun's side, from under at sundown.
float4 cloudsToward(float3 way, Sky s)
{
    if (way.y > -0.015)
        return float4(0);
    float reach = 5200 / -way.y;
    float2 at = eyeOn(float2(1)).position.xz + way.xz * reach;
    float body;
    float cover = cloudCover(at, 5, body);
    float fade = smoothstep(0.015, 0.16, -way.y);
    float thick = smoothstep(0.5, 0.95, body);
    float3 sunSide = s.light.rgb * (0.55 + 0.45 * pow(saturate(dot(way, s.sunWay.xyz) * 0.5 + 0.5), 3));
    float3 shade = s.ambient.rgb * 2.2 + s.horizon.rgb * 0.25;
    float3 colour = lerp(shade + sunSide * 0.5, shade * 0.75 + s.horizon.rgb * s.ambient.w * 0.6, thick * 0.7);
    return float4(colour, cover * fade);
}

/// The sky that way: a blend from horizon to zenith, the sun's disc and halo, the clouds, the moon and the stars.
float3 skyToward(float3 way, Sky s)
{
    float up = saturate(-way.y);
    float3 c = lerp(s.horizon.rgb, s.zenith.rgb, pow(up, 0.5));
    float night = s.lightWay.w;
    float3 sun = s.sunWay.xyz;
    float facing = saturate(dot(way, sun));
    float sunUp = smoothstep(-0.08, 0.02, -sun.y);
    // A warm band low over the horizon toward the sun at sundown.
    c += s.horizon.rgb * s.ambient.w * pow(facing, 6) * 0.8 * (1 - up);
    c += s.light.rgb * (pow(facing, 18) * 0.35 + pow(facing, 300) * 1.2) * sunUp;

    // The stars, twinkling, a faint band of the galaxy across them.
    if (night > 0.01)
    {
        float2 cell = floor(float2(atan2(way.z, way.x) * 260, way.y * 300));
        float bright = random(cell);
        float star = step(0.9965, bright) * (0.5 + 0.5 * sin(time * (2 + bright * 3) + bright * 40));
        float band = smoothstep(0.75, 0.0, abs(dot(way, normalize(float3(0.3, 0.5, 0.8))))) * noise.fbm(way.xz * 7 + way.y * 3, 4);
        c += (float3(star) * (0.6 + bright) + float3(0.05, 0.055, 0.08) * band) * night * up;
    }
    // The moon: a disc with its seas, and a soft glow round it.
    float3 moon = s.moonWay.xyz;
    float onMoon = dot(way, moon);
    float disc = smoothstep(0.99955, 0.9997, onMoon);
    float seas = noise.fbm(way.xy * 900 + way.z * 300, 3);
    c += float3(0.75, 0.78, 0.86) * disc * (0.7 + 0.3 * seas) * (0.3 + 0.7 * night) * smoothstep(-0.02, 0.06, -moon.y);
    c += float3(0.08, 0.1, 0.16) * pow(saturate(onMoon), 60) * night;

    float4 cloud = cloudsToward(way, s);
    c = lerp(c, cloud.rgb, cloud.a * (1 - disc * 0.5));
    return c;
}
