module engine.font.decode;
use engine.font.sfnt;
use engine.font.fonts;
use engine.font.variations;
use engine.font.outline;
use engine.font.stream;

// The glyph cache's decoding, a thread a glyph queued (outline.xs's fontSlotOf). A variable font's glyph goes through
// fontOutline (points into arrays, gvar's deltas applied, then curves); a static font's through fontStreamCurves
// (stream.xs: no arrays, so a glyph of thousands of points, as emoji have, fits). Either way the curves are counted,
// handed room with an atomic, and written.

/// A thread a glyph queued this frame: decoded into the cache.
system font_decode
    after font_cache
    each i < 256
{
    if (i >= min(font_cache.queue[0], FontQueueMost)) return;
    uint slot = font_cache.queue[1u + i];
    uint key = font_cache.keys[slot];
    uint gid = (key & 0xFFFFu) - 1u;
    uint font = key >> 26u;
    float wght = float((key >> 16u) & 1023u);
    FontSet fonts = fontSet(fontSans.slot(0u), fontSymbols2.slot(0u), fontEmoji.slot(0u), fontMono.slot(0u));
    uint* f = fontOf(fonts, font);
    FontFace face = fontFace(f);
    FontSlot s;
    s.ready = 1u;
    s.upem = face.upem;
    uint first = 0u;
    if (face.gvar == 0u) {
        uint n = fontStreamCurves(f, face, gid, font_cache.curves, 0u, false);
        InterlockedAdd(font_cache.used[0], n, first);
        s.box = fontStreamBox(f, face, gid);
        s.first = first;
        s.count = first + n <= FontMostCurves ? n : 0u;
        if (s.count == 0u && n > 0u) InterlockedAdd(font_cache.used[1], 1u);
        else fontStreamCurves(f, face, gid, font_cache.curves, first, true);
        font_cache.slots[slot] = s;
        return;
    }
    float2 pts[164];
    uint on[6];
    uint ends[24];
    for (uint k = 0u; k < 6u; k++) on[k] = 0u;
    uint contours = 0u;
    uint count = fontOutline(f, face, gid, fontCoords(f, face, wght), pts, on, ends, contours);
    uint n = fontCurves(font_cache.curves, 0u, false, pts, on, ends, contours);
    InterlockedAdd(font_cache.used[0], n, first);
    s.box = float4(1e9, 1e9, -1e9, -1e9);
    for (uint k = 0u; k < count; k++) s.box = float4(min(s.box.xy, pts[k]), max(s.box.zw, pts[k]));
    s.first = first;
    s.count = first + n <= FontMostCurves ? n : 0u;
    if (s.count == 0u && n > 0u) InterlockedAdd(font_cache.used[1], 1u);
    else fontCurves(font_cache.curves, first, true, pts, on, ends, contours);
    font_cache.slots[slot] = s;
}

/// One thread, after the decode: the queue empty for the frame's asking.
public system font_settle
    after font_decode
    once
{
    font_cache.queue[0] = 0u;
}
