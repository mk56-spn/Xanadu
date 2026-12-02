// The frame: the sky's light over the G-buffer into HDR (the sun or moon, the sky's fill, the lamps, the haze), bloom,
// the tone, and the HUD.

Image<float4> hdr;
[Scale(0.25)] Image<float4> bloomNear;
[Scale(0.25)] Image<float4> bloomNearAcross;
[Scale(0.125)] Image<float4> bloomFar;
[Scale(0.125)] Image<float4> bloomFarAcross;
Image<float4> shown;

/// How strongly bright light blooms.
[Default(1)] uniform float bloom;

/// The way pixel `pixel` of a box `size` looks, in the world.
float3 lookingThrough(float2 pixel, float2 size, Eye eye)
{
    float2 uv = (pixel + 0.5) / size;
    float3 v = float3((uv.x - 0.5) * size.x / size.y, uv.y - 0.5, 0.5 / tan(0.6));
    return normalize(rotate3(rotate3(v, float3(-eye.pitch, 0, 0)), float3(0, eye.yaw, 0)));
}

/// The haze between the eye and a point `far` away along `way`: thicker low down, warm toward a low sun.
float3 hazed(float3 rgb, float3 way, float far, float3 world, Sky s)
{
    float alt = -world.y;
    float thick = s.fog.w * (1 + 2.5 * exp(-max(alt - 200, 0) / 700));
    float amount = 1 - exp(-far * thick);
    float3 haze = s.fog.rgb + s.horizon.rgb * s.ambient.w * pow(saturate(dot(way, s.sunWay.xyz)), 4) * 0.7;
    return lerp(rgb, haze, amount);
}

/// The spray thrown up where each fall lands: a soft ball of mist round its plunge pool, thickest in the middle,
/// stirred by the wind, worked out along the view ray (`way` from `from`, as far as `far`) without drawing anything.
float3 misted(float3 rgb, float3 from, float3 way, float far, Sky s)
{
    float3 lightCol = s.ambient.rgb * 1.6 + s.light.rgb * 0.5 * (0.6 + 0.4 * pow(saturate(dot(way, s.sunWay.xyz)), 3));
    for (uint k = 0; k < Falls; k++)
    {
        float x = FallAt[k] + 70;
        float radius = 110 + FallDrop[k] * 0.7;
        float3 centre = float3(x, -(waterAt(x) + radius * 0.35), riverZ(x));
        float3 to = centre - from;
        float along = dot(to, way);
        float3 closest = from + way * clamp(along, 0, far);
        float off = distance(closest, centre);
        if (off >= radius)
            continue;
        float chord = sqrt(radius * radius - off * off);
        float t0 = max(along - chord, 0), t1 = min(along + chord, far);
        if (t1 <= t0)
            continue;
        float core = 1 - off * off / (radius * radius);
        float stir = 0.6 + 0.6 * noise.fbm(float3(closest.xz / 70 - float2(time * 0.4, 0), closest.y / 60 + time * 0.3), 3);
        float amount = 1 - exp(-(t1 - t0) * core * core * stir * 0.0028);
        rgb = lerp(rgb, lightCol, saturate(amount) * 0.7);
    }
    return rgb;
}

/// Whether `p` is inside one of the houses, under its roof.
bool indoors(float3 p)
{
    float alt = -p.y;
    // Only the settlements have houses: most of the world is ruled out by four distances.
    bool near = false;
    for (uint k = Town; k <= Hamlet; k++)
        near = near || distance(p.xz, sites[k].at) < 1300;
    if (!near)
        return false;
    for (uint k = 0; k < plan.houses; k++)
    {
        House h = houses[k];
        float f = floorAlt(h);
        if (any(abs(p.xz - h.at) >= h.extent - WallThick + 1) || alt < f - 2)
            continue;
        // Under the roof's slopes, not on them.
        bool alongX = ridgeAlongX(h);
        float across = abs(alongX ? p.z - h.at.y : p.x - h.at.x) / (alongX ? h.extent.y : h.extent.x);
        if (alt < f + wallHeight(h) + ridgeRise(h) * (1 - across) - roofThickness(h) - 3)
            return true;
    }
    return false;
}

[Pixels]
void compose(ItemInput i, Canvas canvas)
{
    uint2 at = group.pixel;
    if (any(float2(at) >= canvas.size))
        return;
    float4 albedo = gAlbedo[at];
    float4 normal = gNormal[at];
    float4 world = gWorld[at];
    Sky s = sky;
    Eye eye = eyeOn(float2(1080));
    float3 way = lookingThrough(float2(at), canvas.size, eye);
    float3 lamp = lit[at].rgb;
    float aoVal = sampled(ao, (float2(at) + 0.5) * 0.5, ceil(canvas.size * 0.5)).r;
    float sunVis = (effectiveShadows() ? sunShadow[at] : 1.0) * sampled(landShadow, (float2(at) + 0.5) * 0.5, ceil(canvas.size * 0.5)).r;
    if (gbuffer == 1 || gbuffer == 2 || gbuffer >= 4)
    {
        float3 debug = gbuffer == 1 ? albedo.rgb : gbuffer == 2 ? normal.xyz * 0.5 + 0.5
            : gbuffer == 5 ? float3(aoVal) : gbuffer == 6 ? float3(sunVis) : lamp;
        hdr[at] = float4(debug, 1);
        return;
    }
    if (world.w < 0.5)
    {
        hdr[at] = float4(misted(skyToward(way, s), eye.position, way, 1e6, s), 1);
        return;
    }
    float3 n = normalize(normal.xyz);
    float3 surfaceColour = gbuffer == 3 ? float3(0.5) : albedo.rgb;
    float3 toEye = -way;
    bool water = albedo.a >= Water;
    float shininess = water ? 400 : max(albedo.a, 1);
    float up = saturate(-n.y * 0.5 + 0.5);

    float3 light = s.lightWay.xyz;
    float sunlit = saturate(dot(n, light)) * sunVis * cloudShade(world.xyz, s);
    // Indoors the sky only gets in through the door and windows.
    float sheltered = indoors(world.xyz) ? 0.22 : 1.0;
    float3 rgb = surfaceColour * s.ambient.rgb * lerp(0.55, 1.25, up) * aoVal * sheltered;
    rgb += surfaceColour * s.light.rgb * sunlit;
    rgb += s.light.rgb * lights.specular(n, light, toEye, shininess) * sunlit * (water ? 2.5 : 0.25);
    rgb += lamp * lerp(1.0, aoVal, 0.5);
    if (water)
    {
        // The sky in the water, more of it the flatter you look.
        float fresnel = 0.03 + 0.97 * pow(1 - saturate(dot(n, toEye)), 5);
        float3 mirrored = reflect(way, n);
        mirrored.y = min(mirrored.y, -0.02);
        rgb = lerp(rgb, skyToward(normalize(mirrored), s), fresnel * 0.9);
    }
    rgb += albedo.rgb * normal.w;
    float far = distance(world.xyz, eye.position);
    hdr[at] = float4(misted(hazed(rgb, way, far, world.xyz, s), eye.position, way, far, s), 1);
}

