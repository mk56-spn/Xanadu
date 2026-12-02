// Stencil shadow volumes (Z-fail, Carmack's reverse), as the arena casts them: every box near you that casts, a
// closed volume pushed away from the sun (or the moon at night) by one mesh workgroup, marking `sunShadow` where a
// pixel is inside one. The nearest strong lamps cast the same way into `lit` (lights.slang). Shadows reach as far as
// the boxes gathered round you each frame: `ShadowReach`.

static const uint MostCasters = 768;
static const float ShadowReach = 2600;

/// Stencil shadows on (1) or off (0).
[Default(1)] uniform int stencilShadows;

[Size(MostCasters)] List<uint> casterIds;
Stored<uint> casterCount;

[Clear(1.0)] Image<float> sunShadow;

bool effectiveShadows() => stencilShadows != 0 && menuState.shadowsOff == 0u;

[Pass(1, groups: 1)]
void clearCasters(uint i) => casterCount = 0;

[Pass(64, over: MostSolids)]
void gatherCasters(uint i)
{
    Solid s = solids[i];
    if (s.look == Gone || (s.flags & Casts) == 0)
        return;
    float3 near = clamp(player.at, s.lo, s.hi);
    if (distance(near.xz, player.at.xz) > ShadowReach)
        return;
    uint at;
    InterlockedAdd(casterCount, 1u, at);
    if (at < MostCasters)
        casterIds[at] = i;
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
    float3 worldP = k < 8u ? p + extrudeDir * 1.6 : p + extrudeDir * 7000.0;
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

// ---- The sun's (or moon's) volumes and the mask ------------------------------------------------------------------------

uint2 sunVolumeCounts()
{
    if (!effectiveShadows() || copy >= min(casterCount, MostCasters) || dot(sky.light.rgb, sky.light.rgb) < 1e-4)
        return uint2(0);
    return uint2(16, 36);
}

[StencilClear] [StencilVolume] [MeshDraw(16, 36, counts: sunVolumeCounts, copies: MostCasters)]
MeshPart sunVolume(MeshPart m)
{
    Solid s = solids[casterIds[copy]];
    return emitBoxVolume(m, s.lo, s.hi, float3(0), true, sky.lightWay.xyz);
}

float markShadowLook(ItemInput i) => 0.0;

[StencilNotEqual] [CoversBox] [Draw(shade: markShadowLook)]
ItemVertex markSunShadow(ItemVertex v) => v;
