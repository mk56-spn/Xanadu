module engine.rich.kept;
use engine.rich.rich;

// The layout cache: a text laid once is drawn from its kept glyphs until what it was laid from changes.
//
// rich_layout hashes what a layout reads (the markup's bytes, every RichText field, the DrawRect) and stores it on the
// entity (`RichState.laid`). While the hash holds and its glyphs are still in the ring, the text is not laid again:
// its DynamicMesh keeps pointing at them, and only the cheap per-frame state is worked out from them (the link under
// the pointer, how far the typewriter is, its tick). Nothing a glyph holds depends on time: the typewriter's reveal is
// the text's clock less the glyph's `revealAt`, worked out where it is drawn, and hover and click are read from
// RichState by the look.
//
// The glyphs live in a ring of rows, each text's three copies one after the other, handed out with one atomic add. A
// row is never freed: the ring goes round, and a text's rows are known to be whole while fewer than
// RichKeptRows - RichKeptMost rows have been handed out since (a text reaches RichKeptMost rows past the ring's end, so
// the buffer is that much longer). A frame hands out at most RichKeptFrame rows; a text past it, or longer than
// RichKeptMost, lays into the frame arena instead and keeps nothing, so it lays again next frame.

public const uint RichKeptRows = 65536u;        // the ring's rows (glyph copies), a power of two
public const uint RichKeptMost = 6144u;         // rows one text keeps: 2048 glyphs, three copies each
public const uint RichKeptFrame = 16384u;       // rows handed out a frame

/// One thread, before rich_layout: the ring, and where its cursor stood when the frame began.
system rich_kept
    once
{
    list RichGlyph glyphs[71680];       // RichKeptRows + RichKeptMost
    list uint cursor[2];                // rows handed out (wrapping), and that at the frame's start
    cursor[1] = cursor[0];
}

/// What a layout reads, hashed: the markup's `cap` bytes, the text's fields and its box. Never 0 in x.
uint2 richKey(uint* bytes, RichText t, float4 rect, uint cap)
{
    uint h = 0x811C9DC5u, k = 0x9E3779B9u;
    uint fields[16] = { t.first, t.count, asuint(t.size), asuint(t.spacing), asuint(t.colour.x), asuint(t.colour.y),
        asuint(t.colour.z), asuint(t.colour.w), asuint(t.cps), t.align, t.voice, t.face,
        asuint(rect.x), asuint(rect.y), asuint(rect.z), asuint(rect.w) };
    for (uint f = 0u; f < 16u; f++) {
        h = (h ^ fields[f]) * 0x01000193u;
        k = (k ^ (fields[f] + f)) * 0xC2B2AE35u;
        k ^= k >> 15u;
    }
    uint end = t.first + cap;
    for (uint w = t.first >> 2u; w < (end + 3u) >> 2u; w++) {
        uint v = bytes[w];
        uint lo = max(w * 4u, t.first) - w * 4u, hi = min(w * 4u + 4u, end) - w * 4u;
        uint keep = (hi >= 4u ? 0xFFFFFFFFu : (1u << (hi * 8u)) - 1u) & ~((1u << (lo * 8u)) - 1u);
        v &= keep;
        h = (h ^ v) * 0x01000193u;
        k = (k ^ (v + w)) * 0xC2B2AE35u;
        k ^= k >> 15u;
    }
    h ^= h >> 16u; h *= 0x7FEB352Du; h ^= h >> 15u;
    return uint2(max(h, 1u), k);
}

/// Whether rows handed out from `at` are still whole: fewer rows have gone out since than the ring can take, counting
/// all this frame may still hand out. `cursor` is rich_kept's.
bool richKeptWhole(uint* cursor, uint at) { return cursor[1] + RichKeptFrame - at <= RichKeptRows - RichKeptMost; }

/// Claims `rows` of the ring from rich_kept's `cursor`: whether it could (none past RichKeptMost, nor past the frame's
/// share), and the row they start at.
bool richKeptClaim(uint* cursor, uint rows, out uint start)
{
    start = 0u;
    if (rows == 0u || rows > RichKeptMost) return false;
    InterlockedAdd(cursor[0], rows, start);
    return start + rows - cursor[1] <= RichKeptFrame;
}

/// The ring's rows from `start`, as a mesh's slice; `ring` is rich_kept's glyphs.
FrameSlice<RichGlyph> richKeptSlice(RichGlyph* ring, uint start, uint rows)
{
    FrameSlice<RichGlyph> room;
    room.baseAddr = uint64_t(ring) + uint64_t(start & (RichKeptRows - 1u)) * uint64_t(sizeof(RichGlyph));
    room.count = rows;
    return room;
}

/// A kept text's frame: from its first `n` glyphs (one copy each, from `first`), the link under the pointer, how many
/// show by `clock`, and whether one (not a space) showed this frame. A text done typing and without links reads none.
void richKeptRead(RichGlyph* first, uint n, float clock, float dt, float revealed, bool links, float2 pointer,
    inout uint hover, inout uint shown, inout bool tick)
{
    bool typing = clock < revealed + dt;
    if (!typing) shown = n;
    if (!typing && !links) return;
    for (uint k = 0u; k < n; k++) {
        RichGlyph* g = first + k;
        if (typing) {
            float reveal = clock - g->revealAt;
            if (reveal >= 0.0) {
                shown++;
                if ((g->flags & RichSpace) == 0u && reveal < dt) tick = true;
            }
        }
        if (links && g->link != 0u) {
            float2 at = float2(g->at.x, g->lineTop);
            if (all(pointer >= at) && all(pointer < at + float2(g->advance, g->lineHeight))) hover = g->link;
        }
    }
}
