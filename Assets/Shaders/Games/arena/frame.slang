// The frame: each biome's air (sky, sun, fog, ambient) over the lit G-buffer into HDR, bloom, heat haze, the tone,
// and the HUD.

struct Air
{
    float3 zenith;          // the sky straight up
    float3 horizon;         // and at the horizon
    float3 fog;
    float density;          // fog per unit of distance
    float3 ambient;
    float3 sunWay;          // toward the sun or moon (y down)
    float3 sun;             // its light; 0 indoors
};

Air airOf(uint bi)
{
    Air a;
    a.zenith = float3(0);
    a.horizon = float3(0);
    a.fog = float3(0);
    a.density = 0;
    a.ambient = float3(0.022);
    a.sunWay = normalize(float3(-0.45, -0.78, 0.42));
    a.sun = float3(0.45, 0.50, 0.68);
    switch (bi)
    {
        case Snow:
            // A clear, cold night under the moon.
            a.zenith = float3(0.01, 0.015, 0.04);
            a.horizon = float3(0.1, 0.13, 0.2);
            a.fog = float3(0.09, 0.11, 0.16);
            a.density = 0.0010;
            a.ambient = float3(0.04, 0.05, 0.075);
            a.sunWay = normalize(float3(0.42, -0.68, -0.55));
            a.sun = float3(0.44, 0.54, 0.78);
            break;
        case Desert:
            // Sundown: a strong angled sun casting long crisp stencil shadows over the battlements.
            a.zenith = float3(0.06, 0.08, 0.22);
            a.horizon = float3(0.95, 0.45, 0.2);
            a.fog = float3(0.50, 0.29, 0.16);
            a.density = 0.00065;
            a.ambient = float3(0.045, 0.032, 0.028);
            a.sunWay = normalize(float3(-0.72, -0.52, 0.42));
            a.sun = float3(1.55, 0.76, 0.34);
            break;
        case Lava:
            a.fog = float3(0.20, 0.035, 0.014);
            a.density = 0.0012;
            a.ambient = float3(0.03, 0.010, 0.007);
            a.sunWay = normalize(float3(-0.52, -0.72, 0.45));
            a.sun = float3(0.62, 0.22, 0.08);
            break;
        case Meadow:
            // A golden evening.
            a.zenith = float3(0.12, 0.25, 0.55);
            a.horizon = float3(0.85, 0.68, 0.45);
            a.fog = float3(0.46, 0.48, 0.46);
            a.density = 0.00055;
            a.ambient = float3(0.055, 0.065, 0.055);
            a.sunWay = normalize(float3(0.55, -0.58, -0.58));
            a.sun = float3(1.35, 1.05, 0.70);
            break;
        case City:
            // Grimy polluted industrial overcast city: dirty amber-grey smog, heavy sodium-vapour haze, ZERO neon.
            a.zenith = float3(0.055, 0.055, 0.05);
            a.horizon = float3(0.28, 0.22, 0.14);
            a.fog = float3(0.18, 0.15, 0.11);
            a.density = 0.00072;
            a.ambient = float3(0.045, 0.042, 0.036);
            a.sunWay = normalize(float3(-0.62, -0.58, 0.52));
            a.sun = float3(0.95, 0.72, 0.44);
            break;
        case Sewer:
            // Dank underground brick & concrete sewer: sickly olive-green toxic mist, harsh overhead grate light.
            a.fog = float3(0.055, 0.085, 0.042);
            a.density = 0.00105;
            a.ambient = float3(0.022, 0.034, 0.018);
            a.sunWay = normalize(float3(-0.42, -0.82, 0.38));
            a.sun = float3(0.45, 0.62, 0.28);
            break;
    }
    return a;
}

/// The sky that way: a blend from horizon to zenith, the sun or moon, and stars over the snow.
float3 skyToward(float3 way, Air a, uint bi)
{
    float up = saturate(-way.y);
    float3 c = lerp(a.horizon, a.zenith, pow(up, 0.55));
    float facing = saturate(dot(way, a.sunWay));
    c += a.sun * (smoothstep(0.9985, 0.9992, facing) * 8 + pow(facing, 24) * 0.6);
    if (bi == Snow)
    {
        float2 cell = floor(float2(atan2(way.z, way.x), way.y) * 220);
        float star = step(0.997, random(cell)) * up * (0.6 + 0.4 * sin(time * 3 + random(cell + 1) * 20));
        c += float3(star);
    }
    return c;
}

