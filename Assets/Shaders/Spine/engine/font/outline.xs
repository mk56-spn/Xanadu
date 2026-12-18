module engine.font.outline;
use engine.font.sfnt;
use engine.font.fonts;
use engine.font.variations;

// Glyph outlines from glyf, decoded on the GPU into a cache of y-monotonic quadratic curves, drawn exactly per pixel.
//
// A text system asks for a glyph by its key (font, glyph, weight) with `fontSlotOf`, which finds or claims its slot in
// a hash table with atomics and, the first time, queues it. `font_decode` (a thread a queued glyph) decodes it the same
// frame: points and flags from glyf (composites by their components, however deep they nest), everything moved by
// gvar at the key's weight, every contour's on- and off-curve points turned into quadratic curves, each split where it
// turns in y, so a ray across meets each at most once. A look then reads the slot: `fontDistance` is the signed
// distance to the outline at a point, the nonzero winding saying inside, the nearest curve (a cubic solved, or a
// segment) saying how far.

public const uint FontMostPoints = 160u;       // points a glyph has, composites' components together (maxp says 144)
public const uint FontMostContours = 24u;
public const uint FontMostDepth = 4u;          // composites nested in a glyph, itself included (maxp says 3)
public const uint FontSlots = 4096u;           // glyphs (at a weight) the cache holds; a power of two
public const uint FontQueueMost = 256u;        // glyphs decoded a frame; more wait for the next
public const uint FontMostCurves = 524288u;     // Noto Emoji alone is 228 700 curves
public const uint FontNoSlot = 0xFFFFFFFFu;

public struct FontCurve {
    float2 a;
    float2 b;
    float2 c;
    uint line;          // 1: a straight segment a..c
    uint pad;
};

/// A cached glyph: its outline's box (font units), its curves, whether it is decoded, the font's units per em.
public struct FontSlot {
    float4 box;
    uint first;
    uint count;
    uint ready;
    uint upem;
};

/// The key a glyph is cached under: font, glyph, design weight (rounded; 0 for a static font).
public uint fontKey(uint font, uint gid, float wght) { return (gid + 1u) | ((uint(round(wght)) & 1023u) << 16u) | (font << 26u); }

/// The glyph cache: its lists, kept from frame to frame. A text system asks for glyphs after font_settle, and they are
/// decoded at the start of the next frame (a glyph shows a frame after it is first asked for).
public system font_cache
    once
{
    list uint keys[4096];
    list FontSlot slots[4096];
    list uint queue[257];          // how many, then the slots to decode
    list FontCurve curves[524288];
    list uint used[4];             // curves handed out; glyphs that found no room
}

/// The slot glyph `key` is cached in, claiming and queueing it the first time; FontNoSlot when the table is full or the
/// frame's queue is (it is asked again next frame).
public uint fontSlotOf(uint* keys, uint* queue, uint key)
{
    uint h = (key * 0x9E3779B1u) >> 20u;
    for (uint probe = 0u; probe < 32u; probe++) {
        uint slot = (h + probe) & (FontSlots - 1u);
        uint prev;
        InterlockedCompareExchange(keys[slot], 0u, key, prev);
        if (prev == key) return slot;
        if (prev == 0u) {
            uint n;
            InterlockedAdd(queue[0], 1u, n);
            if (n < FontQueueMost) { queue[1u + n] = slot; return slot; }
            InterlockedExchange(keys[slot], 0u, prev);
            return FontNoSlot;
        }
    }
    return FontNoSlot;
}

bool fontOn(uint on[6], uint i) { return ((on[i >> 5u] >> (i & 31u)) & 1u) != 0u; }