// ---- Bloom: the bright parts, a quarter and an eighth the size, blurred and added back --------------------------------

float3 overThreshold(float3 c)
{
    float bright = max(c.r, max(c.g, c.b));
    float knee = saturate((bright - 0.8) / 0.7);
    return c * knee * knee;
}

static const float Weights[5] = { 0.227, 0.195, 0.122, 0.054, 0.016 };

float4 blurred(Image<float4> image, float2 at, float2 size, float2 step)
{
    float4 sum = filtered(image, at, size) * Weights[0];
    for (int k = 1; k < 5; k++)
        sum += (filtered(image, at + step * k, size) + filtered(image, at - step * k, size)) * Weights[k];
    return sum;
}

[Pixels(over: bloomNear)]
void glowDown(ItemInput i, Canvas canvas)
{
    float2 at = (float2(group.pixel) + 0.5) * 4;
    float3 c = float3(0);
    for (int k = 0; k < 4; k++)
        c += overThreshold(filtered(hdr, at + float2((k & 1) != 0 ? 1 : -1, (k & 2) != 0 ? 1 : -1), canvas.size).rgb);
    bloomNear[group.pixel] = float4(c * 0.25, 1);
}

[Pixels(over: bloomNearAcross)]
void glowBlurX(ItemInput i, Canvas canvas) =>
    bloomNearAcross[group.pixel] = blurred(bloomNear, float2(group.pixel) + 0.5, ceil(canvas.size / 4), float2(1.3, 0));

[Pixels(over: bloomNear)]
void glowBlurY(ItemInput i, Canvas canvas) =>
    bloomNear[group.pixel] = blurred(bloomNearAcross, float2(group.pixel) + 0.5, ceil(canvas.size / 4), float2(0, 1.3));

[Pixels(over: bloomFar)]
void wideDown(ItemInput i, Canvas canvas) => bloomFar[group.pixel] = filtered(bloomNear, (float2(group.pixel) + 0.5) * 2, ceil(canvas.size / 4));

[Pixels(over: bloomFarAcross)]
void wideBlurX(ItemInput i, Canvas canvas) =>
    bloomFarAcross[group.pixel] = blurred(bloomFar, float2(group.pixel) + 0.5, ceil(canvas.size / 8), float2(1.6, 0));

[Pixels(over: bloomFar)]
void wideBlurY(ItemInput i, Canvas canvas) =>
    bloomFar[group.pixel] = blurred(bloomFarAcross, float2(group.pixel) + 0.5, ceil(canvas.size / 8), float2(0, 1.6));

// ---- Finishing: bloom, exposure for the hour, a filmic tone, a muted grade, vignette ------------------------------------

[Pixels]
void finish(ItemInput i, Canvas canvas)
{
    uint2 at = group.pixel;
    if (any(float2(at) >= canvas.size))
        return;
    float2 uv = (float2(at) + 0.5) / canvas.size;
    float3 rgb = hdr[at].rgb;
    bool debug = gbuffer == 1 || gbuffer == 2 || gbuffer >= 4;
    if (!debug)
    {
        float4 near = filtered(bloomNear, (float2(at) + 0.5) * 0.25, ceil(canvas.size * 0.25));
        float4 far = filtered(bloomFar, (float2(at) + 0.5) * 0.125, ceil(canvas.size * 0.125));
        rgb += (near.rgb * 0.35 + far.rgb * 0.4) * bloom;
        // The eye opens up at night.
        rgb *= 1 + sky.lightWay.w * 2.2;
        rgb = (rgb * (2.51 * rgb + 0.03)) / (rgb * (2.43 * rgb + 0.59) + 0.14);
        // A muted, slightly cool-shadowed grade.
        float grey = dot(rgb, float3(0.299, 0.587, 0.114));
        rgb = lerp(float3(grey), rgb, 0.86);
        rgb = rgb * float3(1.0, 0.99, 0.96) + float3(0.0, 0.004, 0.012) * (1 - grey);
    }
    float2 c = uv - 0.5;
    rgb *= 1 - 0.55 * dot(c, c);
    float edge = saturate(length(c) * 2.2);
    rgb = lerp(rgb, float3(0.6, 0.02, 0.02), player.hurt * 0.35 * edge);
    shown[at] = float4(saturate(rgb), 1);
}
