module engine.font.stream;
using engine.font.sfnt;
using engine.font.outline;

// Glyphs of any size, decoded from glyf by streaming: no point arrays. engine.font.outline keeps a glyph's points in local
// arrays of 164, which Noto Emoji (up to 2479 points, 98 contours), Noto Sans Symbols 2 (1211 points) and JetBrains Mono
// (440 points, 110 contours) overflow. Here a simple glyph is read with three cursors (flags with their repeats, x, y),
// a point at a time, and each contour is turned into curves as its points arrive, keeping only its first point, the pen,
// the pending off-curve point and, when the contour starts off-curve, its first segment, closed once its last point is
// known. Composites go through a small explicit stack of open composites (where the next component record is, and the
// transform to the glyph's space), never recursion. The curves are those engine.font.outline makes (fontPut: quadratics split
// where they turn in y, the same FontCurve), counted in one pass and written in a second.
//
// No variations: the fonts that need this have no gvar. A variable font's glyphs go through engine.font.outline.
//
// Checked against fontTools (every glyph of Noto Emoji, Noto Sans Symbols 2, JetBrains Mono and Source Sans 3's
// default instance: the decoded points equal glyf's coordinates, the curves equal fontTools' drawing split the same
// way).

public const uint FontStreamDepth = 4u;        // composites open at once, the glyph itself included (Noto Emoji: 2)
public const uint FontStreamSteps = 256u;      // component records read for one glyph

/// A simple glyph's curves, each point through the transform (m, o), counted from `n` and, when `write`, written from
/// out[first + n]; the count after it.
uint fontStreamSimple(uint* f, FontFace face, uint gid, float4 m, float2 o, FontCurve* out, uint first, uint limit, bool write, uint n)
{
    uint2 data = fontGlyphData(f, face, gid);
    if (data.y < 10u) return n;
    int contours = fontI16(f, data.x);
    if (contours <= 0) return n;
    uint ends = data.x + 10u;
    uint count = fontU16(f, ends + 2u * uint(contours - 1)) + 1u;
    uint at = ends + 2u * uint(contours);
    at += 2u + fontU16(f, at);
    // one pass over the flags for how long the x array is, so x and y are read side by side
    uint flagsAt = at, xBytes = 0u, p = 0u;
    while (p < count) {
        uint fl = fontU8(f, at++);
        uint times = 1u;
        if ((fl & 8u) != 0u) times += fontU8(f, at++);
        uint each = (fl & 2u) != 0u ? 1u : (fl & 16u) != 0u ? 0u : 2u;
        xBytes += each * times;
        p += times;
    }
    uint xAt = at, yAt = at + xBytes, fAt = flagsAt, repeat = 0u, fl = 0u;
    int x = 0, y = 0;
    uint i = 0u;
    for (uint c = 0u; c < uint(contours); c++) {
        uint e = fontU16(f, ends + 2u * c);
        // 0: no point yet; 1: begun off-curve, the pen not known; 2: drawing
        uint state = 0u;
        bool headOff = false, pending = false;
        float2 head = float2(0.0, 0.0), cur = head, ctrl = head, deferEnd = head;
        for (; i <= e && i < count; i++) {
            if (repeat == 0u) {
                fl = fontU8(f, fAt++);
                if ((fl & 8u) != 0u) repeat = fontU8(f, fAt++) + 1u; else repeat = 1u;
            }
            repeat--;
            if ((fl & 2u) != 0u) { int d = int(fontU8(f, xAt++)); x += (fl & 16u) != 0u ? d : -d; }
            else if ((fl & 16u) == 0u) { x += fontI16(f, xAt); xAt += 2u; }
            if ((fl & 4u) != 0u) { int d = int(fontU8(f, yAt++)); y += (fl & 32u) != 0u ? d : -d; }
            else if ((fl & 32u) == 0u) { y += fontI16(f, yAt); yAt += 2u; }
            bool on = (fl & 1u) != 0u;
            float2 pt = fontPlace(m, o, float2(float(x), float(y)));
            if (state == 0u) {
                head = pt;
                headOff = !on;
                if (on) { cur = pt; state = 2u; }
                else { ctrl = pt; pending = true; state = 1u; }
            } else if (state == 1u) {
                // the segment from the contour's start waits for its last point
                if (on) { deferEnd = pt; cur = pt; pending = false; }
                else { float2 mid = (ctrl + pt) * 0.5; deferEnd = mid; cur = mid; ctrl = pt; }
                state = 2u;
            } else if (on) {
                if (pending) fontPut(out, first, limit, write, n, cur, ctrl, pt, 0u);
                else fontPut(out, first, limit, write, n, cur, (cur + pt) * 0.5, pt, 1u);
                cur = pt;
                pending = false;
            } else {
                if (pending) {
                    float2 mid = (ctrl + pt) * 0.5;
                    fontPut(out, first, limit, write, n, cur, ctrl, mid, 0u);
                    cur = mid;
                }
                ctrl = pt;
                pending = true;
            }
        }
        if (state != 2u) continue;
        if (!headOff) {
            if (pending) fontPut(out, first, limit, write, n, cur, ctrl, head, 0u);
            else fontPut(out, first, limit, write, n, cur, (cur + head) * 0.5, head, 1u);
        } else {
            // the contour starts at its last point when that is on-curve, else between it and the first
            float2 start = cur;
            if (pending) { start = (ctrl + head) * 0.5; fontPut(out, first, limit, write, n, cur, ctrl, start, 0u); }
            fontPut(out, first, limit, write, n, start, head, deferEnd, 0u);
        }
    }
    return n;
}