/// A simple glyph's points into pts from `base`, each on-curve bit into `on`, its contours' last points into `ends`
/// from `contours`, moved by its variations; the points it added.
uint fontSimple(uint* f, FontFace face, uint gid, float4 coords, uint base, inout float2 pts[164], inout uint on[6],
    inout uint ends[24], inout uint contours)
{
    uint2 data = fontGlyphData(f, face, gid);
    if (data.y < 10u) return 0u;
    int n = fontI16(f, data.x);
    if (n <= 0 || contours + uint(n) > FontMostContours) return 0u;
    uint at = data.x + 10u;
    uint count = fontU16(f, at + 2u * uint(n - 1)) + 1u;
    if (base + count + 4u > 164u) return 0u;
    uint ownEnds[24];
    for (uint c = 0u; c < uint(n); c++) ownEnds[c] = fontU16(f, at + 2u * c);
    at += 2u * uint(n);
    at += 2u + fontU16(f, at);
    // flags, each perhaps repeated; then how long the x array is, so x and y read side by side
    uint flagsAt = at, xBytes = 0u, p = 0u;
    while (p < count) {
        uint fl = fontU8(f, at++);
        uint times = 1u;
        if ((fl & 8u) != 0u) times += fontU8(f, at++);
        uint each = (fl & 2u) != 0u ? 1u : (fl & 16u) != 0u ? 0u : 2u;
        xBytes += each * times;
        p += times;
    }
    uint xAt = at, yAt = at + xBytes;
    uint fAt = flagsAt, repeat = 0u, fl = 0u;
    int x = 0, y = 0;
    for (uint i = 0u; i < count; i++) {
        if (repeat == 0u) {
            fl = fontU8(f, fAt++);
            if ((fl & 8u) != 0u) repeat = fontU8(f, fAt++) + 1u; else repeat = 1u;
        }
        repeat--;
        if ((fl & 2u) != 0u) { int d = int(fontU8(f, xAt++)); x += (fl & 16u) != 0u ? d : -d; }
        else if ((fl & 16u) == 0u) { x += fontI16(f, xAt); xAt += 2u; }
        if ((fl & 4u) != 0u) { int d = int(fontU8(f, yAt++)); y += (fl & 32u) != 0u ? d : -d; }
        else if ((fl & 32u) == 0u) { y += fontI16(f, yAt); yAt += 2u; }
        uint k = base + i;
        pts[k] = float2(float(x), float(y));
        if ((fl & 1u) != 0u) on[k >> 5u] |= 1u << (k & 31u); else on[k >> 5u] &= ~(1u << (k & 31u));
    }
    // the phantom points: the origin and the advance, then the top and bottom
    int2 m = fontMetrics(f, face, gid);
    float xMin = float(fontI16(f, data.x + 2u));
    pts[base + count] = float2(xMin - float(m.y), 0.0);
    pts[base + count + 1u] = float2(xMin - float(m.y) + float(m.x), 0.0);
    pts[base + count + 2u] = float2(0.0, 0.0);
    pts[base + count + 3u] = float2(0.0, 0.0);
    // variations move the glyph's own points, numbered from 0 at base
    fontVary(f, face, gid, coords, base, count, uint(n), ownEnds, pts);
    for (uint c = 0u; c < uint(n); c++) ends[contours + c] = base + ownEnds[c];
    contours += uint(n);
    return count;
}

/// A point through a component's transform (xx, xy, yx, yy), then its offset.
float2 fontPlace(float4 m, float2 o, float2 p) { return float2(p.x * m.x + p.y * m.z, p.x * m.y + p.y * m.w) + o; }

/// A glyph's outline, composites flattened however deep they nest (up to FontMostDepth composites): its point count.
/// The composites still open sit on a small stack, each with where its next component record is and the transform
/// from its space to the glyph's; a component's offset moves by the composite's own variations (gvar numbers a
/// composite's points by component).
uint fontOutline(uint* f, FontFace face, uint gid, float4 coords, inout float2 pts[164], inout uint on[6],
    inout uint ends[24], inout uint contours)
{
    uint2 data = fontGlyphData(f, face, gid);
    contours = 0u;
    if (data.y < 10u) return 0u;
    if (fontI16(f, data.x) >= 0) return fontSimple(f, face, gid, coords, 0u, pts, on, ends, contours);
    uint stackAt[FontMostDepth];        // the next component record, 0 once the last is read
    uint stackGid[FontMostDepth];
    uint stackPart[FontMostDepth];      // the next component's number
    float4 stackM[FontMostDepth];
    float2 stackO[FontMostDepth];
    stackAt[0] = data.x + 10u; stackGid[0] = gid; stackPart[0] = 0u;
    stackM[0] = float4(1.0, 0.0, 0.0, 1.0); stackO[0] = float2(0.0, 0.0);
    uint depth = 1u, total = 0u;
    for (uint step = 0u; step < 64u && depth > 0u; step++) {
        uint d = depth - 1u;
        uint at = stackAt[d];
        if (at == 0u) { depth--; continue; }
        uint flags = fontU16(f, at), child = fontU16(f, at + 2u);
        at += 4u;
        float2 offset;
        if ((flags & 1u) != 0u) {
            offset = (flags & 2u) != 0u ? float2(float(fontI16(f, at)), float(fontI16(f, at + 2u))) : float2(0.0, 0.0); at += 4u;
        } else {
            offset = (flags & 2u) != 0u ? float2(float(fontI8(f, at)), float(fontI8(f, at + 1u))) : float2(0.0, 0.0); at += 2u;
        }
        float4 m = float4(1.0, 0.0, 0.0, 1.0);
        if ((flags & 8u) != 0u) { m.x = fontF2Dot14(f, at); m.w = m.x; at += 2u; }
        else if ((flags & 0x40u) != 0u) { m.x = fontF2Dot14(f, at); m.w = fontF2Dot14(f, at + 2u); at += 4u; }
        else if ((flags & 0x80u) != 0u) { m = float4(fontF2Dot14(f, at), fontF2Dot14(f, at + 2u), fontF2Dot14(f, at + 4u), fontF2Dot14(f, at + 6u)); at += 8u; }
        stackAt[d] = (flags & 0x20u) != 0u ? at : 0u;
        offset += fontVaryPoint(f, face, stackGid[d], coords, stackPart[d]);
        stackPart[d]++;
        // the component's transform to the glyph's space: its own, then its composite's
        float4 pm = stackM[d];
        float4 cm = float4(m.x * pm.x + m.y * pm.z, m.x * pm.y + m.y * pm.w, m.z * pm.x + m.w * pm.z, m.z * pm.y + m.w * pm.w);
        float2 co = fontPlace(pm, stackO[d], offset);
        uint2 cd = fontGlyphData(f, face, child);
        if (cd.y < 10u) continue;
        if (fontI16(f, cd.x) < 0) {
            if (depth < FontMostDepth) {
                stackAt[depth] = cd.x + 10u; stackGid[depth] = child; stackPart[depth] = 0u;
                stackM[depth] = cm; stackO[depth] = co;
                depth++;
            }
            continue;
        }
        uint added = fontSimple(f, face, child, coords, total, pts, on, ends, contours);
        for (uint i = total; i < total + added; i++) pts[i] = fontPlace(cm, co, pts[i]);
        total += added;
    }
    return total;
}

