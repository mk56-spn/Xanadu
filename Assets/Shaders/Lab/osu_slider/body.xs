// Single-pass hardware mesh-shader 3D tent + round-join/endcap rasterizer directly onto the 4x MSAA frame:
//   1. `core(frame)` — [Opaque] [OrderDepth] [MeshDraw(124, 124)] drawn front-to-back with linear vertex
//      depth (zero SV_Depth, zero discard, zero sqrt, 1 thread iteration per workgroup -> full Early-Z / Hi-Z
//      + hardware 4x MSAA on every silhouette edge).
//   2. `backdrop(frame)` — [CoversBox] [Opaque] [OrderDepth] drawn after `core` at z = 0.9999 so Early-Z
//      skips all pixels already covered by sliders.
import xanadu;

const uint CAP_STEPS = 12;

// Precomputed cos(k * PI / 12) and sin(k * PI / 12) for k = 1..11 (zero trig on endcaps).
const float CAP_COS[11] = {
    0.96592583, 0.86602540, 0.70710678, 0.50000000, 0.25881905,
    0.00000000,
    -0.25881905, -0.50000000, -0.70710678, -0.86602540, -0.96592583
};
const float CAP_SIN[11] = {
    0.25881905, 0.50000000, 0.70710678, 0.86602540, 0.96592583,
    1.00000000,
    0.96592583, 0.86602540, 0.70710678, 0.50000000, 0.25881905
};

/// Pixel scale from height-normalized [-1, 1] units to item box pixels.
float stageScale(float2 size) { return size.y * 0.5; }

/// Radius in item box pixels (authored at 1080p, scaled smoothly to any preview size).
float pixelRadius(float baseRadius, float2 size) { return max(baseRadius * (size.y / 1080), 1.5); }

/// Front-to-back slider id for `copy` (highest id drawn first for maximum Hi-Z rejection).
uint sliderIdOf(uint c)
{
    uint activeCount = uint(clamp(count, 1, int(SLIDERS)));
    return activeCount - 1u - c;
}

/// Active snaked sub-polyline slice over a slider's fixed vertices.
struct ActiveSlice
{
    uint basePt;
    uint firstSeg;
    uint activeSegs;
    uint joinSteps;
    float startFrac;
    float endFrac;
    float radius;
    uint id;
    bool visible;
};

ActiveSlice activeSlice(uint c)
{
    ActiveSlice a;
    a.basePt = 0;
    a.firstSeg = 0;
    a.activeSegs = 0;
    a.joinSteps = 1;
    a.startFrac = 0;
    a.endFrac = 1;
    a.radius = 2;
    a.id = 0;
    a.visible = false;

    uint activeCount = uint(clamp(count, 1, int(SLIDERS)));
    if (c >= activeCount)
        return a;

    uint id = activeCount - 1u - c;
    SliderInfo info = sliders[id];
    float2 range = snakeRange(info.phase);
    if (range.y - range.x <= 1e-4)
        return a;

    float sF = range.x * float(info.segCount);
    float eF = range.y * float(info.segCount);
    uint firstSeg = min(uint(floor(sF)), info.segCount - 1u);
    uint lastSeg = min(uint(max(ceil(eF) - 1, float(firstSeg))), info.segCount - 1u);

    a.basePt = id * PTS_PER;
    a.firstSeg = firstSeg;
    a.activeSegs = lastSeg - firstSeg + 1u;
    a.joinSteps = info.segCount == 2u ? 8u : 1u;
    a.startFrac = saturate(sF - float(firstSeg));
    a.endFrac = saturate(eF - float(lastSeg));
    a.radius = info.radius;
    a.id = id;
    a.visible = true;
    return a;
}

/// Polyline point `j` (0..activeSegs) in stage units; interior points are 100% stationary.
float2 slicePoint(ActiveSlice a, uint j)
{
    if (j == 0u)
        return lerp(points[a.basePt + a.firstSeg].xy, points[a.basePt + a.firstSeg + 1u].xy, a.startFrac);
    if (j == a.activeSegs)
    {
        uint last = a.firstSeg + a.activeSegs - 1u;
        return lerp(points[a.basePt + last].xy, points[a.basePt + last + 1u].xy, a.endFrac);
    }
    return points[a.basePt + a.firstSeg + j].xy;
}

/// Cached unit tangent for active segment `s` (zero sqrt / normalize).
float2 sliceTangent(ActiveSlice a, uint s) { return points[a.basePt + a.firstSeg + s].zw; }

