module engine.font.field;
using engine.font.outline;
using engine.font.cache;

// The signed distance from a point to a cached glyph's outline, per pixel, from the curves in its bands. Inside is the
// nonzero winding of a ray to +x (every curve is y-monotonic, so it meets the ray at most once); how far is the nearest
// curve, a quadratic's nearest point found by solving its cubic.
//
// Contours may overlap (variable fonts keep them, emoji fonts draw with them): a curve inside another contour is no edge,
// and the distance to it would draw a seam through the ink. Outside the ink the nearest curve is always an edge. Inside,
// the nearest curve is checked: nothing lies between the point and it, so the winding just this side of it is the point's
// own, and just across it one more or one less; it is an edge when across is zero. Only when it is not is the search run
// again, taking a curve only where a hair across it is outside.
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

/// The winding at `p` from its band's curves only.
int windingAt(FontCurve* curves, uint* bands, GlyphSlot* s, float2 p)
{
    uint b = bandOf(s->box, s->bands, p.y);
    uint end = s->bandStart[b + 1];
    int w = 0;
    for (uint r = s->bandStart[b]; r < end; r++) w += fontCrossing(p, curves[bands[r] & BandCurve]);
    return w;
}

/// The nearest curve to `p` within `best`, searched from band `own` outwards (each curve once), taking only edges when
/// `edges`: the distance, the curve's index (-1 for none) and its parameter.
float3 nearestCurve(FontCurve* curves, uint* bands, GlyphSlot* s, uint own, float2 p, float best, bool edges)
{
    float4 box = s->box;
    uint n = s->bands;
    float hair = max(max(box.w - box.y, box.z - box.x), 1) * 2e-4;
    float3 found = float3(best, -1, 0);
    uint lo = own, hi = own;
    float slack = max(box.w - box.y, 1) / float(n) * 2e-3;
    for (uint step = 0; step <= MostBands; step++) {
        uint b = own;
        bool goUp = false;
        if (step > 0) {
            // The nearer of the next band down and the next band up, while one is nearer than the best.
            float down = lo > 0 ? p.y - bandFloor(box, n, lo) - slack : 1e30;
            float up = hi + 1 < n ? bandFloor(box, n, hi + 1) - p.y - slack : 1e30;
            goUp = up < down;
            if (min(down, up) >= found.x) break;
            b = goUp ? hi + 1 : lo - 1;
        }
        uint stop = s->bandStart[b + 1];
        for (uint r = s->bandStart[b]; r < stop; r++) {
            uint entry = bands[r];
            // Taken already when it meets a band searched before: going up, its first band; going down, its last.
            if (step > 0 && (goUp ? ((entry >> BandFirstShift) & 31) <= hi : ((entry >> BandLastShift) & 31) >= lo)) continue;
            FontCurve q = curves[entry & BandCurve];
            if (fontCurveNear(p, q) >= found.x) continue;
            float2 dt = fontCurveNearest(p, q);
            if (dt.x >= found.x) continue;
            if (edges) {
                float4 two = fontAcross(q, dt.y, hair);
                if ((windingAt(curves, bands, s, two.xy) == 0) == (windingAt(curves, bands, s, two.zw) == 0)) continue;
            }
            found = float3(dt.x, float(entry & BandCurve), dt.y);
        }
        if (step > 0) { if (goUp) hi = b; else lo = b; }
    }
    return found;
}

/// The signed distance from `p` to a cached glyph's outline in font units, negative inside, as far as `reach`: farther
/// reads as `reach` with its sign.
public float glyphDistance(FontCurve* curves, uint* bands, GlyphSlot* s, float2 p, float reach)
{
    if (s->count == 0) return reach;
    uint own = bandOf(s->box, s->bands, p.y);
    int winding = windingAt(curves, bands, s, p);
    float3 near = nearestCurve(curves, bands, s, own, p, reach, false);
    if (winding == 0) return near.x;
    if (near.y >= 0 && !fontNearestIsEdge(p, curves[uint(near.y)], near.z, winding))
        near = nearestCurve(curves, bands, s, own, p, reach, true);
    return -near.x;
}

