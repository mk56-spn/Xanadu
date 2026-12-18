module engine.font.render;
use engine.font.outline;
use engine.font.bands;

// A cached glyph drawn exactly: the signed distance from a point to its outline, per pixel, from its curves (outline.xs).
// Inside is the nonzero winding of a ray to +x (every curve is y-monotonic, so it meets the ray at most once); how far is
// the nearest curve, a quadratic's nearest point found by solving its cubic.
//
// Contours may overlap (variable fonts keep them, emoji fonts draw with them): a curve inside another contour is no edge,
// and the distance to it would draw a seam through the ink. Outside the ink the nearest curve is always an edge (any
// curve inside lies behind one). Inside, the nearest curve is checked for free: nothing lies between the point and it,
// so the winding just this side of it is the point's own, and just across it one more or one less (by which side the
// point is on); it is an edge when across is zero. Only when it is not (a point by a seam) is the search run again,
// taking a curve only where a hair across it, its own winding counted, is outside.

float fontDot2(float2 v) { return dot(v, v); }

/// How a y-monotonic curve crosses the ray from `p` to +x: +1 or -1 by its direction, 0 when it misses.
int fontCrossing(float2 p, FontCurve q)
{
    if ((q.a.y <= p.y) == (q.c.y <= p.y)) return 0;
    float t;
    if (q.line != 0u) t = (p.y - q.a.y) / (q.c.y - q.a.y);
    else {
        float a = q.a.y - 2.0 * q.b.y + q.c.y, b = 2.0 * (q.b.y - q.a.y), c = q.a.y - p.y;
        if (abs(a) < 1e-5) t = -c / b;
        else {
            float r = sqrt(max(b * b - 4.0 * a * c, 0.0));
            float t0 = (-b + r) / (2.0 * a), t1 = (-b - r) / (2.0 * a);
            t = (t0 >= -1e-4 && t0 <= 1.0 + 1e-4) ? t0 : t1;
        }
    }
    t = saturate(t);
    float2 at = q.line != 0u ? lerp(q.a, q.c, t) : lerp(lerp(q.a, q.b, t), lerp(q.b, q.c, t), t);
    if (at.x <= p.x) return 0;
    return q.c.y > q.a.y ? 1 : -1;
}

/// Distance from `p` to a quadratic curve and the curve's parameter there (Inigo Quilez's closed form: the cubic of the
/// nearest point solved).
float2 fontQuadNearest(float2 p, float2 A, float2 B, float2 C)
{
    float2 a = B - A, b = A - 2.0 * B + C, c = a * 2.0, d = A - p;
    float bb = dot(b, b);
    if (bb < 1e-6) {
        float2 pa = p - A, ca = C - A;
        float t = saturate(dot(pa, ca) / max(dot(ca, ca), 1e-6));
        return float2(length(pa - ca * t), t);
    }
    float kk = 1.0 / bb;
    float kx = kk * dot(a, b);
    float ky = kk * (2.0 * dot(a, a) + dot(d, b)) / 3.0;
    float kz = kk * dot(d, a);
    float q0 = ky - kx * kx;
    float p3 = q0 * q0 * q0;
    float q = kx * (2.0 * kx * kx - 3.0 * ky) + kz;
    float h = q * q + 4.0 * p3;
    if (h >= 0.0) {
        h = sqrt(h);
        float2 x = (float2(h, -h) - q) * 0.5;
        float2 uv = sign(x) * pow(abs(x), float2(1.0 / 3.0, 1.0 / 3.0));
        float t = saturate(uv.x + uv.y - kx);
        return float2(sqrt(fontDot2(d + (c + b * t) * t)), t);
    }
    float z = sqrt(-q0);
    float v = acos(clamp(q / (q0 * z * 2.0), -1.0, 1.0)) / 3.0;
    float m = cos(v), n = sin(v) * 1.732050808;
    float3 t = saturate(float3(m + m, -n - m, n - m) * z - kx);
    float d0 = fontDot2(d + (c + b * t.x) * t.x), d1 = fontDot2(d + (c + b * t.y) * t.y);
    return d0 <= d1 ? float2(sqrt(d0), t.x) : float2(sqrt(d1), t.y);
}

/// Distance from `p` to a quadratic curve.
float fontQuadDistance(float2 p, float2 A, float2 B, float2 C) { return fontQuadNearest(p, A, B, C).x; }

