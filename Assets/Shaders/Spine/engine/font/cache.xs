module engine.font.cache;
using engine.font.sfnt;
using engine.font.files;
using engine.font.variations;
using engine.font.outline;
using engine.font.stream;

// Glyph outlines, decoded once and kept. Text asks for a glyph at a weight with requestGlyph, which gives the slot it is (or
// will be) in; DecodeGlyphs, later in the same frame, fills every new slot with the outline as curves and cuts its box into
// horizontal bands, each listing the curves that meet it, so a pixel reads only the curves near it (engine.font.field).
//
// The tables grow with what is drawn. When one runs out, the glyphs that found no room are missing until the GPU has a
// bigger one, and then the cache starts again: GlyphCache.epoch moves on and everything that kept a slot asks again.

public const uint NoGlyph = 0xFFFFFFFF;
public const uint MostBands = 32;
public const uint BandCurve = 0x7FFFF;      // a band entry's curve index
public const uint BandFirstShift = 19;      // its first band, 5 bits
public const uint BandLastShift = 24;       // its last band, 5 bits
public const float FieldEm = 40;            // baked field texels per em
public const float FieldSpread = 16;        // baked field spread either side of the edge, in FieldEm texels
public const uint MostFieldWords = 262144;  // max field words baked in one frame

/// A cached glyph: the box of its outline in font units (y up), its curves, the font's units per em, and where each of its
/// bands starts in glyphBands. `count` is 0 for a glyph that isn't there. `fieldSize` is width | (height << 16), 0 until baked.
public struct GlyphSlot {
    float4 box;
    uint first;
    uint count;
    uint upem;
    uint bands;
    uint bandStart[33];
    uint key;               // what was decoded into it
    uint fieldAt;           // offset in glyphFields, NoGlyph until baked
    uint fieldSize;         // packed width (low 16) and height (high 16), 0 until baked
};

/// One queued glyph waiting to have its distance field baked.
public struct BakeJob {
    uint slot;
    uint fieldAt;
    uint w;
    uint h;
    uint count;
    uint start;             // offset in this frame's bake dispatch
    uint end;               // exclusive end in this frame's bake dispatch
    uint batchOffset;       // first texel of this job baked in this frame
    uint done;              // texels baked after this frame
};

/// A hash table of the glyphs asked for, by key; 0 is empty. A power of two rows.
public pool Buffer glyphKeys { type: uint, rows: 1024 };
public pool Buffer glyphSlots { type: GlyphSlot, rows: 1024 };
public pool Buffer glyphCurves { type: FontCurve, rows: 32768 };
public pool Buffer glyphBands { type: uint, rows: 65536 };
public pool Buffer glyphFields { type: uint, rows: 262144 };
public pool Buffer glyphBakeJobs { type: BakeJob, rows: 1024 };

public singleton GlyphCache {
    uint epoch = 1;         // moves on when every slot is let go
    uint slots;             // rows in glyphKeys, as the frame began
    uint added;             // glyphs asked for that aren't decoded yet
    uint cached;            // slots taken
    uint curveTop;          // curves handed out, past the table's end when some found no room
    uint bandTop;
    uint fieldTop;          // field words handed out
    uint crowded;           // glyphs that found no free slot
    uint wantCurves;
    uint wantBands;
    uint wantFields;
    uint wantSlots;
    uint reset;             // 1: this frame empties the table
    uint bakeHead;          // next job in glyphBakeJobs to bake
    uint bakeCount;         // jobs queued in glyphBakeJobs
    uint bakeJobOffset;     // texels already baked in bakeHead
    uint bakeFrom;          // first job in this frame's bake batch
    uint bakeJobCount;      // jobs in this frame's bake batch
    uint bakeTexels;        // words to bake in this frame's batch
    uint bakeNextHead;
    uint bakeNextOffset;
}

/// Origin (in FieldEm texels, font units y-up) of a glyph's baked field grid.
public float2 fieldOrigin(float4 box, uint upem)
{
    float units = float(upem) / FieldEm;
    return floor(box.xy / units) - FieldSpread;
}

/// The key a glyph is kept by: its font, glyph and weight (0 for a font that doesn't vary).
public uint glyphKey(uint font, uint gid, float weight) { return (gid + 1) | ((uint(round(weight)) & 1023) << 16) | (font << 26); }