/// Bakes pending glyph distance fields, up to MostFieldWords per frame. Call right after cache.DecodeGlyphs().
public void BakeGlyphFields()
{
    if (GlyphCache.bakeHead < GlyphCache.bakeCount) {
        PlanFieldBake();
        BakeNewFields();
        FinishFieldBake();
        AdvanceFieldBake();
    }
}

void PlanFieldBake()
{
    uint head = GlyphCache.bakeHead;
    uint tail = GlyphCache.bakeCount;
    uint off = GlyphCache.bakeJobOffset;
    uint total = 0;
    uint j = head;
    uint nextHead = head;
    uint nextOff = off;
    bool advancing = true;
    while (j < tail && total < MostFieldWords) {
        BakeJob* jb = glyphBakeJobs.slot(0) + j;
        uint rem = jb->count - off;
        uint take = min(rem, MostFieldWords - total);
        jb->start = total;
        jb->end = total + take;
        jb->batchOffset = off;
        jb->done = off + take;
        total += take;
        if (jb->done < jb->count) {
            if (advancing) { nextHead = j; nextOff = jb->done; advancing = false; }
        } else if (advancing) {
            nextHead = j + 1;
            nextOff = 0;
        }
        j++;
        off = 0;
    }
    if (advancing) { nextHead = j; nextOff = 0; }
    GlyphCache.bakeFrom = head;
    GlyphCache.bakeJobCount = j - head;
    GlyphCache.bakeTexels = total;
    GlyphCache.bakeNextHead = nextHead;
    GlyphCache.bakeNextOffset = nextOff;
}

uint bakeFieldByte(FontCurve* curves, uint* bands, GlyphSlot* s, float2 p, float units, float far)
{
    float d = glyphDistance(curves, bands, s, p, far) / units;
    float v = saturate(0.5 - d / (2 * FieldSpread));
    return uint(clamp(round(v * 255.0), 0.0, 255.0));
}

[Threads(GlyphCache.bakeTexels)]
void BakeNewFields(uint i)
{
    uint lo = GlyphCache.bakeFrom;
    uint hi = lo + GlyphCache.bakeJobCount - 1;
    BakeJob* jobs = glyphBakeJobs.slot(0);
    while (lo < hi) {
        uint mid = (lo + hi) >> 1;
        if (i >= jobs[mid].end) lo = mid + 1;
        else hi = mid;
    }
    BakeJob jb = jobs[lo];
    uint local = jb.batchOffset + (i - jb.start);
    uint x = local % jb.w;
    uint y = local / jb.w;
    GlyphSlot* s = glyphSlots.slot(0) + jb.slot;
    FontCurve* curves = glyphCurves.slot(0);
    uint* bands = glyphBands.slot(0);
    float units = float(s->upem) / FieldEm;
    float far = (FieldSpread + 1.0) * units;
    float2 origin = fieldOrigin(s->box, s->upem);
    float2 p00 = (origin + float2(float(x), float(y))) * units;
    uint b00 = bakeFieldByte(curves, bands, s, p00, units, far);
    uint b10 = bakeFieldByte(curves, bands, s, p00 + float2(units, 0), units, far);
    uint b01 = bakeFieldByte(curves, bands, s, p00 + float2(0, units), units, far);
    uint b11 = bakeFieldByte(curves, bands, s, p00 + float2(units, units), units, far);
    glyphFields[jb.fieldAt + local] = b00 | (b10 << 8) | (b01 << 16) | (b11 << 24);
}

[Threads(GlyphCache.bakeJobCount)]
void FinishFieldBake(uint i)
{
    BakeJob* jb = glyphBakeJobs.slot(0) + (GlyphCache.bakeFrom + i);
    if (jb->done < jb->count) return;
    GlyphSlot* s = glyphSlots.slot(0) + jb->slot;
    s->fieldAt = jb->fieldAt;
    s->fieldSize = jb->w | (jb->h << 16);
}

void AdvanceFieldBake()
{
    GlyphCache.bakeHead = GlyphCache.bakeNextHead;
    GlyphCache.bakeJobOffset = GlyphCache.bakeNextOffset;
    if (GlyphCache.bakeHead >= GlyphCache.bakeCount) {
        GlyphCache.bakeHead = 0;
        GlyphCache.bakeCount = 0;
        GlyphCache.bakeJobOffset = 0;
    }
    GlyphCache.bakeTexels = 0;
    GlyphCache.bakeJobCount = 0;
}
