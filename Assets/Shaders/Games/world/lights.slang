// The lamps' light, as the arena works it: every lamp's bulb drawn into the G-buffer, then each 16 x 16 tile finds the
// box round the world points it shows and keeps only the lamps whose reach touches it, so a pixel pays for the lamps
// near it, never for all of them. The few strongest near you are taken out of the tiles and drawn again through
// their own stencil shadow volumes instead, so a lantern in a house throws the window's shape onto the yard.

static const uint Each = 4;           // pool pages for one 16 x 16 ball
static const uint ShadowLights = 4;

[Cached] [Size(Each)] Meshes pool;
Image<float4> lit;

[Size(ShadowLights)] List<uint> shadowLightIds;

Stored<uint> bulbsMade;                             // the world (`planted`) the entities were made for

/// A lamp's glowing bulb: which lamp slot in `lamps[]` it shows.
[Component]
struct LampBulb
{
    uint lamp;
};

/// The material lamp bulbs are: glowing lantern glass/flame.
[Tag] struct LampGlow {};

[Pass(128, over: Each * 128)]
void buildBall(uint i) => pool.grid(Sphere(1), pool.page(i, Each), uint2(16));

[System(Init, over: Lamps)]
void makeBulbs(uint k)
{
    if (planted == 0 || bulbsMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, LampBulb(k));
    world.tag<BulbSphere>(e);
    world.material<LampGlow>(e);
}