/// The slot the glyph is kept in, asking for it the first time; NoGlyph when the table is crowded (it grows, ask again).
public uint requestGlyph(uint key)
{
    uint* keys = glyphKeys.slot(0);
    uint mask = glyphKeys.rows - 1;
    uint home = (key * 0x9E3779B1) >> 12;
    for (uint probe = 0; probe < 32; probe++) {
        uint slot = (home + probe) & mask;
        uint had;
        InterlockedCompareExchange(keys[slot], 0, key, had);
        if (had == key) return slot;
        if (had == 0) {
            GlyphCache.added++;
            GlyphCache.cached++;
            return slot;
        }
    }
    GlyphCache.crowded++;
    return NoGlyph;
}

/// Makes room for this frame's glyphs: notes what the last frame ran out of, and once the tables are bigger, empties them.
/// Call it before anything asks for a glyph.
public void PrepareGlyphs()
{
    CheckGlyphRoom();
    if (GlyphCache.reset != 0) EmptyGlyphs();
}

/// Decodes every glyph asked for since the last call.
public void DecodeGlyphs()
{
    if (GlyphCache.added != 0) DecodeNewGlyphs();
    ClearAdded();
}

void CheckGlyphRoom()
{
    uint keys = glyphKeys.rows, slots = glyphSlots.rows, curves = glyphCurves.rows, bands = glyphBands.rows, fields = glyphFields.rows;
    if (GlyphCache.curveTop > curves) GlyphCache.wantCurves = max(GlyphCache.wantCurves, GlyphCache.curveTop);
    if (GlyphCache.bandTop > bands) GlyphCache.wantBands = max(GlyphCache.wantBands, GlyphCache.bandTop);
    if (GlyphCache.fieldTop > fields) GlyphCache.wantFields = max(GlyphCache.wantFields, GlyphCache.fieldTop);
    if (GlyphCache.cached * 2 > keys || GlyphCache.crowded != 0) GlyphCache.wantSlots = max(GlyphCache.wantSlots, keys * 2);
    GlyphCache.crowded = 0;
    GlyphCache.reset = 0;
    bool waiting = false;
    if (GlyphCache.wantCurves > curves) { glyphCurves.ensure(GlyphCache.wantCurves); waiting = true; }
    if (GlyphCache.wantBands > bands) { glyphBands.ensure(GlyphCache.wantBands); waiting = true; }
    if (GlyphCache.wantFields > fields) { glyphFields.ensure(GlyphCache.wantFields); waiting = true; }
    if (GlyphCache.wantSlots > min(keys, slots)) {
        glyphKeys.ensure(GlyphCache.wantSlots);
        glyphSlots.ensure(GlyphCache.wantSlots);
        glyphBakeJobs.ensure(GlyphCache.wantSlots);
        waiting = true;
    }
    GlyphCache.slots = min(keys, slots);
    if (waiting || (GlyphCache.wantCurves | GlyphCache.wantBands | GlyphCache.wantFields | GlyphCache.wantSlots) == 0) return;
    GlyphCache.wantCurves = 0;
    GlyphCache.wantBands = 0;
    GlyphCache.wantFields = 0;
    GlyphCache.wantSlots = 0;
    GlyphCache.reset = 1;
    GlyphCache.epoch++;
    GlyphCache.added = 0;
    GlyphCache.cached = 0;
    GlyphCache.curveTop = 0;
    GlyphCache.bandTop = 0;
    GlyphCache.fieldTop = 0;
    GlyphCache.bakeHead = 0;
    GlyphCache.bakeCount = 0;
    GlyphCache.bakeJobOffset = 0;
    GlyphCache.bakeFrom = 0;
    GlyphCache.bakeJobCount = 0;
    GlyphCache.bakeTexels = 0;
}

[Threads(GlyphCache.slots)]
void EmptyGlyphs(uint i)
{
    glyphKeys[i] = 0;
    glyphSlots.slot(0)[i].key = 0;
    glyphSlots.slot(0)[i].count = 0;
    glyphSlots.slot(0)[i].fieldAt = NoGlyph;
    glyphSlots.slot(0)[i].fieldSize = 0;
}

void ClearAdded() { GlyphCache.added = 0; }

/// The band `y` falls in, clamped to the glyph's `bands`: the one sum the decode and the search both use.
public uint bandOf(float4 box, uint bands, float y)
{
    float k = float(bands) / max(box.w - box.y, 1);
    return uint(clamp(floor((y - box.y) * k), 0, float(bands - 1)));
}

/// The y band `b` of `bands` starts at.
public float bandFloor(float4 box, uint bands, uint b) { return box.y + float(b) * (max(box.w - box.y, 1) / float(bands)); }

