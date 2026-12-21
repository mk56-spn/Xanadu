module engine.font.variations;
using engine.font.sfnt;

// Font variations (OpenType Font Variations): fvar's axes, avar's remapping, gvar's outline deltas and HVAR's advance
// deltas, read on the GPU. Coordinates are normalised, -1..1 an axis, 0 the default instance; up to four axes (an axis
// past the fourth stays at its default).

public const uint FontMostAxes = 4u;

/// The normalised coordinates of a design weight (the wght axis; every other axis at its default), avar applied.
public float4 fontCoords(uint* f, FontFace face, float wght)
{
    float4 c = float4(0.0, 0.0, 0.0, 0.0);
    if (face.fvar == 0u) return c;
    uint axes = fontU16(f, face.fvar + 4u) + face.fvar;
    uint size = fontU16(f, face.fvar + 10u);
    for (uint a = 0u; a < min(face.axes, FontMostAxes); a++) {
        uint rec = axes + a * size;
        if (fontU32(f, rec) != 0x77676874u) continue;   // 'wght'
        float lo = fontFixed(f, rec + 4u), def = fontFixed(f, rec + 8u), hi = fontFixed(f, rec + 12u);
        float v = clamp(wght, lo, hi);
        c[a] = v < def ? (v - def) / max(def - lo, 1e-3) : (v - def) / max(hi - def, 1e-3);
    }
    if (face.avar == 0u) return c;
    // avar: a segment map an axis, in axis order, each a run of (from, to) pairs rising in `from`
    uint at = face.avar + 8u;
    uint maps = min(fontU16(f, face.avar + 6u), face.axes);
    for (uint a = 0u; a < maps; a++) {
        uint n = fontU16(f, at);
        if (a < FontMostAxes && n > 0u) {
            float v = c[a];
            float prevFrom = fontF2Dot14(f, at + 2u), prevTo = fontF2Dot14(f, at + 4u);
            float mapped = v + prevTo - prevFrom;
            if (v > prevFrom) {
                bool found = false;
                for (uint k = 1u; k < n; k++) {
                    float from = fontF2Dot14(f, at + 2u + 4u * k), to = fontF2Dot14(f, at + 4u + 4u * k);
                    if (v <= from) {
                        mapped = from > prevFrom ? prevTo + (v - prevFrom) * (to - prevTo) / (from - prevFrom) : to;
                        found = true;
                        break;
                    }
                    prevFrom = from; prevTo = to;
                }
                if (!found) mapped = v + prevTo - prevFrom;
            }
            c[a] = mapped;
        }
        at += 2u + 4u * n;
    }
    return c;
}

/// How much one axis lets a region count at coordinate `v`: 1 at the peak, falling to 0 at its start and end. An axis
/// the region doesn't name (peak 0) or names wrongly counts fully.
float fontAxisScalar(float start, float peak, float end, float v)
{
    if (peak == 0.0 || start > peak || peak > end || (start < 0.0 && end > 0.0) || v == peak) return 1.0;
    if (v <= start || v >= end) return 0.0;
    return v < peak ? (v - start) / (peak - start) : (end - v) / (end - peak);
}

/// A run-length stream in gvar: packed point numbers (each a step from the last) or packed deltas.
struct FontRun {
    uint at;
    uint left;      // values left in the run
    uint kind;      // points: 1 bytes, 2 words; deltas: 0 zeros, 1 bytes, 2 words
    uint value;     // points: the last point number
};

FontRun fontRunAt(uint at) { FontRun r; r.at = at; r.left = 0u; r.kind = 0u; r.value = 0u; return r; }

/// The next point number of a packed list.
uint fontPointNext(uint* f, inout FontRun r)
{
    if (r.left == 0u) {
        uint c = fontU8(f, r.at);
        r.at += 1u;
        r.left = (c & 0x7Fu) + 1u;
        r.kind = (c & 0x80u) != 0u ? 2u : 1u;
    }
    r.left--;
    if (r.kind == 2u) { r.value += fontU16(f, r.at); r.at += 2u; }
    else { r.value += fontU8(f, r.at); r.at += 1u; }
    return r.value;
}

/// The next delta of a packed list.
int fontDeltaNext(uint* f, inout FontRun r)
{
    if (r.left == 0u) {
        uint c = fontU8(f, r.at);
        r.at += 1u;
        r.left = (c & 0x3Fu) + 1u;
        r.kind = (c & 0x80u) != 0u ? 0u : (c & 0x40u) != 0u ? 2u : 1u;
    }
    r.left--;
    if (r.kind == 0u) return 0;
    if (r.kind == 1u) { int d = fontI8(f, r.at); r.at += 1u; return d; }
    int d = fontI16(f, r.at);
    r.at += 2u;
    return d;
}