/// Unit normal rotated 90 deg clockwise from tangent (y-down).
float2 perp(float2 t) { return float2(-t.y, t.x); }

/// Outer-bend arc direction at a sharp chevron corner at fraction `f`.
float2 joinArcDir(ActiveSlice a, uint j, float f)
{
    float2 t0 = sliceTangent(a, j);
    float2 t1 = sliceTangent(a, j + 1u);
    float2 n0 = perp(t0);
    float2 n1 = perp(t1);
    float cross2 = t0.x * t1.y - t0.y * t1.x;
    float side = cross2 > 0 ? -1.0 : 1.0;
    float2 u0 = n0 * side;
    float2 u1 = n1 * side;
    float angle = acos(clamp(dot(u0, u1), -1, 1));
    float signedAngle = cross2 > 0 ? angle : -angle;
    float ang = signedAngle * f;
    float c = cos(ang);
    float s = sin(ang);
    return float2(u0.x * c - u0.y * s, u0.x * s + u0.y * c);
}

/// Linear depth in [0, 0.999) for slider `id` and radial fraction `u` in [0, 1].
float sliderDepth(uint id, float u)
{
    return (float(SLIDERS - 1u - id) + u * 0.9) * (0.999 / float(SLIDERS));
}

/// Playfield dark grid + vignette background colour.
float3 playfieldBg(float2 centred, float2 size)
{
    float2 uv = centred / max(min(size.x, size.y), 1);
    float vig = 1 - dot(uv, uv) * 0.28;
    float2 grid = abs(frac(centred / 48 + 0.5) - 0.5) * 48;
    float line = 1 - smoothstep(0.5, 1.5, min(grid.x, grid.y));
    return float3(0.05, 0.055, 0.08) * max(vig, 0.4) + float3(0.025, 0.028, 0.04) * line;
}

/// Bilinearly reads the 1D osu!lazer ColourAt ramp for a given combo colour.
float4 sampleRamp(float pos, uint combo)
{
    float x = saturate(pos) * (RAMP_WIDTH - 1);
    uint i0 = min(uint(x), RAMP_WIDTH - 1);
    uint i1 = min(i0 + 1, RAMP_WIDTH - 1);
    return lerp(ramp[uint2(i0, combo)], ramp[uint2(i1, combo)], frac(x));
}

// ---------------------------------------------------------------------------
// Pass 1: `core(frame)` — single [Opaque] [OrderDepth] [MeshDraw(124, 124)]
// ---------------------------------------------------------------------------

uint coreTask() { return activeSlice(copy).visible ? 1u : 0u; }

uint2 coreCounts()
{
    ActiveSlice a = activeSlice(copy);
    if (!a.visible)
        return uint2(0, 0);
    uint m = a.activeSegs;
    uint j = m - 1u;
    uint verts = (m + 1u) + 4u * m + j * (a.joinSteps - 1u) + 2u * (CAP_STEPS - 1u);
    uint tris = 4u * m + j * a.joinSteps + 2u * CAP_STEPS;
    return uint2(verts, tris);
}