// ---- Composing: the air over the lit G-buffer, into HDR ---------------------------------------------------------------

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

[Pixels]
void compose(ItemInput i, Canvas canvas)
{
    uint2 at = group.pixel;
    if (any(float2(at) >= canvas.size))
        return;
    float4 albedo = gAlbedo[at];
    float4 normal = gNormal[at];
    float4 world = gWorld[at];
    float3 light = lit[at].rgb;
    float aoVal = sampled(ao, (float2(at) + 0.5) * 0.5, ceil(canvas.size * 0.5)).r;
    float sunVis = effectiveShadows() ? sunShadow[at] : 1.0;
    if (gbuffer == 1 || gbuffer == 2 || gbuffer == 4 || gbuffer == 5 || gbuffer == 6)
    {
        float3 debug = gbuffer == 1 ? albedo.rgb
            : gbuffer == 2 ? normal.xyz * 0.5 + 0.5
            : gbuffer == 5 ? float3(aoVal)
            : gbuffer == 6 ? float3(sunVis)
            : colours.oklch(0.25 + light.r * 2.5, 0.15, 0.7 - light.r * 4).rgb;
        hdr[at] = float4(debug, 1);
        return;
    }

    uint bi = biomeNow();
    Air a = airOf(bi);
    Eye eye = eyeOn(float2(1080));
    float3 rgb = light * lerp(0.45, 1.0, aoVal);
    if (world.w > 0.5)
    {
        float3 n = normal.xyz;
        float up = saturate(-n.y * 0.5 + 0.5);
        float3 surfaceColour = gbuffer == 3 ? float3(0.5) : albedo.rgb;
        rgb += surfaceColour * a.ambient * lerp(0.6, 1.4, up) * aoVal * (gbuffer == 3 ? 0 : 1);
        rgb += surfaceColour * a.sun * saturate(dot(n, a.sunWay)) * sunVis;
        if (bi == Lava)
        {
            // The lake lights everything over it from below: strongest close to it and on what faces down at it.
            float above = max(LavaLevel - world.y, 0);
            float reach = 1 / (1 + above * above / (180 * 180));
            float facing = 0.3 + 0.7 * saturate(n.y);
            float3 under = float3(1.0, 0.32, 0.06) * 1.3 * lavaWarmth(world.xz) * (1 + 0.3 * beats.pulse(1, 0.45) * effectiveBeatLights());
            rgb += surfaceColour * under * reach * facing * lerp(0.35, 1.0, aoVal);
        }
        if (bi == Sewer)
        {
            // Sickly green-yellow bounce off the toxic sewage canal below.
            float above = max(LavaLevel - world.y, 0);
            float reach = 1 / (1 + above * above / (160 * 160));
            float facing = 0.35 + 0.65 * saturate(n.y);
            float3 under = float3(0.28, 0.55, 0.12) * 0.85 * lavaWarmth(world.xz);
            rgb += surfaceColour * under * reach * facing * lerp(0.35, 1.0, aoVal);
        }
        rgb += albedo.rgb * normal.w;
        float far = distance(world.xyz, eye.position);
        // Smoke & fumes hang thickest over lava, sewer sludge, and grimy city street grates!
        float density = a.density * (bi == Lava ? 1 + 2.2 * exp(world.y / 95) : bi == Sewer ? 1 + 1.8 * exp(world.y / 110) : bi == City ? 1 + 1.2 * exp(world.y / 120) : 1);
        float fogAmt = 1 - exp(-far * density);
        float3 fogCol = a.fog;
        if (bi == City || bi == Sewer)
        {
            // Drifting rising industrial steam / exhaust fumes & toxic sewer vapour plumes.
            float3 fq = world.xyz / float3(220, 140, 220) + float3(time * 0.04, time * 0.16, -time * 0.03);
            float fume = noise.fbm(fq, 3) * exp(world.y / 210.0) * saturate(far / 320.0);
            float3 fumeCol = bi == Sewer ? float3(0.14, 0.24, 0.07) : float3(0.30, 0.25, 0.19);
            rgb = lerp(rgb, fumeCol, saturate(fume * 0.65));
        }
        rgb = lerp(rgb, fogCol, fogAmt);
    }
    else
        rgb = skyToward(lookingThrough(float2(at), canvas.size, eye), a, bi);
    hdr[at] = float4(rgb, 1);
}