/// Cuts a glyph's box into bands (more for more curves) and lists in each the curves that meet it. False when there's no room.
bool cutBands(inout GlyphSlot s)
{
    FontCurve* curves = glyphCurves.slot(0) + s.first;
    uint n = clamp((s.count + 3) / 4, 4, MostBands);
    float slack = max(s.box.w - s.box.y, 1) * 1e-3;
    uint counts[MostBands];
    for (uint b = 0; b < n; b++) counts[b] = 0;
    uint total = 0;
    for (uint k = 0; k < s.count; k++) {
        float low = min(curves[k].a.y, curves[k].c.y), high = max(curves[k].a.y, curves[k].c.y);
        uint lo = bandOf(s.box, n, low - slack), hi = bandOf(s.box, n, high + slack);
        for (uint b = lo; b <= hi; b++) counts[b]++;
        total += hi - lo + 1;
    }
    uint at = (GlyphCache.bandTop += total);
    if (at + total > glyphBands.rows) return false;
    uint fill[MostBands];
    uint run = at;
    for (uint b = 0; b < n; b++) { s.bandStart[b] = run; fill[b] = run; run += counts[b]; }
    s.bandStart[n] = run;
    for (uint k = 0; k < s.count; k++) {
        float low = min(curves[k].a.y, curves[k].c.y), high = max(curves[k].a.y, curves[k].c.y);
        uint lo = bandOf(s.box, n, low - slack), hi = bandOf(s.box, n, high + slack);
        uint entry = (s.first + k) | (lo << BandFirstShift) | (hi << BandLastShift);
        for (uint b = lo; b <= hi; b++) glyphBands[fill[b]++] = entry;
    }
    s.bands = n;
    return true;
}

/// Reserves room in glyphFields for a decoded glyph and queues its bake job. False when there's no room.
bool reserveField(uint slot, inout GlyphSlot s)
{
    s.fieldAt = NoGlyph;
    s.fieldSize = 0;
    if (s.box.z <= s.box.x || s.box.w <= s.box.y) return true;
    float units = float(s.upem) / FieldEm;
    int2 lo = int2(floor(s.box.xy / units)) - int(FieldSpread);
    int2 hi = int2(ceil(s.box.zw / units)) + int(FieldSpread);
    int2 sz = max(hi - lo, int2(1, 1));
    uint words = uint(sz.x) * uint(sz.y);
    uint at = (GlyphCache.fieldTop += words);
    if (at + words > glyphFields.rows) return false;
    uint j = (GlyphCache.bakeCount += 1);
    if (j >= glyphBakeJobs.rows) return false;
    BakeJob jb = {};
    jb.slot = slot;
    jb.fieldAt = at;
    jb.w = uint(sz.x);
    jb.h = uint(sz.y);
    jb.count = words;
    glyphBakeJobs[j] = jb;
    return true;
}

[Threads(GlyphCache.slots)]
void DecodeNewGlyphs(uint i)
{
    uint key = glyphKeys[i];
    GlyphSlot* kept = glyphSlots.slot(0) + i;
    if (key == 0 || kept->key == key) return;
    uint gid = (key & 0xFFFF) - 1;
    uint font = key >> 26;
    FontSet fonts = fontSet();
    uint* f = fontOf(fonts, font);
    FontFace face = fontFace(f);
    GlyphSlot s = {};
    s.key = key;
    s.upem = face.upem;
    FontCurve* curves = glyphCurves.slot(0);
    uint room = glyphCurves.rows;
    if (face.gvar == 0) {
        uint n = fontStreamCurves(f, face, gid, curves, 0, room, false);
        uint first = (GlyphCache.curveTop += n);
        s.box = fontStreamBox(f, face, gid);
        s.first = first;
        if (n != 0 && first + n <= room) {
            fontStreamCurves(f, face, gid, curves, first, room, true);
            s.count = n;
        }
    } else {
        float2 points[164];
        uint onCurve[6];
        uint ends[24];
        for (uint k = 0; k < 6; k++) onCurve[k] = 0;
        uint contours = 0;
        uint count = fontOutline(f, face, gid, fontCoords(f, face, float((key >> 16) & 1023)), points, onCurve, ends, contours);
        uint n = fontCurves(curves, 0, room, false, points, onCurve, ends, contours);
        uint first = (GlyphCache.curveTop += n);
        s.box = float4(1e9, 1e9, -1e9, -1e9);
        for (uint k = 0; k < count; k++) s.box = float4(min(s.box.xy, points[k]), max(s.box.zw, points[k]));
        s.first = first;
        if (n != 0 && first + n <= room) {
            fontCurves(curves, first, room, true, points, onCurve, ends, contours);
            s.count = n;
        }
    }
    s.fieldAt = NoGlyph;
    s.fieldSize = 0;
    if (s.count != 0 && !cutBands(s)) s.count = 0;
    if (s.count != 0 && !reserveField(i, s)) s.count = 0;
    *kept = s;
}
