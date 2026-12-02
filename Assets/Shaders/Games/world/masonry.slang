// Drawing what's built: every box a 4-ring chamfered loft (sharp-edged block, octagon, tapering tower or flared cap),
// a mesh workgroup each, dropped by a task when it is far, small, or out of view.

/// Whether a ball of `radius` round `middle` shows: in front of the eye and within the view, and near enough for its
/// size to matter.
bool inView(float3 middle, float radius, float farthest)
{
    Eye eye = eyeOn(float2(1920, 1080));
    float3 v = eye.viewed(middle);
    if (length(v) - radius > farthest)
        return false;
    return !(v.z < -radius || abs(v.x) > v.z * 1.3 + radius * 1.6 || abs(v.y) > v.z * 0.8 + radius * 1.6);
}

uint solidShows()
{
    Solid s = solids[copy];
    if (s.look == Gone || (s.flags & Visible) == 0)
        return 0;
    float3 size = s.hi - s.lo;
    float radius = length(size) * 0.5;
    return inView((s.lo + s.hi) * 0.5, radius, 1800 + radius * 40) ? 1 : 0;
}

/// XZ corner `side` (0..7) of a chamfered rectangle with half-extents `h` and corner chamfer `b`.
float2 loftXz(uint side, float2 h, float b)
{
    float ix = max(h.x - b, 0.01), iz = max(h.y - b, 0.01);
    float2 pts[8] = {
        float2( ix, -h.y), float2( h.x, -iz),
        float2( h.x,  iz), float2( ix,  h.y),
        float2(-ix,  h.y), float2(-h.x,  iz),
        float2(-h.x, -iz), float2(-ix, -h.y)
    };
    return pts[side & 7];
}

/// Ring `r` (0 = top .. 3 = bottom) world position for corner `side` (0..7).
float3 loftPoint(float3 lo, float3 hi, uint shape, float bevel, float yBevel, uint r, uint side)
{
    float3 mid = (lo + hi) * 0.5;
    float3 h = max((hi - lo) * 0.5, float3(0.5));
    float yb = min(yBevel, h.y * 0.42);
    float b = shape == ShapeOctagon ? min(h.x, h.z) * 0.5858 : min(bevel, min(h.x, h.z) * 0.8);

    float ys[4] = { lo.y, lo.y + yb, hi.y - yb, hi.y };
    float y = ys[r];

    float topS = shape == ShapeTaper ? 0.78 : shape == ShapeFlare ? 1.12 : 1.0;
    float botS = shape == ShapeTaper ? 1.12 : shape == ShapeFlare ? 0.72 : 1.0;
    float fracY = saturate((y - lo.y) / max(hi.y - lo.y, 1.0));
    float scale = lerp(topS, botS, fracY);

    float inset = (r == 0 || r == 3) ? min(yb * 0.85, min(h.x, h.z) * 0.45) : 0.0;
    float2 rh = max(h.xz * scale - float2(inset), float2(0.5));
    float rb = min(b * scale, min(rh.x, rh.y) * 0.85);
    float2 xz = loftXz(side, rh, rb);
    return float3(mid.x + xz.x, y, mid.z + xz.y);
}

/// Emits a 4-ring chamfered/octagonal loft (112 corners, 60 triangles) into MeshPart `m`.
MeshPart emitLoft(MeshPart m, float3 lo, float3 hi, uint shape, float bevel, float yBevel, bool smoothRadial)
{
    uint k = min(m.thread, 111u);
    float3 p, n;
    if (k < 96u)
    {
        uint q = k / 4u, c = k % 4u;
        uint band = q / 8u, side = q % 8u, nextSide = (side + 1u) & 7u;
        float3 p00 = loftPoint(lo, hi, shape, bevel, yBevel, band, side);
        float3 p10 = loftPoint(lo, hi, shape, bevel, yBevel, band, nextSide);
        float3 p01 = loftPoint(lo, hi, shape, bevel, yBevel, band + 1u, side);
        float3 p11 = loftPoint(lo, hi, shape, bevel, yBevel, band + 1u, nextSide);
        p = c == 0u ? p00 : c == 1u ? p10 : c == 2u ? p01 : p11;
        float3 crossN = cross(p01 - p00, p10 - p00);
        if (dot(crossN, crossN) > 1e-6)
            n = normalize(crossN);
        else
        {
            float2 e = p10.xz - p00.xz;
            n = normalize(float3(e.y, 0.0, -e.x) + float3(1e-6, 0, 0));
        }
        if (smoothRadial && band == 1u)
        {
            float2 radial = p.xz - (lo.xz + hi.xz) * 0.5;
            if (dot(radial, radial) > 1e-4)
                n = normalize(lerp(n, float3(normalize(radial).x, 0.0, normalize(radial).y), 0.75));
        }
    }
    else if (k < 104u)
    {
        p = loftPoint(lo, hi, shape, bevel, yBevel, 0u, k - 96u);
        n = float3(0, -1, 0);
    }
    else
    {
        p = loftPoint(lo, hi, shape, bevel, yBevel, 3u, k - 104u);
        n = float3(0, 1, 0);
    }
    m.seen(p, n, eyeOn(boxSize));

    uint t = min(m.thread, 59u);
    if (t < 48u)
    {
        uint q = t / 2u, first = q * 4u;
        m.triangle = (t & 1u) == 0u ? uint3(first, first + 2u, first + 1u) : uint3(first + 1u, first + 2u, first + 3u);
    }
    else if (t < 54u)
    {
        uint j = t - 48u;
        m.triangle = uint3(96u, 96u + j + 1u, 96u + j + 2u);
    }
    else
    {
        uint j = t - 54u;
        m.triangle = uint3(104u, 104u + j + 2u, 104u + j + 1u);
    }
    return m;
}

[MeshDraw(112, 60, shade: solidLook, task: solidShows, copies: MostSolids)]
MeshPart masonry(MeshPart m)
{
    Solid s = solids[copy];
    float3 size = s.hi - s.lo;
    float bevel = s.shape == ShapeOctagon ? 0 : min(s.bevel, min(size.x, size.z) * 0.3);
    return emitLoft(m, s.lo, s.hi, s.shape, bevel, min(s.bevel, size.y * 0.3), s.shape == ShapeOctagon);
}

GBuffer solidLook(ItemInput i)
{
    Solid s = solids[copy];
    float3 n = normalize(i.normal);
    Look l = lookOf(s, i.world, n);
    GBuffer g;
    g.albedo = float4(l.albedo, l.shine);
    g.normal = float4(bentNormal(s, i.world, n), l.glow);
    g.world = float4(i.world, 1);
    return g;
}