system core launch grid(SLIDERS, 1) cell slot count coreTask() each meshlet m (124 corners, 124 triangles) counts coreCounts()
    reads sliders, points, ramp
{
    ActiveSlice a = activeSlice(copy);
    uint segs = a.activeSegs;
    uint joins = segs - 1u;
    uint jSteps = a.joinSteps;

    uint segVertBase = segs + 1u;
    uint joinVertBase = segVertBase + 4u * segs;
    uint startCapVertBase = joinVertBase + joins * (jSteps - 1u);
    uint endCapVertBase = startCapVertBase + (CAP_STEPS - 1u);
    uint totalVerts = endCapVertBase + (CAP_STEPS - 1u);

    uint k = m.thread;
    if (k < totalVerts)
    {
        float scale = stageScale(m.corner.rest.size);
        float r = pixelRadius(a.radius, m.corner.rest.size);

        float2 pos = float2(0);
        float u = 1;

        if (k < segVertBase)
        {
            pos = slicePoint(a, k) * scale;
            u = 0;
        }
        else if (k < joinVertBase)
        {
            uint local = k - segVertBase;
            uint s = local >> 2;
            uint corner = local & 3u;
            uint ptIdx = s + (corner & 1u);
            float side = corner < 2u ? 1.0 : -1.0;
            float2 n = perp(sliceTangent(a, s));
            pos = slicePoint(a, ptIdx) * scale + n * (side * r);
        }
        else if (k < startCapVertBase)
        {
            uint local = k - joinVertBase;
            uint perJoin = jSteps - 1u;
            uint j = local / perJoin;
            uint step = local % perJoin;
            float f = float(step + 1u) / float(jSteps);
            pos = slicePoint(a, j + 1u) * scale + joinArcDir(a, j, f) * r;
        }
        else if (k < endCapVertBase)
        {
            uint step = k - startCapVertBase;
            float2 t0 = sliceTangent(a, 0u);
            float2 n0 = perp(t0);
            float2 dir = n0 * CAP_COS[step] - t0 * CAP_SIN[step];
            pos = slicePoint(a, 0u) * scale + dir * r;
        }
        else
        {
            uint step = k - endCapVertBase;
            float2 tLast = sliceTangent(a, segs - 1u);
            float2 nLast = perp(tLast);
            float2 dir = -nLast * CAP_COS[step] + tLast * CAP_SIN[step];
            pos = slicePoint(a, segs) * scale + dir * r;
        }

        m.corner.position = m.corner.rest.position + pos;
        m.corner.uv = float2(u, 0);
        m.corner.depth = sliderDepth(a.id, u);
    }

    uint joinTriBase = 4u * segs;
    uint startCapTriBase = joinTriBase + joins * jSteps;
    uint endCapTriBase = startCapTriBase + CAP_STEPS;
    uint totalTris = endCapTriBase + CAP_STEPS;

    if (k < totalTris)
    {
        if (k < joinTriBase)
        {
            uint s = k >> 2;
            uint part = k & 3u;
            uint r0 = s;
            uint r1 = s + 1u;
            uint b = segVertBase + 4u * s;
            if (part == 0u)
                m.triangle = uint3(r0, r1, b + 1u);
            else if (part == 1u)
                m.triangle = uint3(r0, b + 1u, b);
            else if (part == 2u)
                m.triangle = uint3(r0, b + 2u, b + 3u);
            else
                m.triangle = uint3(r0, b + 3u, r1);
        }
        else if (k < startCapTriBase)
        {
            uint local = k - joinTriBase;
            uint j = local / jSteps;
            uint step = local % jSteps;
            float2 t0 = sliceTangent(a, j);
            float2 t1 = sliceTangent(a, j + 1u);
            float cross2 = t0.x * t1.y - t0.y * t1.x;
            uint startEnd = segVertBase + 4u * j + (cross2 > 0 ? 3u : 1u);
            uint endEnd = segVertBase + 4u * (j + 1u) + (cross2 > 0 ? 2u : 0u);
            uint jBase = joinVertBase + j * (jSteps - 1u);
            uint va = step == 0u ? startEnd : jBase + step - 1u;
            uint vb = step == jSteps - 1u ? endEnd : jBase + step;
            m.triangle = uint3(j + 1u, va, vb);
        }
        else if (k < endCapTriBase)
        {
            uint step = k - startCapTriBase;
            uint va = step == 0u ? segVertBase : startCapVertBase + step - 1u;
            uint vb = step == CAP_STEPS - 1u ? segVertBase + 2u : startCapVertBase + step;
            m.triangle = uint3(0u, va, vb);
        }
        else
        {
            uint step = k - endCapTriBase;
            uint lastBase = segVertBase + 4u * (segs - 1u);
            uint va = step == 0u ? lastBase + 3u : endCapVertBase + step - 1u;
            uint vb = step == CAP_STEPS - 1u ? lastBase + 1u : endCapVertBase + step;
            m.triangle = uint3(segs, va, vb);
        }
    }

    raster m ordered

    each fragment ItemInput f
    {
        merge coreLook(f) into frame opaque;
    }
}

float4 coreLook(ItemInput i)
{
    uint id = sliderIdOf(copy);
    uint combo = id & 7u;
    float pos = saturate(1 - i.uv.x);
    float4 body = sampleRamp(pos, combo);
    float3 bg = playfieldBg(i.rest.centred, i.rest.size);
    return float4(lerp(bg, body.rgb, body.a), 1);
}

// ---------------------------------------------------------------------------
// Pass 2: `backdrop(frame)` — drawn behind sliders so Early-Z skips covered pixels
// ---------------------------------------------------------------------------

system backdrop after core once
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        v.depth = 0.9999;
        return v;
    }
    raster 4 corners of corner as strip ordered

    each fragment ItemInput f
    {
        merge float4(playfieldBg(f.rest.centred, f.rest.size), 1) into frame opaque;
    }
}