/// Counts a curve and, when `write`, puts it at out[first + n]; a quadratic is split where it turns in y.
void fontPut(FontCurve* out, uint first, bool write, inout uint n, float2 a, float2 b, float2 c, uint line)
{
    if (all(a == c) && (line != 0u || all(a == b))) return;
    float den = a.y - 2.0 * b.y + c.y;
    float t = line == 0u && abs(den) > 1e-6 ? (a.y - b.y) / den : -1.0;
    if (t > 1e-4 && t < 1.0 - 1e-4) {
        float2 ab = lerp(a, b, t), bc = lerp(b, c, t), m = lerp(ab, bc, t);
        if (write && first + n + 1u < FontMostCurves) {
            FontCurve q; q.a = a; q.b = ab; q.c = m; q.line = 0u; q.pad = 0u; out[first + n] = q;
            q.a = m; q.b = bc; q.c = c; out[first + n + 1u] = q;
        }
        n += 2u;
        return;
    }
    if (write && first + n < FontMostCurves) {
        FontCurve q; q.a = a; q.b = b; q.c = c; q.line = line; q.pad = 0u; out[first + n] = q;
    }
    n += 1u;
}

/// Every contour's curves, counted, and written from `first` when `write`.
uint fontCurves(FontCurve* out, uint first, bool write, float2 pts[164], uint on[6], uint ends[24], uint contours)
{
    uint n = 0u, s = 0u;
    for (uint c = 0u; c < contours; c++) {
        uint e = ends[c];
        if (e < s || e >= FontMostPoints) break;
        uint count = e - s + 1u;
        uint firstOn = count;
        for (uint j = 0u; j < count; j++) if (fontOn(on, s + j)) { firstOn = j; break; }
        float2 start;
        uint from;
        if (firstOn < count) { start = pts[s + firstOn]; from = firstOn + 1u; }
        else { start = (pts[s] + pts[e]) * 0.5; firstOn = 0u; from = 0u; }
        float2 cur = start, ctrl = start;
        bool pending = false;
        for (uint j = from; j < from + count - (from > 0u ? 1u : 0u); j++) {
            uint k = s + j % count;
            float2 pt = pts[k];
            if (fontOn(on, k)) {
                if (pending) fontPut(out, first, write, n, cur, ctrl, pt, 0u);
                else fontPut(out, first, write, n, cur, (cur + pt) * 0.5, pt, 1u);
                cur = pt;
                pending = false;
            } else {
                if (pending) {
                    float2 m = (ctrl + pt) * 0.5;
                    fontPut(out, first, write, n, cur, ctrl, m, 0u);
                    cur = m;
                }
                ctrl = pt;
                pending = true;
            }
        }
        if (pending) fontPut(out, first, write, n, cur, ctrl, start, 0u);
        else fontPut(out, first, write, n, cur, (cur + start) * 0.5, start, 1u);
        s = e + 1u;
    }
    return n;
}