/// Packed point numbers at `at`: how many (0: every point) and where their runs start.
uint2 fontPointsHead(uint* f, uint at)
{
    uint b = fontU8(f, at);
    if ((b & 0x80u) != 0u) return uint2(((b & 0x7Fu) << 8u) | fontU8(f, at + 1u), at + 2u);
    return uint2(b, at + 1u);
}

/// Where packed point numbers at `at` end.
uint fontPointsEnd(uint* f, uint at)
{
    uint2 head = fontPointsHead(f, at);
    uint p = head.y;
    for (uint k = 0u; k < head.x;) {
        uint c = fontU8(f, p);
        uint run = (c & 0x7Fu) + 1u;
        p += 1u + run * ((c & 0x80u) != 0u ? 2u : 1u);
        k += run;
    }
    return p;
}

/// Where `n` packed deltas at `at` end (the y deltas follow the x ones).
uint fontDeltasEnd(uint* f, uint at, uint n)
{
    uint p = at;
    for (uint k = 0u; k < n;) {
        uint c = fontU8(f, p);
        uint run = (c & 0x3Fu) + 1u;
        p += 1u + ((c & 0x80u) != 0u ? 0u : run * ((c & 0x40u) != 0u ? 2u : 1u));
        k += run;
    }
    return p;
}

/// A walk over a glyph's tuple variations in gvar; `fontTupleNext` steps it to the next tuple that counts at the
/// coordinates, leaving its scalar, its point numbers and its deltas.
struct FontTuples {
    uint axes;
    uint sharedTuples;  // gvar's shared peaks
    uint left;          // tuples not yet read
    uint header;        // the next tuple's header
    uint serial;        // the next tuple's data
    uint sharedPoints;  // the glyph's shared point numbers
    float scalar;
    uint points;        // this tuple's point numbers
    uint deltas;        // this tuple's x deltas
};

/// The walk over glyph `gid`'s tuples (none when the font has no gvar or the glyph doesn't vary).
FontTuples fontTuples(uint* f, FontFace face, uint gid)
{
    FontTuples w;
    w.left = 0u; w.axes = 0u; w.sharedTuples = 0u; w.header = 0u; w.serial = 0u; w.sharedPoints = 0u;
    w.scalar = 0.0; w.points = 0u; w.deltas = 0u;
    uint g = face.gvar;
    if (g == 0u || gid >= fontU16(f, g + 12u)) return w;
    uint a, b;
    if ((fontU16(f, g + 14u) & 1u) != 0u) { a = fontU32(f, g + 20u + 4u * gid); b = fontU32(f, g + 24u + 4u * gid); }
    else { a = fontU16(f, g + 20u + 2u * gid) * 2u; b = fontU16(f, g + 22u + 2u * gid) * 2u; }
    if (b <= a) return w;
    uint data = g + fontU32(f, g + 16u) + a;
    uint count = fontU16(f, data);
    w.axes = fontU16(f, g + 4u);
    w.sharedTuples = g + fontU32(f, g + 8u);
    w.left = count & 0x0FFFu;
    w.header = data + 4u;
    w.serial = data + fontU16(f, data + 2u);
    w.sharedPoints = w.serial;
    if ((count & 0x8000u) != 0u) w.serial = fontPointsEnd(f, w.serial);
    return w;
}

/// Steps to the next tuple that counts at `coords`; false when none is left.
bool fontTupleNext(uint* f, inout FontTuples w, float4 coords)
{
    while (w.left > 0u) {
        w.left--;
        uint size = fontU16(f, w.header), index = fontU16(f, w.header + 2u);
        bool embedded = (index & 0x8000u) != 0u, between = (index & 0x4000u) != 0u;
        uint peak = embedded ? w.header + 4u : w.sharedTuples + 2u * w.axes * (index & 0x0FFFu);
        uint region = w.header + 4u + (embedded ? 2u * w.axes : 0u);
        float s = 1.0;
        for (uint a = 0u; a < w.axes && s != 0.0; a++) {
            float p = fontF2Dot14(f, peak + 2u * a);
            float lo = between ? fontF2Dot14(f, region + 2u * a) : min(p, 0.0);
            float hi = between ? fontF2Dot14(f, region + 2u * w.axes + 2u * a) : max(p, 0.0);
            s *= fontAxisScalar(lo, p, hi, a < FontMostAxes ? coords[a] : 0.0);
        }
        uint serial = w.serial;
        w.serial += size;
        w.header = region + (between ? 4u * w.axes : 0u);
        if (s == 0.0) continue;
        w.scalar = s;
        bool own = (index & 0x2000u) != 0u;
        w.points = own ? serial : w.sharedPoints;
        w.deltas = own ? fontPointsEnd(f, serial) : serial;
        return true;
    }
    return false;
}