/// Distance from `p` to a curve, a segment's or a quadratic's, and the curve's parameter there.
float2 fontCurveNearest(float2 p, FontCurve q)
{
    if (q.line == 0u) return fontQuadNearest(p, q.a, q.b, q.c);
    float2 pa = p - q.a, ca = q.c - q.a;
    float t = saturate(dot(pa, ca) / max(dot(ca, ca), 1e-6));
    return float2(length(pa - ca * t), t);
}

/// How far `p` is at least from a curve: from the box of its points, which holds it.
float fontCurveNear(float2 p, FontCurve q)
{
    float2 lo = min(q.a, min(q.b, q.c)), hi = max(q.a, max(q.b, q.c));
    return length(max(max(lo - p, p - hi), float2(0.0, 0.0)));
}

/// The two points a hair (`hair` font units) either side of a curve at parameter `t`, across its tangent.
float4 fontAcross(FontCurve q, float t, float hair)
{
    float2 at = q.line != 0u ? lerp(q.a, q.c, t) : lerp(lerp(q.a, q.b, t), lerp(q.b, q.c, t), t);
    float2 along = q.line != 0u ? q.c - q.a : lerp(q.b - q.a, q.c - q.b, t);
    if (dot(along, along) < 1e-12) along = q.c - q.a;
    float2 n = float2(-along.y, along.x) * (hair / max(length(along), 1e-6));
    return float4(at + n, at - n);
}

/// The hair a slot's edges are tested across: small beside the glyph, large beside a float's step at its size.
float fontHair(FontSlot s) { return max(max(s.box.w - s.box.y, s.box.z - s.box.x), 1.0) * 2e-4; }

/// A banded slot's winding at `p`: its band's curves only.
int fontBandWinding(FontCurve* curves, uint* bandAt, uint* bandRefs, uint base, float4 box, uint n, float2 p)
{
    uint b = fontBandOf(box, n, p.y);
    uint end = bandAt[base + 4u + b];
    int w = 0;
    for (uint r = bandAt[base + 3u + b]; r < end; r++) w += fontCrossing(p, curves[bandRefs[r] & FontRefCurve]);
    return w;
}

/// Whether a curve is an edge of a banded slot's ink where it is nearest (parameter `t`): outside on one side only.
bool fontBandEdge(FontCurve* curves, uint* bandAt, uint* bandRefs, uint base, float4 box, uint n, FontCurve q, float t, float hair)
{
    float4 two = fontAcross(q, t, hair);
    return (fontBandWinding(curves, bandAt, bandRefs, base, box, n, two.xy) == 0)
        != (fontBandWinding(curves, bandAt, bandRefs, base, box, n, two.zw) == 0);
}

/// Whether the nearest curve `q` (at parameter `t`) of a point `p` whose winding is `winding` is an edge: the winding
/// across it, one more when `p` is on its right, one less on its left, is zero.
bool fontNearestIsEdge(float2 p, FontCurve q, float t, int winding)
{
    float2 at = q.line != 0u ? lerp(q.a, q.c, t) : lerp(lerp(q.a, q.b, t), lerp(q.b, q.c, t), t);
    float2 along = q.line != 0u ? q.c - q.a : lerp(q.b - q.a, q.c - q.b, t);
    if (dot(along, along) < 1e-12) along = q.c - q.a;
    float2 u = at - p;
    if (dot(u, u) < 1e-8) return true;
    float side = along.x * u.y - along.y * u.x;
    return winding + (side > 0.0 ? 1 : -1) == 0;
}

/// A banded slot's nearest curve to `p` within `best`, from band `own` outwards (each curve once), taking only edges
/// when `edges`; the distance and the curve's index and parameter, (best, -1, 0) when none is nearer.
float3 fontBandNearest(FontCurve* curves, uint* bandAt, uint* bandRefs, uint base, FontSlot s, uint n, uint own, float2 p,
    float best, bool edges)
{
    float hair = fontHair(s);
    float3 found = float3(best, -1.0, 0.0);
    uint lo = own, hi = own;
    float slack = max(s.box.w - s.box.y, 1.0) / float(n) * 2e-3;
    for (uint step = 0u; step <= FontMostBands; step++) {
        uint b = own;
        bool goUp = false;
        if (step > 0u) {
            // the nearer of the next band down and the next band up, while one is nearer than the best
            float down = lo > 0u ? p.y - fontBandFloor(s.box, n, lo) - slack : 1e30;
            float up = hi + 1u < n ? fontBandFloor(s.box, n, hi + 1u) - p.y - slack : 1e30;
            goUp = up < down;
            if (min(down, up) >= found.x) break;
            b = goUp ? hi + 1u : lo - 1u;
        }
        uint stop = bandAt[base + 4u + b];
        for (uint r = bandAt[base + 3u + b]; r < stop; r++) {
            uint ref = bandRefs[r];
            // taken already when it meets a band searched before: going up, its first band; going down, its last
            if (step > 0u && (goUp ? ((ref >> FontRefFirst) & 31u) <= hi : ((ref >> FontRefLast) & 31u) >= lo)) continue;
            FontCurve q = curves[ref & FontRefCurve];
            if (fontCurveNear(p, q) >= found.x) continue;
            float2 dt = fontCurveNearest(p, q);
            if (dt.x < found.x && (!edges || fontBandEdge(curves, bandAt, bandRefs, base, s.box, n, q, dt.y, hair)))
                found = float3(dt.x, float(ref & FontRefCurve), dt.y);
        }
        if (step > 0u) { if (goUp) hi = b; else lo = b; }
    }
    return found;
}

