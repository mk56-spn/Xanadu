// The lava: a real surface, not a painted floor. The floor is 24 x 24 patches, a mesh workgroup each, every patch an
// 8 x 8 grid of quads whose corners rise and sink with the melt. The melt itself is a field worked out wherever it is
// asked for:
//
//   flow     the field slides along a slowly turning warp, so everything on it drifts in currents;
//   rivers   where a low noise runs high, the crust is gone: open, white-hot channels;
//   plates   elsewhere a skin of crust breaks into Voronoi plates drifting with the flow, their seams glowing, wider
//            and hotter near the rivers; some plates are still cooling and glow a dull red themselves.
//
// The colour is a blackbody ramp of the heat, and the whole lake surges on the beat. Over lava the frame also lights
// everything from below, shimmers the air and thickens the smoke (frame.slang); the beacons become bursts that pop up
// out of the melt on the beats (lamps.slang).

static const uint LavaQuads = 8;                  // a patch's grid, each way
static const float LavaLevel = 3;                 // the melt's mean surface, a little under the floor's top

struct Melt
{
    float heat;             // 0 cold crust .. 1 white hot
    float height;           // up from LavaLevel
};

/// The melt at ground point `xz`. `fine` adds the plates' seams; without it, the broad shape the mesh's corners take.
Melt meltAt(float2 xz, bool fine)
{
    float t = time;
    float2 q = xz / 300;
    float2 warp = float2(noise.fbm(q + float2(0, t * 0.02), 3), noise.fbm(q + float2(5.2, 1.3) - t * 0.017, 3));
    float2 p = q + (warp - 0.5) * 1.8 + float2(t * 0.02, t * 0.011);
    float river = noise.fbm(p * 1.4, 4);
    float open = smoothstep(0.5, 0.6, river);
    float surge = beats.pulse(1, 0.45);
    Melt m;
    // Rivers sit low, crust rides high and heaves slowly.
    m.height = (1 - open) * (3 + 2.5 * noise.perlin(p * 6 + t * 0.1)) - open * 2 + sin(t * 0.8 + q.x * 3 + q.y * 2) * 0.8;
    // In the rivers: streaks drawn out along the current, and thin skins of crust riding it.
    float2 along = p * float2(30, 7) + float2(0, t * 0.6);
    float streak = noise.fbm(along, 3);
    float skin = smoothstep(0.6, 0.7, noise.value(p * 22 + float2(t * 0.4, 0)));
    m.heat = open * (0.5 + 0.38 * streak) * (1 - 0.6 * skin);
    if (fine)
    {
        Site plate = pattern.cells(p * 300, 52, 0.85, t * 0.15);
        // Seams run hot near the rivers and cool off away from them, some stretches gone dark altogether.
        float live = smoothstep(0.3, 0.55, noise.value(xz / 70 + float2(t * 0.05, 0))) * smoothstep(0.25, 0.5, river);
        float width = 1.5 + 9 * smoothstep(0.35, 0.6, river) + 3 * surge;
        float seam = 1 - smoothstep(0.0, width, plate.edge);
        float halo = 1 - smoothstep(0.0, width * 3.5, plate.edge);
        float cooling = random(plate.id);
        float warmPlate = cooling > 0.72 ? (cooling - 0.72) * 1.1 : 0;
        float seamHeat = seam * live * (0.5 + 0.6 * river) + halo * live * 0.18;
        float bubbled = noise.perlin(xz / 9 + t * 0.4) * 0.15;
        m.heat = saturate(max(m.heat, seamHeat) + warmPlate * (1 - open) + bubbled * open);
        // Each plate domes a little, its edges sinking into the seam.
        m.height += (1 - open) * (smoothstep(0.0, 14.0, plate.edge) * 2.5 + cooling * 1.5);
    }
    return m;
}

/// Black body light for heat 0..1: from a dull red through orange and yellow to near white.
float3 blackbody(float t)
{
    float3 c = lerp(float3(0.18, 0.01, 0.0), float3(0.85, 0.1, 0.01), saturate(t / 0.35));
    c = lerp(c, float3(1.0, 0.42, 0.04), saturate((t - 0.35) / 0.3));
    c = lerp(c, float3(1.0, 0.78, 0.28), saturate((t - 0.65) / 0.25));
    return lerp(c, float3(1.0, 0.96, 0.8), saturate((t - 0.9) / 0.1));
}

/// How hot the lake glows on the whole near `xz`, for lighting what's above it: rivers near, flickering.
float lavaWarmth(float2 xz) => 0.55 + 0.45 * noise.fbm(xz / 420 + time * 0.03, 2) + 0.12 * sin(time * 9 + xz.x * 0.01);