[System(Init)]
void unmakeBulbs(Entity e, LampBulb b)
{
    if (planted != 0 && bulbsMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeBulbs(uint i) => bulbsMade = planted;

/// A lamp bulb's shape: the stored 4-meshlet sphere from `pool`, scaled by the lamp's bulb and stretch.
[Tag]
struct BulbSphere : IGeometry
{
    static uint meshlets(Entity e) { return Each; }
    static uint2 counts(Entity e, uint m) { return pool.counts(int(m)); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        Lamp l = lamps[world.get<LampBulb>(e).lamp];
        MeshVertex c = pool.corners[m * mesh.PAGE + k];
        MeshVertex v = {};
        v.position = l.at + c.position * l.bulb * l.stretch;
        v.normal = normalize(c.normal / l.stretch);
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        uint packed = pool.triangles[m * mesh.PAGE + t];
        return uint3(packed & 0xFFu, (packed >> 8) & 0xFFu, (packed >> 16) & 0xFFu);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Lamp l = lamps[world.get<LampBulb>(e).lamp];
        return l.bulb > 0 && inView(l.at, l.bulb * 2, 4000);
    }
};

[MeshDraw(shade: bulbSeen, counts: bulbCounts, copies: lampBulbs)]
MeshPart bulbDrawn(MeshPart m) => lampBulbs.drawn(m, clusters, eyeOn(boxSize));
uint2 bulbCounts() => lampBulbs.counts(clusters);
IdTexels bulbSeen(ItemInput i) => lampBulbs.seen(i, clusters);

/// Lamp bulbs: the G-buffer at the pixels showing them.
[Pixels]
void lampGlow(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<LampGlow>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<LampGlow>(clusters);
    if (!p.found)
        return;
    Lamp l = lamps[world.get<LampBulb>(p.entity).lamp];
    gWorld[t.pixel] = float4(p.position, 1);
    gAlbedo[t.pixel] = float4(l.colour, 8);
    gNormal[t.pixel] = float4(normalize(p.normal), 1.6);
}

static const uint Tile = 16;
static const uint MostListed = 512;

groupshared uint seenLow[3];
groupshared uint seenHigh[3];
groupshared uint listedCount;
groupshared float4 listedAt[MostListed];        // xyz, w = reach
groupshared float3 listedColour[MostListed];

/// A float as a uint that sorts the same way, so atomics can take the smallest and largest.
uint sortable(float f) { uint u = asuint(f); return (u & 0x80000000u) != 0 ? ~u : u | 0x80000000u; }
float unsorted(uint u) => asfloat((u & 0x80000000u) != 0 ? u & 0x7FFFFFFFu : ~u);

[Pixels(16, 16)]
void lightTiles(ItemInput i, Canvas canvas)
{
    bool inside = all(float2(group.pixel) < canvas.size);
    float4 place = inside ? gWorld[group.pixel] : float4(0);
    bool drawn = place.w > 0.5;

    if (group.index < 3)
    {
        seenLow[group.index] = 0xFFFFFFFFu;
        seenHigh[group.index] = 0u;
    }
    if (group.index == 0)
        listedCount = 0;
    GroupMemoryBarrierWithGroupSync();
    if (drawn)
        for (uint a = 0; a < 3; a++)
        {
            InterlockedMin(seenLow[a], sortable(place[a]));
            InterlockedMax(seenHigh[a], sortable(place[a]));
        }
    GroupMemoryBarrierWithGroupSync();

    // Nothing drawn in the tile leaves low above high, and no lamp touches it.
    float3 low = float3(unsorted(seenLow[0]), unsorted(seenLow[1]), unsorted(seenLow[2]));
    float3 high = float3(unsorted(seenHigh[0]), unsorted(seenHigh[1]), unsorted(seenHigh[2]));
    if (seenHigh[0] != 0u)
        for (uint k = group.index; k < Lamps; k += Tile * Tile)
        {
            if (isShadowLight(k))
                continue;
            Lamp l = lamps[k];
            float3 gap = l.at - clamp(l.at, low, high);
            if (l.radius <= 0 || dot(gap, gap) >= l.radius * l.radius)
                continue;
            uint at;
            InterlockedAdd(listedCount, 1u, at);
            if (at < MostListed)
            {
                listedAt[at] = float4(l.at, l.radius);
                listedColour[at] = l.colour;
            }
        }
    GroupMemoryBarrierWithGroupSync();
    if (!inside)
        return;
    uint listed = min(listedCount, MostListed);
    if (gbuffer == 4)
    {
        lit[group.pixel] = float4(float(listed) * 0.02, 0, 0, 1);
        return;
    }
    if (!drawn)
    {
        lit[group.pixel] = float4(0);
        return;
    }

    float4 albedo = gAlbedo[group.pixel];
    float3 n = normalize(gNormal[group.pixel].xyz);
    float3 toEye = normalize(eyeOn(float2(1)).position - place.xyz);
    float3 surfaceColour = gbuffer == 3 ? float3(0.5) : albedo.rgb;
    float shininess = max(albedo.a, 1);
    float3 sum = float3(0);
    for (uint k = 0; k < listed; k++)
    {
        float4 l = listedAt[k];
        float3 toLamp = l.xyz - place.xyz;
        float near = dot(toLamp, toLamp);
        float reach = 1 - near / (l.w * l.w);
        if (reach <= 0)
            continue;
        float3 toward = toLamp * rsqrt(max(near, 1));
        float diffuse = saturate(dot(n, toward));
        float shine = lights.specular(n, toward, toEye, shininess) * diffuse * 0.5;
        sum += (surfaceColour * diffuse + shine) * listedColour[k] * (reach * reach);
    }
    lit[group.pixel] = float4(sum, 1);
}


// ---- The strongest lamps near you, through their own shadow volumes ------------------------------------------------------

[Pass(1, groups: 1)]
void pickShadowLights(uint i)
{
    float3 eyePos = eyeOn(float2(1)).position;
    float bestScore[ShadowLights];
    uint bestId[ShadowLights];
    for (uint s = 0; s < ShadowLights; s++)
    {
        bestScore[s] = 0.0;
        bestId[s] = Lamps;
    }
    for (uint k = 0; k < WispAt; k++)
    {
        Lamp l = lamps[k];
        if (l.radius <= 0.0)
            continue;
        float lum = dot(l.colour, float3(0.3, 0.59, 0.11));
        if (lum <= 0.05)
            continue;
        float score = lum * l.radius / (distance(l.at, eyePos) + 160.0);
        if (score <= bestScore[ShadowLights - 1u])
            continue;
        for (uint s = 0; s < ShadowLights; s++)
        {
            if (score > bestScore[s])
            {
                for (uint j = ShadowLights - 1u; j > s; j--)
                {
                    bestScore[j] = bestScore[j - 1u];
                    bestId[j] = bestId[j - 1u];
                }
                bestScore[s] = score;
                bestId[s] = k;
                break;
            }
        }
    }
    for (uint s = 0; s < ShadowLights; s++)
        shadowLightIds[s] = bestId[s];
}

/// Whether lamp `k` is drawn through its shadow volumes (so `lightTiles` leaves it out).
bool isShadowLight(uint k)
{
    if (!effectiveShadows())
        return false;
    for (uint s = 0; s < ShadowLights; s++)
        if (shadowLightIds[s] == k)
            return true;
    return false;
}

uint2 pointVolumeCounts(uint slot)
{
    if (!effectiveShadows() || copy >= min(casterCount, MostCasters))
        return uint2(0);
    uint lightId = shadowLightIds[slot];
    if (lightId >= Lamps)
        return uint2(0);
    Lamp l = lamps[lightId];
    Solid c = solids[casterIds[copy]];
    if (l.radius <= 0.0 || (all(l.at >= c.lo - 6.0) && all(l.at <= c.hi + 6.0)))
        return uint2(0);
    float3 gap = l.at - clamp(l.at, c.lo, c.hi);
    return dot(gap, gap) >= l.radius * l.radius ? uint2(0) : uint2(16, 36);
}

[StencilClear] [StencilVolume] [MeshDraw(16, 36, counts: pointVolumeCounts, copies: MostCasters)]
MeshPart pointVolume(MeshPart m, uint slot)
{
    Solid c = solids[casterIds[copy]];
    Lamp l = lamps[shadowLightIds[slot]];
    return emitBoxVolume(m, c.lo, c.hi, l.at, false, float3(0));
}

float4 shadePointLightLook(ItemInput i, uint slot)
{
    if (!effectiveShadows() || gbuffer == 4)
        return float4(0);
    uint lightId = shadowLightIds[slot];
    if (lightId >= Lamps)
        return float4(0);
    Lamp l = lamps[lightId];
    uint2 at = group.pixel;
    float4 place = gWorld[at];
    if (l.radius <= 0.0 || place.w <= 0.5)
        return float4(0);
    float3 toLamp = l.at - place.xyz;
    float near = dot(toLamp, toLamp);
    float reach = 1.0 - near / (l.radius * l.radius);
    if (reach <= 0.0)
        return float4(0);
    float4 albedo = gAlbedo[at];
    float3 n = normalize(gNormal[at].xyz);
    float3 toEye = normalize(eyeOn(float2(1)).position - place.xyz);
    float3 surfaceColour = gbuffer == 3 ? float3(0.5) : albedo.rgb;
    float3 toward = toLamp * rsqrt(max(near, 1.0));
    float diffuse = saturate(dot(n, toward));
    float shine = lights.specular(n, toward, toEye, clamp(albedo.a, 1, 300)) * diffuse * 0.5;
    return float4((surfaceColour * diffuse + shine) * l.colour * (reach * reach), 1.0);
}

[StencilEqual] [CoversBox] [Draw(shade: shadePointLightLook, blend: add)]
ItemVertex shadeShadowLight(ItemVertex v, uint slot) => v;