/// How many points gvar numbers for a glyph, phantoms not included: a simple glyph's points, a composite's components.
uint fontGlyphPoints(uint* f, FontFace face, uint gid)
{
    uint2 data = fontGlyphData(f, face, gid);
    if (data.y < 10u) return 0u;
    int n = fontI16(f, data.x);
    if (n == 0) return 0u;
    if (n > 0) return fontU16(f, data.x + 10u + 2u * uint(n - 1)) + 1u;
    uint at = data.x + 10u, parts = 0u;
    for (uint part = 0u; part < 64u; part++) {
        uint flags = fontU16(f, at);
        parts++;
        at += 4u + ((flags & 1u) != 0u ? 4u : 2u);
        at += (flags & 8u) != 0u ? 2u : (flags & 0x40u) != 0u ? 4u : (flags & 0x80u) != 0u ? 8u : 0u;
        if ((flags & 0x20u) == 0u) break;
    }
    return parts;
}

/// One point's move at `coords`, untouched points not inferred: a composite's component (its offset) or a phantom.
public float2 fontVaryPoint(uint* f, FontFace face, uint gid, float4 coords, uint which)
{
    float2 sum = float2(0.0, 0.0);
    FontTuples w = fontTuples(f, face, gid);
    if (w.left == 0u) return sum;
    uint total = fontGlyphPoints(f, face, gid) + 4u;
    while (fontTupleNext(f, w, coords)) {
        uint2 head = fontPointsHead(f, w.points);
        bool every = head.x == 0u;
        uint n = every ? total : head.x;
        FontRun ps = fontRunAt(head.y), xs = fontRunAt(w.deltas), ys = fontRunAt(fontDeltasEnd(f, w.deltas, n));
        for (uint k = 0u; k < n; k++) {
            uint p = every ? k : fontPointNext(f, ps);
            int dx = fontDeltaNext(f, xs), dy = fontDeltaNext(f, ys);
            if (p == which) { sum += float2(float(dx), float(dy)) * w.scalar; break; }
        }
    }
    return sum;
}

bool fontTouched(uint t[6], uint i) { return ((t[i >> 5u] >> (i & 31u)) & 1u) != 0u; }

/// A delta for an untouched coordinate `c` between two touched ones (c1 moved by d1, c2 by d2): interpolated between
/// them, or the nearer one's beyond them.
float fontInfer(float c, float c1, float c2, float d1, float d2)
{
    if (c1 == c2) return d1 == d2 ? d1 : 0.0;
    if (c1 > c2) { float t = c1; c1 = c2; c2 = t; t = d1; d1 = d2; d2 = t; }
    if (c <= c1) return d1;
    if (c >= c2) return d2;
    return d1 + (c - c1) * (d2 - d1) / (c2 - c1);
}

/// Moves a simple glyph's points pts[base ..] (its four phantom points after them) by gvar's deltas at `coords`.
/// `count` counts the outline's points, phantoms not included; `ends` holds each contour's last point, from 0.
/// A tuple that leaves points out has their deltas inferred along each contour from the touched points around them.
public void fontVary(uint* f, FontFace face, uint gid, float4 coords, uint base, uint count, uint contours,
    uint ends[24], inout float2 pts[164])
{
    FontTuples w = fontTuples(f, face, gid);
    if (w.left == 0u) return;
    uint total = count + 4u;
    if (base + total > 164u) return;
    float2 orig[164];
    for (uint i = 0u; i < total; i++) orig[i] = pts[base + i];
    float2 d[164];
    uint touched[6];
    while (fontTupleNext(f, w, coords)) {
        for (uint i = 0u; i < total; i++) d[i] = float2(0.0, 0.0);
        for (uint k = 0u; k < 6u; k++) touched[k] = 0u;
        uint2 head = fontPointsHead(f, w.points);
        bool every = head.x == 0u;
        uint n = every ? total : head.x;
        FontRun ps = fontRunAt(head.y), xs = fontRunAt(w.deltas), ys = fontRunAt(fontDeltasEnd(f, w.deltas, n));
        for (uint k = 0u; k < n; k++) {
            uint p = every ? k : fontPointNext(f, ps);
            int dx = fontDeltaNext(f, xs), dy = fontDeltaNext(f, ys);
            if (p < total) { d[p] = float2(float(dx), float(dy)); touched[p >> 5u] |= 1u << (p & 31u); }
        }
        // the untouched points of each contour, from the touched points either side of them
        uint s = 0u;
        for (uint c = 0u; c < contours && !every; c++) {
            uint e = ends[c];
            if (e < s || e >= count) break;
            uint len = e - s + 1u;
            uint first = len;
            for (uint j = 0u; j < len; j++) if (fontTouched(touched, s + j)) { first = j; break; }
            if (first < len) {
                uint cur = first;
                for (uint guard = 0u; guard < len; guard++) {
                    uint next = cur;
                    for (uint k = 1u; k < len; k++) {
                        uint j = (cur + k) % len;
                        if (fontTouched(touched, s + j)) { next = j; break; }
                    }
                    if (next == cur) {
                        for (uint j = 0u; j < len; j++) d[s + j] = d[s + cur];
                        break;
                    }
                    float2 o1 = orig[s + cur], o2 = orig[s + next], d1 = d[s + cur], d2 = d[s + next];
                    for (uint j = (cur + 1u) % len; j != next; j = (j + 1u) % len) {
                        float2 o = orig[s + j];
                        d[s + j] = float2(fontInfer(o.x, o1.x, o2.x, d1.x, d2.x), fontInfer(o.y, o1.y, o2.y, d1.y, d2.y));
                    }
                    cur = next;
                    if (cur == first) break;
                }
            }
            s = e + 1u;
        }
        for (uint i = 0u; i < total; i++) pts[base + i] += d[i] * w.scalar;
    }
}

