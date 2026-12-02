// Hardware Z-fail (Carmack's Reverse) stencil shadow volumes:
//   - Sun / Moon directional stencil shadows across the entire arena in outdoor biomes (Snow, Desert, Meadow).
//   - Dynamic point-light stencil shadows for the 6 highest-impact nearby lights (torches, beacons, piece lamps,
//     mobs, shots, blasts) in all 5 biomes, accumulated directly into `lit` where stencil == 0.
//
// Each convex caster box emits a 100% watertight closed shadow volume (16 corners: 8 front-biased + 8 extruded;
// 36 triangles: 12 front/back caps + up to 12 silhouette quads) in a single mesh shader workgroup.

static const uint MostCasters = 320;
static const uint ShadowLights = 10;

/// Toggle hardware stencil shadows (1 = on, 0 = off).
[Default(1)] uniform int stencilShadows;

struct Caster
{
    float3 lo;
    uint active;
    float3 hi;
    uint pad;
};

[Size(MostCasters)] List<Caster> casters;
[Size(ShadowLights)] List<uint> shadowLightIds;
Stored<uint> currentShadowSlot;

[DepthStencil] Image<float> gDepth;
[Clear(1.0)] Image<float> sunShadow;

// ---- Gather shadow casters (arena boxes, wall architecture, and alive mobs) -----------------------------------------

[Pass(over: MostCasters)]
void buildCasters(uint i)
{
    Caster c = { float3(0), 0u, float3(0), 0u };
    if (i < MostBoxes)
    {
        // Skip Floor, Roof, and the 4 flat collision perimeter walls (sculpted `arch[]` walls cast instead).
        if (i >= SpawnPads)
        {
            Slab b = boxes[i];
            if (b.look != Gone && b.look != Magma && b.look != Sludge)
            {
                c.lo = b.lo;
                c.hi = b.hi;
                c.active = 1u;
            }
        }
    }
    else if (i < MostBoxes + 148u)
    {
        // Sculpted wall architecture that casts shadows (corner towers, pilasters, capitals, arch lintels, battlements/beams).
        uint aIdx = 12u + (i - MostBoxes);
        if (aIdx < MostArch)
        {
            ArchPiece a = arch[aIdx];
            if (a.look != Gone && a.castsShadow != 0u)
            {
                c.lo = a.lo;
                c.hi = a.hi;
                c.active = 1u;
            }
        }
    }
    else if (i < MostBoxes + 148u + Mobs)
    {
        uint mIdx = i - (MostBoxes + 148u);
        Mob m = mobs[mIdx];
        if (m.alive != 0u)
        {
            float3 half = sizeOf(m.kind) * stretchOf(m.kind) * 0.82;
            c.lo = m.at - half;
            c.hi = m.at + half;
            c.active = 1u;
        }
    }
    casters[i] = c;
}

// ---- Pick the top 6 highest-impact point lights to cast real stencil shadows ----------------------------------------