// ---- Bloom: the bright parts, a quarter and an eighth the size, blurred and added back --------------------------------

float3 overThreshold(float3 c)
{
    float bright = max(c.r, max(c.g, c.b));
    float knee = saturate((bright - 0.7) / 0.6);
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
    // Four bilinear taps cover the 4 x 4 pixels this one stands for.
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

// ---- Finishing: heat haze, bloom, tone, vignette ---------------------------------------------------------------------

[Pixels]
void finish(ItemInput i, Canvas canvas)
{
    uint2 at = group.pixel;
    if (any(float2(at) >= canvas.size))
        return;
    float2 uv = (float2(at) + 0.5) / canvas.size;
    uint bi = biomeNow();
    float2 from = float2(at) + 0.5;
    // Hot air shimmers: rising ripples, stronger the further you look through it.
    float haze = bi == Lava ? 3.5 : bi == Desert ? 1.5 : bi == Sewer ? 1.8 : bi == City ? 0.9 : 0;
    if (haze > 0 && gbuffer == 0)
    {
        float4 world = gWorld[at];
        float far = world.w > 0.5 ? distance(world.xyz, eyeOn(float2(1080)).position) : 900;
        float3 q = float3(uv * float2(26, 14) + float2(0, time * 1.8), time * 0.6);
        float2 wobble = float2(noise.value(q), noise.value(q + 13.7)) - 0.5;
        from += wobble * haze * 2 * saturate(far / 500) * canvas.size.y / 1080;
    }
    float3 rgb = filtered(hdr, from, canvas.size).rgb;
    if (gbuffer == 0)
    {
        float4 near = filtered(bloomNear, from * 0.25, ceil(canvas.size * 0.25));
        float4 far = filtered(bloomFar, from * 0.125, ceil(canvas.size * 0.125));
        rgb += (near.rgb * 0.4 + far.rgb * 0.45) * bloom;
    }
    if (gbuffer != 1 && gbuffer != 2 && gbuffer != 4 && gbuffer != 5 && gbuffer != 6)
        rgb = (rgb * (2.51 * rgb + 0.03)) / (rgb * (2.43 * rgb + 0.59) + 0.14);
    float2 c = uv - 0.5;
    rgb *= 1 - 0.5 * dot(c, c);
    float edge = saturate(length(c) * 2.2);
    rgb = lerp(rgb, float3(0.6, 0.02, 0.02), player.hurt * 0.35 * edge);
    rgb = lerp(rgb, float3(1.0, 0.4, 0.05), player.burning * 0.3 * edge);
    shown[at] = float4(saturate(rgb), 1);
}

// ---- The HUD --------------------------------------------------------------------------------------------------------

static const uint Crosshair = 0, Stats = 1, Badge = 2, Hint = 3, Pip = 4;

float2 hudSize(uint part) => float2[5](float2(40), float2(460, 64), float2(560, 52), float2(620, 52), float2(64))[part];

[Draw(shade: hudLook, blend: mix, copies: 5)]
ItemVertex hud(ItemVertex v)
{
    float s = v.rest.size.y / 1080;
    float2 size = hudSize(copy);
    float2 anchor = float2[5](float2(0), float2(-0.5, 0.5), float2(-0.5, -0.5), float2(0), float2(0.5, 0.5))[copy];
    float2 from = float2[5](float2(0), float2(28 + 230, -28 - 32), float2(28 + 280, 28 + 26), float2(0, 90), float2(-28 - 32, -28 - 32))[copy];
    float2 middle = v.rest.position + anchor * v.rest.size + from * s;
    v.local = (v.uv - 0.5) * size;
    v.position = middle + v.local * s;
    v.depth = -2000;
    return v;
}

Text biomeName(uint bi) => bi == Snow ? text("SNOW") : bi == Desert ? text("DESERT") : bi == Lava ? text("LAVA")
    : bi == Meadow ? text("MEADOW") : bi == City ? text("CITY") : bi == Sewer ? text("SEWER") : text("HALL");

float4 hudLook(ItemInput i)
{
    float2 p = i.local;
    colour c = colours.transparent;
    if (copy == Crosshair)
    {
        float cross = max(Box(float2(16, 2), 1).filled(p, 1), Box(float2(2, 16), 1).filled(p, 1));
        float gap = Circle(4 + 3 * beats.pulse()).filled(p, 1);
        c.paint(cross * (1 - gap), colour(1, 1, 1, 0.85));
        return c;
    }
    if (copy == Pip)
    {
        // The beat: a ring that swells on each one, solid on the bar's first.
        float bar = uint(beats.index()) % 4 == 0 ? 1 : 0.55;
        float r = 14 + 12 * beats.pulse(1, 0.35);
        c.paint(Circle(r).filled(p, 1), colours.gold.withAlpha(bar * (0.35 + 0.6 * beats.pulse(1, 0.35))));
        c.paint(Circle(26).stroked(p, 2, 1), colours.white.withAlpha(0.4));
        return c;
    }
    if (copy == Hint && (cursor.captured || isMenuOpen()))
        return c;
    float2 size = hudSize(copy);
    let pill = Box(size, 12).measured(p);
    c.paint(pill.filled(1.2), colour(0.04, 0.05, 0.08, 0.72));
    if (copy == Stats)
    {
        Player pl = player;
        Text health = text("HEALTH ").appended(uint(max(pl.health, 0)));
        c.paint(Label(health, 24).moved(float2(-140, 0)).filled(p), pl.health < 30 ? colours.coral : colours.white);
        c.paint(Label(text("FRAGS ").appended(pl.frags), 24).moved(float2(10, 0)).filled(p), colours.white);
        c.paint(Label(text("DEATHS ").appended(pl.deaths), 24).moved(float2(150, 0)).filled(p), colours.white.withAlpha(0.6));
        return c;
    }
    if (copy == Hint)
    {
        c.paint(Label(text("CLICK TO PLAY"), 24).moved(float2(-150, 0)).filled(p), colours.white.withAlpha(0.5 + 0.4 * sin(time * 4)));
        c.paint(Label(text("N MAP    B BIOME"), 24).moved(float2(140, 0)).filled(p), colours.white.withAlpha(0.6));
        return c;
    }
    c.paint(Label(biomeName(biomeNow()), 22).moved(float2(-190, 0)).filled(p), colours.gold);
    c.paint(Label(text("MAP ").appended(mapSeed()), 22).moved(float2(-40, 0)).filled(p), colours.white);
    c.paint(Label(text("BEAT ").appended(uint(max(beat, 0))), 22).moved(float2(150, 0)).filled(p), colours.white.withAlpha(0.7));
    return c;
}

void graph()
{
    solveWorld();
    layout();
    buildWalls();
    finishWalls();
    play();
    lightUp();
    buildCasters();
    pickShadowLights();
    buildBall();
    hall(gAlbedo, gNormal, gWorld, depth: gDepth);
    walls(gAlbedo, gNormal, gWorld, depth: gDepth);
    creatures(gAlbedo, gNormal, gWorld, depth: gDepth);
    projectiles(gAlbedo, gNormal, gWorld, depth: gDepth);
    blades(gAlbedo, gNormal, gWorld, depth: gDepth);
    treeBranches(gAlbedo, gNormal, gWorld, depth: gDepth);
    canopy(gAlbedo, gNormal, gWorld, depth: gDepth);
    hedgeLeaves(gAlbedo, gNormal, gWorld, depth: gDepth);
    bulbs(gAlbedo, gNormal, gWorld, depth: gDepth);
    lake(gAlbedo, gNormal, gWorld, depth: gDepth);
    sunVolume(gDepth);
    markSunShadow(sunShadow, depth: gDepth);
    lightTiles();
    for (int s = 0; s < 10; s++)
    {
        setShadowSlot(s);
        pointVolume(gDepth);
        shadeShadowLight(lit, depth: gDepth);
    }
    computeAo();
    aoBlurX();
    aoBlurY();
    compose();
    glowDown();
    glowBlurX();
    glowBlurY();
    wideDown();
    wideBlurX();
    wideBlurY();
    finish();
    present(shown);
    hud(frame);
    menuDraw(frame);
}