/// Signed distance from `p` to a cached glyph's outline, font units, negative inside, as far as `reach`: farther reads
/// as `reach` with its sign. The winding is from the pixel's own band; the nearest curve is searched from that band
/// outwards until the next band lies farther than the nearest found (or than `reach`), each curve once (bands.xs).
/// A slot not banded yet falls back to `fontDistance` over all its curves.
/// Left (measured, Tools/Bench probe): only ~25% cheaper than fontDistance on Source Sans; the own band's winding loop
/// alone costs ~8k cycles a pixel (dependent ref -> curve loads; round glyphs' y-monotonic curves span half the bands).
/// Next: a Slug-style early out on the ray (band curves sorted by max x), vertical bands for the distance search, and
/// curves copied into the band lists instead of referenced.
float fontField(FontCurve* curves, uint* bandAt, uint* bandRefs, uint slot, FontSlot s, float2 p, float reach)
{
    uint n = fontBandsOf(bandAt, slot, s);
    if (n == 0u) return clamp(fontDistance(curves, s, p), -reach, reach);
    uint base = slot * FontBandWords;
    uint own = fontBandOf(s.box, n, p.y);
    uint end = bandAt[base + 4u + own];
    int winding = 0;
    for (uint r = bandAt[base + 3u + own]; r < end; r++) winding += fontCrossing(p, curves[bandRefs[r] & FontRefCurve]);
    float3 near = fontBandNearest(curves, bandAt, bandRefs, base, s, n, own, p, reach, false);
    if (winding == 0) return near.x;
    if (near.y >= 0.0 && !fontNearestIsEdge(p, curves[uint(near.y)], near.z, winding))
        near = fontBandNearest(curves, bandAt, bandRefs, base, s, n, own, p, reach, true);
    return -near.x;
}

/// A slot's winding at `p` over all its curves.
int fontWinding(FontCurve* curves, FontSlot s, float2 p)
{
    int w = 0;
    for (uint k = 0u; k < s.count; k++) w += fontCrossing(p, curves[s.first + k]);
    return w;
}

/// Signed distance from `p` to a cached glyph's outline, font units: negative inside (nonzero winding). Exact over all
/// its curves (see the top for overlaps). `fontField` is the fast one.
public float fontDistance(FontCurve* curves, FontSlot s, float2 p)
{
    float best = 1e9, bestT = 0.0;
    uint nearest = 0u;
    int winding = 0;
    for (uint k = 0u; k < s.count; k++) {
        FontCurve q = curves[s.first + k];
        winding += fontCrossing(p, q);
        float2 dt = fontCurveNearest(p, q);
        if (dt.x < best) { best = dt.x; bestT = dt.y; nearest = k; }
    }
    if (winding == 0) return best;
    if (s.count == 0u || fontNearestIsEdge(p, curves[s.first + nearest], bestT, winding)) return -best;
    // by a seam: the nearest curve again, edges only
    float hair = fontHair(s);
    best = 1e9;
    for (uint k = 0u; k < s.count; k++) {
        FontCurve q = curves[s.first + k];
        if (fontCurveNear(p, q) >= best) continue;
        float2 dt = fontCurveNearest(p, q);
        if (dt.x >= best) continue;
        float4 two = fontAcross(q, dt.y, hair);
        if ((fontWinding(curves, s, two.xy) == 0) != (fontWinding(curves, s, two.zw) == 0)) best = dt.x;
    }
    return -best;
}