/// A glyph's advance change at `coords`, font units: HVAR's deltas, or, for a font without HVAR, how far gvar moves
/// the advance's phantom point from the origin's.
public float fontVaryAdvance(uint* f, FontFace face, uint gid, float4 coords)
{
    uint h = face.hvar;
    if (h == 0u) {
        uint n = fontGlyphPoints(f, face, gid);
        return fontVaryPoint(f, face, gid, coords, n + 1u).x - fontVaryPoint(f, face, gid, coords, n).x;
    }
    uint store = h + fontU32(f, h + 4u);
    uint map = fontU32(f, h + 8u);
    uint outer = 0u, inner = gid;
    if (map != 0u) {
        // a DeltaSetIndexMap: an entry a glyph (the last one for every glyph past the end), outer and inner packed
        uint m = h + map;
        uint format = fontU8(f, m), entry = fontU8(f, m + 1u);
        uint count = format == 1u ? fontU32(f, m + 2u) : fontU16(f, m + 2u);
        if (count == 0u) return 0.0;
        uint at = m + (format == 1u ? 6u : 4u);
        uint size = ((entry & 0x30u) >> 4u) + 1u, bits = (entry & 0x0Fu) + 1u;
        uint i = min(gid, count - 1u);
        uint e = 0u;
        for (uint k = 0u; k < size; k++) e = (e << 8u) | fontU8(f, at + size * i + k);
        outer = e >> bits;
        inner = e & ((1u << bits) - 1u);
    }
    if (outer >= fontU16(f, store + 6u)) return 0.0;
    uint regions = store + fontU32(f, store + 2u);
    uint axes = fontU16(f, regions), regionCount = fontU16(f, regions + 2u);
    uint data = store + fontU32(f, store + 8u + 4u * outer);
    uint items = fontU16(f, data), wordCount = fontU16(f, data + 2u), used = fontU16(f, data + 4u);
    if (inner >= items) return 0.0;
    bool longRows = (wordCount & 0x8000u) != 0u;
    uint words = wordCount & 0x7FFFu;
    uint wide = longRows ? 4u : 2u, narrow = longRows ? 2u : 1u;
    uint at = data + 6u + 2u * used + (words * wide + (used - words) * narrow) * inner;
    float total = 0.0;
    for (uint r = 0u; r < used; r++) {
        int delta;
        if (r < words) { delta = longRows ? int(fontU32(f, at)) : fontI16(f, at); at += wide; }
        else { delta = longRows ? fontI16(f, at) : fontI8(f, at); at += narrow; }
        uint region = fontU16(f, data + 6u + 2u * r);
        if (region >= regionCount) continue;
        uint rec = regions + 4u + 6u * axes * region;
        float s = 1.0;
        for (uint a = 0u; a < axes && s != 0.0; a++)
            s *= fontAxisScalar(fontF2Dot14(f, rec + 6u * a), fontF2Dot14(f, rec + 6u * a + 2u), fontF2Dot14(f, rec + 6u * a + 4u),
                a < FontMostAxes ? coords[a] : 0.0);
        total += s * float(delta);
    }
    return total;
}
