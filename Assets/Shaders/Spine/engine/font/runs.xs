module engine.font.runs;
use engine.font.sfnt;
use engine.font.otl;
use engine.font.shape;

// Shaped runs, kept from frame to frame: a run is shaped the first frame it is seen and read back after that, as the
// host caches HarfBuzz's runs. One thread shapes a run on its own, a binary search after another, so shaping every
// frame costs far more than reading the glyphs back. A run is found by a hash of its code points and weight; a slot
// claimed with atomics, written, then marked ready; one not used for a few frames can be taken by another run.
//
// UNFINISHED: not benched yet with the cache on (without it rich_layout cost 91M cycles a frame against 12.6M before
// shaping: the sans thread alone). The first frame a text shows still shapes it all on one thread; the next step is
// precomputed cmap->props and glyph->GDEF tables (built in parallel once, like font_shape_digests).

public const uint FontRunSlots = 512u;                      // runs kept; a power of two
public const uint FontRunStride = 4u + 3u * FontShapeMost;  // words a slot: hash, count | ready, spare; 3 a glyph
static const uint FontRunReady = 0x80000000u;

/// The kept runs, and the frame count their ages are told by. Also marks font_shape_digests made, once it has run.
system font_shape_runs
    after font_shape_digests
    once
{
    list uint keys[512];           // a slot's first hash, 0: empty
    list uint stamps[512];         // the frame a slot was last used
    list uint data[148480];        // FontRunSlots * FontRunStride
    list uint frame[1];

    frame[0] += 1u;
    font_shape_digests.made[0] = 1u;
}

/// Two hashes of a run's code points (in `b`, before shaping) and its weight; the first never 0.
uint2 fontRunHash(FontShaped b, uint weight)
{
    uint h = 0x811C9DC5u ^ weight, k = 0x9E3779B9u + weight * 0x85EBCA6Bu;
    for (uint i = 0u; i < b.count; i++) {
        uint c = b.info[i];
        h = (h ^ c) * 0x01000193u;
        k = (k ^ (c + i)) * 0xC2B2AE35u;
        k ^= k >> 15u;
    }
    h ^= h >> 16u; h *= 0x7FEB352Du; h ^= h >> 15u;
    return uint2(max(h ^ b.count, 1u), k ^ (b.count * 0x27D4EB2Fu));
}

/// A run of code points (fontShapeAdd) shaped, in place, from a kept slot when one holds it, else by fontShape and kept.
/// Read back, a glyph's info word holds its glyph and FontInfoIgnorable only. `keys`, `stamps`, `data` and `frame` are
/// font_shape_runs's lists, `digests` font_shape_digests's.
void fontShapeKept(uint* f, FontFace face, float4 coords, float weight, uint4* digests, uint* keys, uint* stamps,
    uint* data, uint* frame, inout FontShaped b)
{
    uint now = frame[0];
    uint2 h = fontRunHash(b, uint(round(weight)));
    uint n = min(b.count, FontShapeRunMost);
    uint cps[64];
    for (uint k = 0u; k < n; k++) cps[k] = b.info[k];
    uint home = (h.x * 0x9E3779B1u) >> 23u;
    uint free = FontShapeNone, oldest = FontShapeNone, oldestAge = 0u, oldestKey = 0u;
    for (uint probe = 0u; probe < 8u; probe++) {
        uint slot = (home + probe) & (FontRunSlots - 1u);
        uint key = keys[slot];
        uint at = slot * FontRunStride;
        if (key == h.x && data[at] == h.y && (data[at + 1u] & FontRunReady) != 0u) {
            uint kept = min(data[at + 1u] & 0xFFFFu, FontShapeMost);
            for (uint k = 0u; k < kept; k++) {
                uint w0 = data[at + 4u + 3u * k], w1 = data[at + 5u + 3u * k];
                b.info[k] = (w0 & 0xFFFFu) | ((w0 & (1u << 23u)) != 0u ? FontInfoIgnorable : 0u);
                b.cluster[k] = (w0 >> 16u) & 0x7Fu;
                b.pos[k] = int4((int(w1) << 16) >> 16, int(w1) >> 16, int(data[at + 6u + 3u * k]), 0);
            }
            if (keys[slot] == h.x) {
                b.count = kept;
                stamps[slot] = now;
                return;
            }
            // taken by another run while it was read: shaped here instead
            for (uint k = 0u; k < n; k++) { b.info[k] = cps[k]; b.cluster[k] = k; }
            b.count = n;
            break;
        }
        if (key == 0u && free == FontShapeNone) free = slot;
        uint age = now - stamps[slot];
        if (key != 0u && age > 2u && age > oldestAge) { oldest = slot; oldestAge = age; oldestKey = key; }
    }

    fontShape(f, face, coords, digests, b);
    if (b.count > FontShapeMost) return;
    uint slot = free != FontShapeNone ? free : oldest;
    if (slot == FontShapeNone) return;
    uint expected = free != FontShapeNone ? 0u : oldestKey;
    uint prev;
    InterlockedCompareExchange(keys[slot], expected, h.x, prev);
    if (prev != expected) return;
    uint at = slot * FontRunStride;
    data[at + 1u] = 0u;
    data[at] = h.y;
    for (uint k = 0u; k < b.count; k++) {
        uint ignorable = (b.info[k] & FontInfoIgnorable) != 0u ? 1u << 23u : 0u;
        data[at + 4u + 3u * k] = (b.info[k] & 0xFFFFu) | (min(b.cluster[k], 0x7Fu) << 16u) | ignorable;
        data[at + 5u + 3u * k] = (uint(b.pos[k].x) & 0xFFFFu) | (uint(b.pos[k].y) << 16u);
        data[at + 6u + 3u * k] = uint(b.pos[k].z);
    }
    DeviceMemoryBarrier();
    data[at + 1u] = b.count | FontRunReady;
    stamps[slot] = now;
}
