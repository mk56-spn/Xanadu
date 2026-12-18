module engine.font.bands;
use engine.font.outline;
use engine.font.decode;

// Bands over each cached glyph, so a pixel reads only the curves near it (as Slug does). A glyph's box is cut into
// horizontal bands of equal height (more for a glyph of more curves, up to FontMostBands); each band lists the curves
// whose y-range meets it. A ray to +x from a pixel meets only curves in the pixel's own band, so its winding comes from
// that band alone; the nearest curve is searched from the pixel's band outwards, band by band, until the next band is
// farther than the nearest curve found (render.xs, `fontField`).
//
// A reference is the curve's index with the first and last band it meets, so a search growing outwards takes each
// curve once: one that also meets a band already searched was taken there.
//
// `font_bands` (a thread a slot) bands a glyph the frame font_decode decodes it, and again whenever its curves moved
// (a slot's `first` or `count` differ from those it was banded with, as when a slot is claimed afresh). A slot whose
// bands are missing (not built yet, or no room) is drawn by the exact `fontDistance` over all its curves.
//
// A slot's words in bandAt: the `first` it was banded from + 1, its `count`, how many bands (0: none), then where each
// band's references start in bandRefs and where the last ends.

public const uint FontMostBands = 32u;
public const uint FontBandWords = 36u;            // 3 + FontMostBands + 1
public const uint FontBandRefsMost = 2097152u;
public const uint FontRefCurve = 0x7FFFFu;        // a reference's curve index (FontMostCurves is 2^19)
public const uint FontRefFirst = 19u;             // its first band, 5 bits
public const uint FontRefLast = 24u;              // its last band, 5 bits

/// The band `y` falls in (clamped to the glyph's `n` bands): the one sum the build and the search both use.
uint fontBandOf(float4 box, uint n, float y)
{
    float k = float(n) / max(box.w - box.y, 1.0);
    return uint(clamp(floor((y - box.y) * k), 0.0, float(n - 1u)));
}

/// The y band `b` of `n` starts at.
float fontBandFloor(float4 box, uint n, uint b) { return box.y + float(b) * (max(box.w - box.y, 1.0) / float(n)); }

/// How many bands a slot is banded with, 0 when it is not (yet) banded for the curves it has now.
uint fontBandsOf(uint* bandAt, uint slot, FontSlot s)
{
    uint base = slot * FontBandWords;
    return bandAt[base] == s.first + 1u && bandAt[base + 1u] == s.count ? bandAt[base + 2u] : 0u;
}

/// A curve's lowest and highest y (curves are y-monotonic, so their ends bound them in y).
float2 fontCurveSpanY(FontCurve q) { return float2(min(q.a.y, q.c.y), max(q.a.y, q.c.y)); }

/// A thread a slot: a decoded glyph banded once, and again when its curves moved. Only on a frame that decoded
/// something: every decode hands out curves, so the curves handed out moving is the sign.
system font_bands
    after font_decode
    when font_cache.used[0] != font_bands.bandUsed[2]
    each i < 4096
{
    list uint bandAt[147456];             // FontSlots * FontBandWords
    list uint bandRefs[2097152];          // curve index | first band << 19 | last band << 24
    list uint bandUsed[3];                // references handed out; glyphs that found no room; the curves banded up to

    FontSlot s = font_cache.slots[i];
    if (s.ready == 0u || s.count == 0u) return;
    uint base = i * FontBandWords;
    if (bandAt[base] == s.first + 1u && bandAt[base + 1u] == s.count) return;
    uint n = clamp((s.count + 3u) / 4u, 4u, FontMostBands);
    float slack = max(s.box.w - s.box.y, 1.0) * 1e-3;

    uint counts[FontMostBands];
    for (uint b = 0u; b < n; b++) counts[b] = 0u;
    uint total = 0u;
    for (uint k = 0u; k < s.count; k++) {
        float2 span = fontCurveSpanY(font_cache.curves[s.first + k]);
        uint lo = fontBandOf(s.box, n, span.x - slack), hi = fontBandOf(s.box, n, span.y + slack);
        for (uint b = lo; b <= hi; b++) counts[b]++;
        total += hi - lo + 1u;
    }
    uint at = FontBandRefsMost;
    if (bandUsed[0] + total <= FontBandRefsMost) InterlockedAdd(bandUsed[0], total, at);
    if (at + total > FontBandRefsMost) {
        // no room: the slot keeps to the exact distance over all its curves
        InterlockedAdd(bandUsed[1], 1u);
        bandAt[base] = s.first + 1u; bandAt[base + 1u] = s.count; bandAt[base + 2u] = 0u;
        return;
    }
    uint fill[FontMostBands];
    uint run = at;
    for (uint b = 0u; b < n; b++) { bandAt[base + 3u + b] = run; fill[b] = run; run += counts[b]; }
    bandAt[base + 3u + n] = run;
    for (uint k = 0u; k < s.count; k++) {
        float2 span = fontCurveSpanY(font_cache.curves[s.first + k]);
        uint lo = fontBandOf(s.box, n, span.x - slack), hi = fontBandOf(s.box, n, span.y + slack);
        uint ref = (s.first + k) | (lo << FontRefFirst) | (hi << FontRefLast);
        for (uint b = lo; b <= hi; b++) { bandRefs[fill[b]] = ref; fill[b]++; }
    }
    bandAt[base] = s.first + 1u; bandAt[base + 1u] = s.count; bandAt[base + 2u] = n;
}

/// One thread, after the bands: the curves handed out so far noted, so the bands wait for the next decode.
system font_bands_seen
    after font_bands
    once
{
    font_bands.bandUsed[2] = font_cache.used[0];
}