/// A glyph's curves, composites flattened through an explicit stack: how many, written from out[first] when `write`.
/// Call it twice, as the glyph cache does: count (write false), claim room, write.
public uint fontStreamCurves(uint* f, FontFace face, uint gid, FontCurve* out, uint first, uint limit, bool write)
{
    uint2 data = fontGlyphData(f, face, gid);
    if (data.y < 10u) return 0u;
    if (fontI16(f, data.x) >= 0) return fontStreamSimple(f, face, gid, float4(1.0, 0.0, 0.0, 1.0), float2(0.0, 0.0), out, first, limit, write, 0u);
    uint stackAt[FontStreamDepth];      // the next component record, 0 once the last is read
    float4 stackM[FontStreamDepth];
    float2 stackO[FontStreamDepth];
    stackAt[0] = data.x + 10u; stackM[0] = float4(1.0, 0.0, 0.0, 1.0); stackO[0] = float2(0.0, 0.0);
    uint depth = 1u, n = 0u;
    for (uint step = 0u; step < FontStreamSteps && depth > 0u; step++) {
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
        float4 cm = float4(1.0, 0.0, 0.0, 1.0);
        if ((flags & 8u) != 0u) { cm.x = fontF2Dot14(f, at); cm.w = cm.x; at += 2u; }
        else if ((flags & 0x40u) != 0u) { cm.x = fontF2Dot14(f, at); cm.w = fontF2Dot14(f, at + 2u); at += 4u; }
        else if ((flags & 0x80u) != 0u) { cm = float4(fontF2Dot14(f, at), fontF2Dot14(f, at + 2u), fontF2Dot14(f, at + 4u), fontF2Dot14(f, at + 6u)); at += 8u; }
        stackAt[d] = (flags & 0x20u) != 0u ? at : 0u;
        // the component's transform to the glyph's space: its own, then its composite's
        float4 pm = stackM[d];
        float4 m = float4(cm.x * pm.x + cm.y * pm.z, cm.x * pm.y + cm.y * pm.w, cm.z * pm.x + cm.w * pm.z, cm.z * pm.y + cm.w * pm.w);
        float2 o = fontPlace(pm, stackO[d], offset);
        uint2 cd = fontGlyphData(f, face, child);
        if (cd.y < 10u) continue;
        if (fontI16(f, cd.x) < 0) {
            if (depth < FontStreamDepth) {
                stackAt[depth] = cd.x + 10u; stackM[depth] = m; stackO[depth] = o;
                depth++;
            }
            continue;
        }
        n = fontStreamSimple(f, face, child, m, o, out, first, limit, write, n);
    }
    return n;
}

/// A glyph's box from its glyf header (xMin, yMin, xMax, yMax, font units); all zero for an empty glyph.
public float4 fontStreamBox(uint* f, FontFace face, uint gid)
{
    uint2 data = fontGlyphData(f, face, gid);
    if (data.y < 10u) return float4(0.0, 0.0, 0.0, 0.0);
    return float4(float(fontI16(f, data.x + 2u)), float(fontI16(f, data.x + 4u)), float(fontI16(f, data.x + 6u)), float(fontI16(f, data.x + 8u)));
}