[Pass(1, groups: 1)]
void pickShadowLights(uint i)
{
    float3 eyePos = player.at - float3(0, EyeHeight, 0);
    float bestScore[ShadowLights];
    uint bestId[ShadowLights];
    for (uint s = 0; s < ShadowLights; s++)
    {
        bestScore[s] = 0.0;
        bestId[s] = Lamps;
    }

    // Score torches, piece lamps, beacons, mobs, shots, and flashes (skip wisps).
    for (uint k = 0; k < WispAt; k++)
    {
        Lamp l = lamps[k];
        if (l.radius <= 0.0)
            continue;
        float lum = dot(l.colour, float3(0.3, 0.59, 0.11));
        if (lum <= 0.05)
            continue;
        float d = distance(l.at, eyePos);
        // Strongly prioritize lights near the player and large bright beacons/torches/blasts.
        float score = lum * l.radius / (d + 160.0);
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

[Pass(1, groups: 1)]
void setShadowSlot(uint i, uint slot) => currentShadowSlot = slot;

/// Whether lamp `k` is handled by the stencil-shadowed point light passes (so `lightTiles` skips it).
bool isShadowLight(uint k)
{
    if (!effectiveShadows())
        return false;
    for (uint s = 0; s < ShadowLights; s++)
        if (shadowLightIds[s] == k)
            return true;
    return false;
}

// ---- Watertight convex box shadow volume (16 corners, 36 triangles) -------------------------------------------------

MeshPart emitBoxVolume(MeshPart m, float3 lo, float3 hi, float3 lightPos, bool directional, float3 sunWay)
{
    float3 mid = (lo + hi) * 0.5;
    // Slight inset so shadow volume faces never z-fight with adjacent flush walls/caps.
    float3 inset = min((hi - lo) * 0.04, float3(0.6));
    float3 bLo = lo + inset, bHi = hi - inset;

    // 6 box faces: outward normal and 4 CCW corners (right-handed y-down).
    static const float3 FaceN[6] = {
        float3(-1, 0, 0), float3(1, 0, 0),
        float3(0, -1, 0), float3(0, 1, 0),
        float3(0, 0, -1), float3(0, 0, 1)
    };
    static const uint4 FaceC[6] = {
        uint4(0, 4, 6, 2), uint4(1, 3, 7, 5),
        uint4(0, 1, 5, 4), uint4(2, 6, 7, 3),
        uint4(0, 2, 3, 1), uint4(4, 5, 7, 6)
    };
    // 12 unique edges: (u, v, faceA, faceB) with u -> v running in faceA's CCW order.
    static const uint4 Edges[12] = {
        uint4(0, 4, 0, 2), uint4(4, 6, 0, 5), uint4(6, 2, 0, 3), uint4(2, 0, 0, 4),
        uint4(1, 3, 1, 4), uint4(3, 7, 1, 3), uint4(7, 5, 1, 5), uint4(5, 1, 1, 2),
        uint4(0, 1, 2, 4), uint4(5, 4, 2, 5), uint4(6, 7, 3, 5), uint4(3, 2, 3, 4)
    };

    // Determine which faces face the light.
    bool faceLit[6];
    for (uint f = 0; f < 6; f++)
    {
        float3 toLight;
        if (directional)
            toLight = sunWay;
        else
        {
            float3 fc = mid;
            if (f == 0) fc.x = bLo.x; else if (f == 1) fc.x = bHi.x;
            else if (f == 2) fc.y = bLo.y; else if (f == 3) fc.y = bHi.y;
            else if (f == 4) fc.z = bLo.z; else fc.z = bHi.z;
            toLight = lightPos - fc;
        }
        faceLit[f] = dot(FaceN[f], toLight) > 0.0;
    }

    // 16 corners: 0..7 front-biased box corners, 8..15 extruded 3200 units away from light (well inside Far = 32768).
    uint k = min(m.thread, 15u);
    uint cIdx = k & 7u;
    float3 p = float3((cIdx & 1u) != 0u ? bHi.x : bLo.x, (cIdx & 2u) != 0u ? bHi.y : bLo.y, (cIdx & 4u) != 0u ? bHi.z : bLo.z);
    float3 extrudeDir = directional ? -sunWay : normalize(p - lightPos + float3(1e-5, 0, 0));
    float3 worldP = k < 8u ? p + extrudeDir * 1.6 : p + extrudeDir * 3200.0;
    m.seen(worldP, float3(0, -1, 0), eyeOn(boxSize));

    // 36 triangles: 0..11 = 6 cap faces (2 tris each), 12..35 = 12 edges (2 tris each, degenerate if not silhouette).
    uint t = min(m.thread, 35u);
    if (t < 12u)
    {
        uint f = t / 2u;
        uint4 fc = FaceC[f];
        uint off = faceLit[f] ? 0u : 8u;
        m.triangle = (t & 1u) == 0u
            ? uint3(fc.x + off, fc.y + off, fc.z + off)
            : uint3(fc.x + off, fc.z + off, fc.w + off);
    }
    else
    {
        uint e = (t - 12u) / 2u;
        uint4 ed = Edges[e];
        bool aLit = faceLit[ed.z];
        bool bLit = faceLit[ed.w];
        if (aLit != bLit)
        {
            uint u = aLit ? ed.x : ed.y;
            uint v = aLit ? ed.y : ed.x;
            m.triangle = (t & 1u) == 0u
                ? uint3(u, u + 8u, v + 8u)
                : uint3(u, v + 8u, v);
        }
        else
            m.triangle = uint3(0u, 0u, 0u);
    }
    return m;
}

// ---- Sun / Moon directional stencil shadow volume & mask ------------------------------------------------------------

uint2 sunVolumeCounts()
{
    if (!effectiveShadows())
        return uint2(0);
    Air a = airOf(biomeNow());
    if (dot(a.sun, a.sun) < 1e-4)
        return uint2(0);
    return casters[copy].active != 0u ? uint2(16, 36) : uint2(0);
}

[StencilClear] [StencilVolume] [MeshDraw(16, 36, counts: sunVolumeCounts, copies: MostCasters)]
MeshPart sunVolume(MeshPart m)
{
    Caster c = casters[copy];
    Air a = airOf(biomeNow());
    return emitBoxVolume(m, c.lo, c.hi, float3(0), true, a.sunWay);
}

float markShadowLook(ItemInput i) => 0.0;

[StencilNotEqual] [CoversBox] [Draw(shade: markShadowLook)]
ItemVertex markSunShadow(ItemVertex v) => v;

// ---- Point light stencil shadow volume & stencil-masked additive shading --------------------------------------------

uint2 pointVolumeCounts()
{
    if (!effectiveShadows())
        return uint2(0);
    uint lightId = shadowLightIds[currentShadowSlot];
    if (lightId >= Lamps)
        return uint2(0);
    Lamp l = lamps[lightId];
    if (l.radius <= 0.0)
        return uint2(0);
    Caster c = casters[copy];
    if (c.active == 0u)
        return uint2(0);
    // Don't let a caster whose box contains the light (e.g. a mob's own hull or torch sconce) shadow its own light!
    if (all(l.at >= c.lo - 6.0) && all(l.at <= c.hi + 6.0))
        return uint2(0);
    // Skip casters outside the light's reach.
    float3 near = clamp(l.at, c.lo, c.hi);
    float3 gap = l.at - near;
    if (dot(gap, gap) >= l.radius * l.radius)
        return uint2(0);
    return uint2(16, 36);
}

[StencilClear] [StencilVolume] [MeshDraw(16, 36, counts: pointVolumeCounts, copies: MostCasters)]
MeshPart pointVolume(MeshPart m)
{
    Caster c = casters[copy];
    Lamp l = lamps[shadowLightIds[currentShadowSlot]];
    return emitBoxVolume(m, c.lo, c.hi, l.at, false, float3(0));
}

float4 shadePointLightLook(ItemInput i)
{
    if (!effectiveShadows() || gbuffer == 4)
        return float4(0);
    uint lightId = shadowLightIds[currentShadowSlot];
    if (lightId >= Lamps)
        return float4(0);
    Lamp l = lamps[lightId];
    if (l.radius <= 0.0)
        return float4(0);
    uint2 at = group.pixel;
    float4 world = gWorld[at];
    if (world.w <= 0.5)
        return float4(0);
    float3 toLamp = l.at - world.xyz;
    float near = dot(toLamp, toLamp);
    float reach = 1.0 - near / (l.radius * l.radius);
    if (reach <= 0.0)
        return float4(0);
    float4 albedo = gAlbedo[at];
    float3 n = normalize(gNormal[at].xyz);
    float3 toEye = normalize(player.at - float3(0, EyeHeight, 0) - world.xyz);
    float3 surfaceColour = gbuffer == 3 ? float3(0.5) : albedo.rgb;
    float shininess = max(albedo.a, 1.0);
    float3 toward = toLamp * rsqrt(max(near, 1.0));
    float diffuse = saturate(dot(n, toward));
    float shine = lights.specular(n, toward, toEye, shininess) * diffuse * 0.5;
    float3 contrib = (surfaceColour * diffuse + shine) * l.colour * (reach * reach);
    return float4(contrib, 1.0);
}

[StencilEqual] [CoversBox] [Draw(shade: shadePointLightLook, blend: add)]
ItemVertex shadeShadowLight(ItemVertex v) => v;