// ---- The surface ----------------------------------------------------------------------------------------------------

float3 lavaPatchCorner(uint p) => float3((float2(p % PatchesAcross, p / PatchesAcross) - PatchesAcross * 0.5) * PatchSide, 0).xzy;

/// One workgroup a patch in view, in the Lava or Sewer biome.
uint lavaShows()
{
    uint bi = biomeNow();
    if (bi != Lava && bi != Sewer)
        return 0;
    float3 middle = lavaPatchCorner(copy) + float3(PatchSide * 0.5, 0, PatchSide * 0.5);
    Eye eye = eyeOn(float2(1920, 1080));
    float3 v = eye.viewed(middle);
    float reach = PatchSide;
    return v.z < -reach || abs(v.x) > v.z * 1.35 + reach * 1.6 || abs(v.y) > v.z * 0.85 + reach * 1.6 ? 0 : 1;
}

[MeshDraw(81, 128, shade: lavaLook, task: lavaShows, copies: Patches)]
MeshPart lake(MeshPart m)
{
    uint c = min(m.thread, 80);
    float2 at = lavaPatchCorner(copy).xz + float2(c % 9, c / 9) * (PatchSide / LavaQuads);
    Melt melt = meltAt(at, false);
    float3 p = float3(at.x, LavaLevel - melt.height, at.y);
    m.seen(p, float3(0, -1, 0), eyeOn(boxSize));
    uint t = min(m.thread, 127), q = t / 2, base = (q / 8) * 9 + q % 8;
    m.triangle = (t & 1) == 0 ? uint3(base, base + 1, base + 9) : uint3(base + 1, base + 10, base + 9);
    return m;
}

GBuffer lavaLook(ItemInput i)
{
    Melt melt = meltAt(i.world.xz, true);
    float3 lifted = float3(i.world.x, LavaLevel - melt.height, i.world.z);
    float3 n = normalize(cross(ddy(lifted), ddx(lifted)));
    if (n.y > 0)
        n = -n;
    GBuffer g;
    g.world = float4(i.world, 1);
    if (biomeNow() == Sewer)
    {
        // Murky oily green-brown sewage canal with bubbling chemical foam and sickly bioluminescent scum.
        float scum = smoothstep(0.32, 0.72, melt.heat);
        float foam = smoothstep(0.68, 0.88, noise.fbm(i.world.xz / 34.0 + float2(time * 0.14, time * 0.08), 3));
        float3 murk = float3(0.032, 0.055, 0.025) * (0.7 + 0.5 * noise.value(i.world.xz / 9));
        float3 toxic = lerp(float3(0.08, 0.19, 0.045), float3(0.34, 0.52, 0.12), scum);
        float3 c = lerp(murk, toxic, scum * 0.85);
        c = lerp(c, float3(0.38, 0.44, 0.24), foam * 0.55);
        g.albedo = float4(c, lerp(180, 28, foam));
        g.normal = float4(n, scum * 0.55 + foam * 0.15);
        return g;
    }
    float hot = smoothstep(0.04, 0.3, melt.heat);
    float3 crust = float3(0.045, 0.035, 0.035) * (0.7 + 0.6 * noise.value(i.world.xz / 5));
    float surge = 1 + 0.4 * beats.pulse(1, 0.45) * effectiveBeatLights();
    g.albedo = float4(lerp(crust, blackbody(melt.heat), hot), lerp(60, 4, hot));
    g.normal = float4(n, hot * (0.3 + 3.6 * melt.heat * melt.heat) * surge);
    return g;
}

// ---- Bursts: the beacons over lava ---------------------------------------------------------------------------------

/// Burst `k`: a blob of melt thrown up out of the lake on its beat, glowing as it rises and dimming as it falls back.
Lamp burst(uint k)
{
    float b = beat + float(k % 4) * 1.0 + float(k / 4) * 0.25;
    float burstRound = floor(b / 4);
    float life = frac(b / 4) * 4;                     // beats since it went off
    float3 r = random3(float2(k, burstRound));
    float2 xz = (r.xy - 0.5) * 1400;
    float up = life < 1.2 ? sin(life / 1.2 * PI) : 0;
    float flare = exp(-life * 1.6);
    float3 at = float3(xz.x, LavaLevel - 6 - up * (40 + r.z * 50), xz.y);
    return lamp(at, 200 + 200 * flare, blackbody(0.75 + 0.25 * flare) * (0.6 + 4 * flare) * thump(0.3), 4 + 8 * up);
}
