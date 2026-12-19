module ui.canvas;
use ui.ui2d;
use engine.item;

// ── Constants & Flags ────────────────────────────────────────────────────────
public const uint KindRect      = 0u;
public const uint KindDisc      = 1u;
public const uint KindTexture   = 2u;
public const uint KindTriangle  = 3u;
public const uint KindHalo      = 4u;
public const uint KindSkip      = 0xFFu;

public const uint FlagVertical  = 1u << 8;
public const uint FlagExact     = 1u << 9;
public const uint FlagCurve     = 1u << 10;
public const uint FlagConcave   = 1u << 11;

public const uint NoTexture     = 0xFFFFu;
public const uint GlyphLayer    = 0x8000u;

public const uint AllowOpaque   = 1u << 0;
public const uint ResidentSlots = 1u << 1;

public const uint StateHovered  = 1u;
public const uint StatePicked   = 2u;
public const uint StateDisabled = 4u;
public const uint PaintColumns  = 3u;

public const uint AnchorFixed   = 1u << 31;
public const float DepthStep    = 1.0 / 1048576.0;

public const uint MaxCanvasPrims = 65536u;
/// The primitives kept recordings hold (canvas_record): each row's recording stays in its range while it does.
public const uint CanvasRecordings = 1u << 17;
public const uint MaxCanvasInsts = 16384u;

/// The canvas's paint order is cut into runs at each look (spine.md §8.6): run k's primitives draw at
/// CanvasRunOrder + 2k, the look after it at CanvasRunOrder + 2k + 1. At most MaxCanvasRuns runs a frame.
public const uint CanvasRunOrder = 100u;
public const uint MaxCanvasRuns = 256u;

/// A CanvasItem's pool.z bits: its own clip cuts it; its material's look draws it in place of its recording.
public const uint ItemClipsBit = 1u;
public const uint ItemIsLook = 4u;

/// The paint order across the UI trees (spine.md §8.6), worked out here, not on the CPU: each tree's rows by their
/// paint rank, CanvasTreeRows a tree, scanned per tree; a row finds its place among the other trees' by binary search.
public const uint CanvasMostTrees = 4u;
public const uint CanvasTreeRows = 8192u;
public const uint CanvasOrderSlots = CanvasMostTrees * CanvasTreeRows;

// ── Shared Data Contracts (read by the looks below) ──────
public struct Drawn {
    float4 a;       // box: centre xy, half axis x; triangle: corner 0, corner 1
    float4 b;       // box: half axis y, corner radius, stroke; triangle: corner 2, uv 2
    float4 uv;
    float4 clip;    // pixels: min x, y, max x, y
    uint4 colours;  // colour 0 and 1 as half4 pairs
    uint4 more;     // colour 2 as half4 pair; kind + flags; bindless texture or glyph layer
    float4 extra;   // x = depth; in pool, y = anchor bits (CanvasAnchor)
};

public struct CanvasPlacing {
    float4 basis;   // x axis, y axis
    float4 origin;  // origin xy, scale (for radii and strokes), unused
    float4 tint;
    float4 clip;    // pixels: min x, y, max x, y
    uint4 range;    // first in pool, count, first out, first texture slot
    uint4 more;     // flags, first pre-pass slot, unused, depth base
    uint4 paint;    // theme, state, hover start, press start (float bits)
    float4 drawn;   // box recording was drawn against: min x, y, max x, y
    float4 box;     // laid box it shows in
};

public struct CanvasPointing {
    uint hovered;
    uint left;
    uint pressed;
    uint presses;
    float hoverAt;
    float pressAt;
    uint pad0;
    uint pad1;
};

/// A UI row the canvas draws: its item's own place, tint and cut, its recording's range in canvas_record's recordings, its paint, the
/// box the recording was drawn against, and its z in its tree. Where it lands in the frame's lists is worked out here.
public component CanvasItem {
    float4 basis;
    float4 origin;
    float4 tint;
    float4 clip;
    uint4 pool;      // first in recordings, count, ItemClipsBit | ItemIsLook, takesInputMode (2 = lights on hover)
    uint4 paint;     // theme, state, hoverAt, pressAt
    float4 drawnBox; // min x, y, max x, y
    uint4 order;     // its z in its tree (int bits); a look's first primitive colour as a half4 pair (y, z)
}

/// The CPU's CanvasItem for a row (canvasItems): entity.x the row, entity.y CanvasItemGone to take it off.
public struct CanvasItemRow {
    uint4 entity;
    float4 basis;
    float4 origin;
    float4 tint;
    float4 clip;
    uint4 pool;
    uint4 paint;
    float4 drawnBox;
    uint4 order;
};

public const uint CanvasItemGone = 1u;

public component CanvasLook {
    uint glyphAtlasIdx;
    uint flags;
}

public component CanvasOpaqueLook {
    uint flags;
}

// Retained lightweight primitive component for standalone Spine scenes
public component CanvasPrimitive {
    float4 rect;
    float4 colour;
    float4 colour2;
    float4 radii;
    float4 clipRect;
    uint kind;
    uint texIndex;
    uint depthOrder;
    uint flags;
}

public tag CanvasOpaque;

/// A row drawn by a look of its own (its material's port) in place of its recording: canvas_look_rects places it.
public tag ItemLook;


// ── Inboxes & Uniforms ────────────────────────────────────────────────

/// The recordings that changed this frame, each primitive with where it is kept (canvasPoolAt, in recordings).
inbox Drawn canvasPoolIn;
inbox uint canvasPoolAt;
inbox CanvasItemRow canvasItems;
inbox float4 canvasPaints;

[Default(0)] uniform uint canvasTreeCount;
[Default(0)] uniform uint canvasPaintStride;
[Default(0)] uniform uint canvasGlyphAtlasIdx;

// ── Pure Colour, Anchor & Geometry Helpers ───────────────────────────────────
public float4 canvasUnpackHalf4(uint2 p) {
    return float4(f16tof32(p.x & 0xFFFFu), f16tof32(p.x >> 16), f16tof32(p.y & 0xFFFFu), f16tof32(p.y >> 16));
}
public uint2 canvasPackHalf4(float4 c) {
    return uint2(f32tof16(c.x) | (f32tof16(c.y) << 16), f32tof16(c.z) | (f32tof16(c.w) << 16));
}
public float2 canvasLoopBlinnUv(uint corner) {
    if (corner == 1u) return float2(0.5, 0.0);
    if (corner == 2u) return float2(1.0, 1.0);
    return float2(0.0, 0.0);
}
public float4 canvasSampleTex(uint slot, float2 uv, uint glyphAtlasIdx) {
    if (slot == NoTexture || slot == 0u) return float4(1.0, 1.0, 1.0, 1.0);
    if ((slot & GlyphLayer) != 0u)
        return glyphAtlasIdx != 0u ? sampleTextureArray(glyphAtlasIdx, uv, slot & ~GlyphLayer) : float4(0.0, 0.0, 0.0, 0.0);
    return sampleTexture(slot, uv);
}

bool canvasWhole(float v) { return abs(v - round(v)) < 1e-3; }

float4 canvasPixelCut(float4 pixels, float4 box) {
    float4 snapped = float4(floor(box.xy), ceil(box.zw));
    return float4(max(pixels.xy, snapped.xy), min(pixels.zw, snapped.zw));
}

float4 canvasPainted(float4 c, uint4 paint) {
    if (c.a > -0.5 || canvasPaintStride == 0u) return c;

    uint row = paint.x * canvasPaintStride * PaintColumns;
    uint col = (paint.y & StateDisabled) != 0u ? 2u : ((paint.y & StatePicked) != 0u ? 1u : 0u);
    if (c.a < -3.5)
        return lerp(canvasPaints[row + uint(round(c.r)) * PaintColumns + col],
                    canvasPaints[row + uint(round(c.g)) * PaintColumns + col], c.b);

    bool lit = true;
    if (c.a > -1.5) {
        lit = c.b > 0.5;
        float alpha = c.g;
        uint own = lit && col == 2u ? ((paint.y & StatePicked) != 0u ? 1u : 0u) : col;
        c = canvasPaints[row + uint(round(c.r)) * PaintColumns + own];
        c.a *= alpha;
    } else {
        c.a = -2.0 - c.a;
    }
    if (!lit) return c;

    float4 motion = canvasPaints[row + (canvasPaintStride - 1u) * PaintColumns];
    if ((paint.y & StateDisabled) != 0u)
        return float4(c.rgb * (1.0 - motion.y), c.a);

    float since = saturate((time - asfloat(paint.z)) / max(motion.z, 1e-4));
    float hover = (paint.y & StateHovered) != 0u ? since : 1.0 - since;
    c = lerp(c, float4(1.0, 1.0, 1.0, 1.0), motion.x * hover);
    float flash = 1.0 - saturate((time - asfloat(paint.w)) / max(motion.w, 1e-4));
    return lerp(c, float4(1.0, 1.0, 1.0, 1.0), flash);
}

uint2 canvasPaintedPack(uint2 packed, uint4 paint, float4 tint) {
    return canvasPackHalf4(canvasPainted(canvasUnpackHalf4(packed), paint) * tint);
}

float2 canvasThirds(float2 at, float4 drawn) {
    float2 sz = max(drawn.zw - drawn.xy, float2(1e-4, 1e-4));
    float2 t = (at - drawn.xy) / sz;
    return select(t < float2(1.0 / 3.0, 1.0 / 3.0), float2(0.0, 0.0),
           select(t > float2(2.0 / 3.0, 2.0 / 3.0), float2(1.0, 1.0), float2(0.5, 0.5)));
}

Drawn canvasFollowed(Drawn p, uint kind, float4 drawn, float4 box) {
    uint anchor = asuint(p.extra.y);
    bool pinned = (anchor & AnchorFixed) != 0u;
    float2 point = float2(float(anchor & 0xFFu), float((anchor >> 8) & 0xFFu)) / 255.0;
    float2 shift = box.xy - drawn.xy;
    float2 grow = (box.zw - box.xy) - (drawn.zw - drawn.xy);

    if (kind == KindTriangle) {
        p.a.xy += shift + (pinned ? point : canvasThirds(p.a.xy, drawn)) * grow;
        p.a.zw += shift + (pinned ? point : canvasThirds(p.a.zw, drawn)) * grow;
        p.b.xy += shift + (pinned ? point : canvasThirds(p.b.xy, drawn)) * grow;
        return p;
    }

    float2 centre = p.a.xy;
    float2 reach = abs(p.a.zw) + abs(p.b.xy);
    float2 lo = centre - reach, hi = centre + reach;
    bool glyph = p.more.w != NoTexture && (p.more.w & GlyphLayer) != 0u;
    bool stretchy = !pinned && !glyph && kind != KindHalo && p.a.w == 0.0 && p.b.x == 0.0;
    float2 whole = pinned ? point : canvasThirds(centre, drawn);
    float2 newLo = lo + shift + (stretchy ? canvasThirds(lo, drawn) : whole) * grow;
    float2 newHi = hi + shift + (stretchy ? canvasThirds(hi, drawn) : whole) * grow;
    p.a.xy = (newLo + newHi) * 0.5;
    if (stretchy) {
        float2 scale = select(reach > float2(0.0, 0.0), (newHi - newLo) / max(hi - lo, float2(1e-4, 1e-4)), float2(1.0, 1.0));
        p.a.z *= scale.x;
        p.b.y *= scale.y;
    }
    return p;
}

/// Two counts of the paint order joined: primitives, chunks and looks add; the z key is the higher.
uint4 canvasJoin(uint4 a, uint4 b) {
    return uint4(a.xyz + b.xyz, max(a.w, b.w));
}

/// A row's z key: its tree's z plus its own, clamped as the host's tree does, from 1 (0 is no row).
uint canvasZKey(UiTreeMount tree, CanvasItem item) {
    return uint(clamp(asint(tree.press.y) + asint(item.order.x), -4096, 4096) + 4097);
}

/// Whether tree a paints before tree b where their z ties: the lower mount z, then the one the walk reached first.
bool canvasTreeFirst(UiTreeMount a, UiTreeMount b) {
    int za = asint(a.press.y), zb = asint(b.press.y);
    return za != zb ? za < zb : a.press.z < b.press.z;
}

/// What of tree t paints before a row whose z key is below `bound`: the largest rank whose rows before it all are,
/// among the `ends[t]` ranks the scan reached. before[] is nondecreasing in its z key, since a tree's paint rank goes
/// by z first.
uint4 canvasAhead(uint4* before, uint4* totals, uint* ends, uint t, uint bound) {
    uint end = ends[t];
    uint lo = 0u, hi = end;
    while (lo < hi) {
        uint mid = (lo + hi + 1u) / 2u;
        uint w = mid == end ? totals[t].w : before[t * CanvasTreeRows + mid].w;
        if (w < bound) lo = mid; else hi = mid - 1u;
    }
    return lo == end ? totals[t] : before[t * CanvasTreeRows + lo];
}

/// Everything that paints before a row of tree `owner` at `rank` with z key `key`: primitives (its first slot in
/// placed), chunks (its first chunk) and looks (how many runs come before it). `ties` has bit t set for each tree t
/// that paints first where the z ties.
uint4 canvasOrderOf(uint4* before, uint4* totals, uint* ends, uint trees, uint owner, uint rank, uint key, uint ties) {
    uint4 at = before[owner * CanvasTreeRows + rank];
    for (uint t = 0u; t < trees; t++)
        if (t != owner)
            at.xyz += canvasAhead(before, totals, ends, t, key + ((ties >> t) & 1u)).xyz;
    return at;
}

// ── Doll 1 Systems ───────────────────────────────────────────────────────────

// 1. The CPU's CanvasItems onto their rows; a look row takes ItemLook, and a row that stops being one lets go of it
//    and of the DrawRect its look was placed by.
system canvas_ingest
    after ui2d_ingest
    each i < canvasItems.count
{
    CanvasItemRow r = canvasItems[i];
    Entity e = entityOf(r.entity.x);
    bool look = (r.entity.y & CanvasItemGone) == 0u && (r.pool.z & ItemIsLook) != 0u;
    if (!look && has<ItemLook>(e)) {
        remove ItemLook from e;
        remove DrawRect from e;
    }
    if ((r.entity.y & CanvasItemGone) != 0u) {
        remove CanvasItem from e;
        return;
    }
    add CanvasItem(basis: r.basis, origin: r.origin, tint: r.tint, clip: r.clip, pool: r.pool, paint: r.paint,
        drawnBox: r.drawnBox, order: r.order) to e;
    if (look) add ItemLook to e;
}

// 1b. The recordings that changed, into the ranges they are kept in, which stay while their rows do.
system canvas_record
    each i < canvasPoolIn.count
{
    list Drawn recordings[CanvasRecordings];

    uint to = canvasPoolAt[i];
    if (to < CanvasRecordings) recordings[to] = canvasPoolIn[i];
}

// 2. Each drawn row into its tree's paint order, at its paint rank: its primitives, chunks, whether it is a look,
//    and its z key. A row of a tree not drawn, or not laid yet, takes no place.
system canvas_order_rows
    after canvas_ingest, ui2d_settle
    each entity e (in CanvasItem item, in UiNode node)
{
    list uint4 counts[CanvasOrderSlots];
    list uint reach[CanvasMostTrees];

    if (node.owner >= min(canvasTreeCount, CanvasMostTrees) || node.paintRank >= CanvasTreeRows || !has<UiLaidWorld>(e)) return;
    UiTreeMount tree = uiTrees[node.owner];
    if (tree.more.z == 0u) return;
    bool look = (item.pool.z & ItemIsLook) != 0u;
    uint prims = look ? 0u : item.pool.y;
    counts[node.owner * CanvasTreeRows + node.paintRank] = uint4(prims, (prims + 63u) / 64u, look ? 1u : 0u, canvasZKey(tree, item));
    uint prev;
    InterlockedMax(reach[node.owner], node.paintRank + 1u, prev);
}

/// The inclusive scan of `v` over the lanes of the warp, joined as canvasJoin does (sums, and the greatest key).
uint4 canvasWaveScan(uint4 v, uint lane, uint lanes) {
    for (uint step = 1u; step < lanes; step <<= 1u) {
        uint4 o = WaveReadLaneAt(v, lane >= step ? lane - step : lane);
        if (lane >= step) v = canvasJoin(o, v);
    }
    return v;
}

// 3. Each tree's paint order scanned, a group a tree, as far as its rows reach: what comes before each rank, and the
//    tree's totals. Each warp scans its threads' runs, the first warp scans the warps. The counts and the reach are
//    cleared as they are read, ready for the next frame.
system canvas_order_scan
    after canvas_order_rows
    when canvasTreeCount > 0u
    groups min(canvasTreeCount, CanvasMostTrees) of 1024
{
    list uint4 before[CanvasOrderSlots];
    list uint4 totals[CanvasMostTrees];
    list uint ends[CanvasMostTrees];
    groupshared uint4 sums[64];

    uint t = _wg.x, g = _gid.x;
    uint lane = WaveGetLaneIndex(), lanes = WaveGetLaneCount();
    uint warp = g / lanes, warps = 1024u / lanes;
    uint end = min(canvas_order_rows.reach[t], CanvasTreeRows);
    uint per = (end + 1023u) / 1024u;
    uint from = min(g * per, end), to = min(from + per, end);
    uint4 own = uint4(0u, 0u, 0u, 0u);
    for (uint k = from; k < to; k++)
        own = canvasJoin(own, canvas_order_rows.counts[t * CanvasTreeRows + k]);
    uint4 mine = canvasWaveScan(own, lane, lanes);
    if (lane == lanes - 1u) sums[warp] = mine;
    GroupMemoryBarrierWithGroupSync();
    if (warp == 0u) {
        uint4 carried = uint4(0u, 0u, 0u, 0u);
        for (uint at = 0u; at < warps; at += lanes) {
            bool held = at + lane < warps;
            uint4 run = canvasJoin(carried, canvasWaveScan(held ? sums[at + lane] : uint4(0u, 0u, 0u, 0u), lane, lanes));
            if (held) sums[at + lane] = run;
            carried = WaveReadLaneAt(run, lanes - 1u);
        }
    }
    GroupMemoryBarrierWithGroupSync();

    uint4 ahead = WaveReadLaneAt(mine, lane == 0u ? 0u : lane - 1u);
    uint4 carry = canvasJoin(warp == 0u ? uint4(0u, 0u, 0u, 0u) : sums[warp - 1u], lane == 0u ? uint4(0u, 0u, 0u, 0u) : ahead);
    for (uint k = from; k < to; k++) {
        before[t * CanvasTreeRows + k] = carry;
        carry = canvasJoin(carry, canvas_order_rows.counts[t * CanvasTreeRows + k]);
        canvas_order_rows.counts[t * CanvasTreeRows + k] = uint4(0u, 0u, 0u, 0u);
    }
    if (g == 0u) {
        totals[t] = sums[warps - 1u];
        ends[t] = end;
        canvas_order_rows.reach[t] = 0u;
    }
}

// 4. The frame's totals over the trees (primitives, chunks, looks), and for each tree the trees that paint first
//    where the z ties.
system canvas_order_total
    after canvas_order_scan
    once
{
    list uint4 sum[1];
    list uint ties[CanvasMostTrees];

    uint trees = min(canvasTreeCount, CanvasMostTrees);
    uint4 all = uint4(0u, 0u, 0u, 0u);
    for (uint t = 0u; t < trees; t++) {
        all = canvasJoin(all, canvas_order_scan.totals[t]);
        uint mask = 0u;
        for (uint o = 0u; o < trees; o++)
            if (o != t && canvasTreeFirst(uiTrees[o], uiTrees[t])) mask |= 1u << o;
        ties[t] = mask;
    }
    all.x = min(all.x, MaxCanvasPrims);
    all.y = min(all.y, MaxCanvasInsts);
    sum[0] = all;
}

// 5. Each tree's hover and press, latched from ui2d's hits: what the pointer is over, what it left, and when.
system canvas_latch
    after ui2d_settle, canvas_ingest
    when canvasTreeCount > 0u
    each i < canvasTreeCount
{
    list CanvasPointing pointings[128];

    if (i >= UiMostTrees) return;
    CanvasPointing p = pointings[((uiHitFrame & 1u) ^ 1u) * UiMostTrees + i];
    uint top = hits[i].x;
    uint under = (top >> 16) != 0u ? uiTrees[i].bases.x + (top & 0xFFFFu) + 1u : 0u;
    if (under != p.hovered) {
        p.left = p.hovered;
        p.hovered = under;
        p.hoverAt = time;
    }
    if (uiTrees[i].press.x != p.presses) {
        p.presses = uiTrees[i].press.x;
        p.pressed = under;
        p.pressAt = time;
    }
    pointings[(uiHitFrame & 1u) * UiMostTrees + i] = p;
}

// 6. Each drawn row placed: its laid world under its tree's mount, its cut, and its paint with the latched hover and
//    press; where it lands in the paint order (its first slot in placed, its first chunk, whether a look comes before
//    it, which keeps it out of the opaque pre-pass); then its 64-primitive chunks.
system canvas_resolve
    after canvas_latch, canvas_order_total
    when canvas_order_total.sum[0].y > 0u
    each entity e (in CanvasItem item, in UiNode node)
{
    list CanvasPlacing resolved[16384];
    list uint2 chunks[16384];

    uint trees = min(canvasTreeCount, CanvasMostTrees);
    if ((item.pool.z & ItemIsLook) != 0u || item.pool.y == 0u || node.owner >= trees || node.paintRank >= CanvasTreeRows || !has<UiLaidWorld>(e)) return;
    UiTreeMount tree = uiTrees[node.owner];
    if (tree.more.z == 0u) return;
    uint4 order = canvasOrderOf(canvas_order_scan.before, canvas_order_scan.totals, canvas_order_scan.ends, trees, node.owner, node.paintRank,
        canvasZKey(tree, item), canvas_order_total.ties[node.owner]);
    uint total = canvas_order_total.sum[0].x;
    uint first = order.y;
    if (order.x + item.pool.y > total || first >= MaxCanvasInsts) return;

    UiWorld world = uiUnpackWorld(get<UiLaidWorld>(e.id));
    float4 laidBox = has<UiLaid>(e) ? get<UiLaid>(e.id).box : item.drawnBox;

    UiAffine mount; mount.basis = tree.basis; mount.origin = tree.origin.xy;
    UiAffine own; own.basis = item.basis; own.origin = item.origin.xy;
    UiAffine at = mount.then(world.place).then(own);
    float4 tint = tree.tint * float4(1.0, 1.0, 1.0, world.fade) * item.tint;

    float4 clip = tree.clip;
    if (world.cut.state == UiCutting)
        clip = canvasPixelCut(clip, mount.bounds(world.cut.rect));
    if ((item.pool.z & ItemClipsBit) != 0u)
        clip = canvasPixelCut(clip, at.bounds(item.clip));
    if (world.cut.state >= UiCutAway || (node.flags & UiFlagHidden) != 0u || tint.a <= 0.0 || clip.z <= clip.x || clip.w <= clip.y)
        clip = float4(-1e9, -1e9, -1e9, -1e9);

    uint4 paint = item.paint;
    CanvasPointing pt = canvas_latch.pointings[(uiHitFrame & 1u) * UiMostTrees + node.owner];
    uint me = e.id + 1u;
    if ((me == pt.hovered || me == pt.left) && item.pool.w == 2u) {
        paint.y = me == pt.hovered ? (paint.y | StateHovered) : (paint.y & ~StateHovered);
        paint.z = asuint(pt.hoverAt);
    }
    if (me == pt.pressed && item.pool.w == 2u)
        paint.w = asuint(pt.pressAt);

    float2 ax = at.basis.xy, ay = at.basis.zw;
    float det = abs(ax.x * ay.y - ax.y * ay.x);
    CanvasPlacing pl;
    pl.basis = at.basis;
    pl.origin = float4(at.origin, sqrt(det), 0.0);
    pl.tint = tint;
    pl.clip = clip;
    pl.range = uint4(item.pool.x, item.pool.y, order.x, 0u);
    pl.more = uint4(order.z != 0u ? 0u : AllowOpaque, total - 1u - order.x, 0u, order.x);
    pl.paint = paint;
    pl.drawn = item.drawnBox;
    pl.box = laidBox;

    resolved[first] = pl;
    uint wanted = (item.pool.y + 63u) / 64u;
    for (uint n = 0u; n < wanted && first + n < MaxCanvasInsts; n++)
        chunks[first + n] = uint2(first, n * 64u);
}

// 6b. Each look row: where it ends the run before it (runEnds, by how many looks come before it), and its laid box
//     placed by mount ∘ laid place ∘ its item's own transform, as its DrawRect (axis aligned, so a turned row draws its
//     bounds), its tint with every fade over it as Modulate, the pixels a unit covers as Unit, and its place in the
//     paint order, between the runs, as its DrawOrder. Its first primitive's colour (order.yz, packed, maybe a theme
//     role) colours it too, as it coloured the old stack. A row hidden, cut away or faded out keeps no DrawRect.
system canvas_look_rects
    after canvas_latch, canvas_order_total
    each entity e (in CanvasItem item, in UiNode node) with ItemLook
{
    list uint runEnds[MaxCanvasRuns];

    uint trees = min(canvasTreeCount, CanvasMostTrees);
    if (node.owner >= trees || node.paintRank >= CanvasTreeRows || !has<UiLaidWorld>(e) || uiTrees[node.owner].more.z == 0u) {
        remove DrawRect from e;
        return;
    }
    UiTreeMount tree = uiTrees[node.owner];
    uint4 order = canvasOrderOf(canvas_order_scan.before, canvas_order_scan.totals, canvas_order_scan.ends, trees, node.owner, node.paintRank,
        canvasZKey(tree, item), canvas_order_total.ties[node.owner]);
    if (order.z >= MaxCanvasRuns - 1u) {
        remove DrawRect from e;
        return;
    }
    runEnds[order.z] = order.x;

    UiWorld world = uiUnpackWorld(get<UiLaidWorld>(e.id));
    UiAffine mount; mount.basis = tree.basis; mount.origin = tree.origin.xy;
    UiAffine own; own.basis = item.basis; own.origin = item.origin.xy;
    UiAffine at = mount.then(world.place).then(own);
    float4 tint = tree.tint * float4(1.0, 1.0, 1.0, world.fade) * item.tint;
    if (!has<UiLaid>(e) || world.cut.state >= UiCutAway || (node.flags & UiFlagHidden) != 0u || tint.a <= 0.0) {
        remove DrawRect from e;
        return;
    }

    float4 b = at.bounds(get<UiLaid>(e.id).box);
    float2 ax = at.basis.xy, ay = at.basis.zw;
    float4 cut = tree.clip;
    if (world.cut.state == UiCutting)
        cut = canvasPixelCut(cut, mount.bounds(world.cut.rect));
    add DrawRect(rect: float4(b.xy, b.zw - b.xy), cut: cut) to e;
    add Modulate(colour: tint * canvasPainted(canvasUnpackHalf4(item.order.yz), item.paint)) to e;
    add Unit(pixels: max(sqrt(abs(ax.x * ay.y - ax.y * ay.x)), 1e-4)) to e;
    add Target(FinalFrame) to e;
    add DrawOrder(CanvasRunOrder + 2u * order.z + 1u) to e;
}

// 7. Expand each 64-primitive chunk into placed (ordered) and opaque (early-Z prepass) arrays
system canvas_expand
    after canvas_resolve, canvas_record
    when canvas_order_total.sum[0].y > 0u
    groups canvas_order_total.sum[0].y of 64
{
    list Drawn placed[65536];
    list Drawn opaque[65536];

    uint chunkIdx = _wg.x;
    if (chunkIdx >= MaxCanvasInsts) return;
    uint2 work = canvas_resolve.chunks[chunkIdx];
    CanvasPlacing at = canvas_resolve.resolved[work.x];
    uint k = work.y + _gid.x;
    if (k >= at.range.y) return;

    UiAffine place; place.basis = at.basis; place.origin = at.origin.xy;
    Drawn p = canvas_record.recordings[at.range.x + k];
    uint kind = p.more.z & 0xFFu;
    if (any(at.drawn != at.box))
        p = canvasFollowed(p, kind, at.drawn, at.box);

    float2 lo, hi;
    if (kind == KindTriangle) {
        float2 a = place.apply(p.a.xy), b = place.apply(p.a.zw), c = place.apply(p.b.xy);
        p.a = float4(a, b);
        p.b = float4(c, p.b.zw);
        lo = min(a, min(b, c));
        hi = max(a, max(b, c));
    } else {
        float2 centre = place.apply(p.a.xy);
        float2 x = place.turn(p.a.zw), y = place.turn(p.b.xy);
        p.a = float4(centre, x);
        p.b = float4(y, p.b.zw * at.origin.z);
        float2 reach = abs(x) + abs(y);
        lo = centre - reach;
        hi = centre + reach;
    }

    p.colours.xy = canvasPaintedPack(p.colours.xy, at.paint, at.tint);
    p.colours.zw = canvasPaintedPack(p.colours.zw, at.paint, at.tint);
    p.more.xy = canvasPaintedPack(p.more.xy, at.paint, at.tint);
    p.clip = at.clip;
    p.extra = float4(1.0 - float(at.more.w + k + 1u) * DepthStep, 0.0, 0.0, 0.0);

    uint outIdx = at.range.z + k;
    bool outside = hi.x + 1.0 <= at.clip.x || hi.y + 1.0 <= at.clip.y || lo.x - 1.0 >= at.clip.z || lo.y - 1.0 >= at.clip.w;
    float4 c0 = canvasUnpackHalf4(p.colours.xy);
    bool solid = kind == KindRect && p.more.w == NoTexture && p.b.z == 0.0 && p.b.w == 0.0
        && p.a.w == 0.0 && p.b.x == 0.0 && c0.a >= 1.0 && all(p.colours.xy == p.colours.zw)
        && canvasWhole(lo.x) && canvasWhole(lo.y) && canvasWhole(hi.x) && canvasWhole(hi.y);

    Drawn cut = p;
    cut.more.z = KindSkip;
    if (!outside && solid && (at.more.x & AllowOpaque) != 0u) {
        float2 cutLo = max(lo, at.clip.xy), cutHi = min(hi, at.clip.zw);
        if (all(cutHi > cutLo)) {
            cut.a = float4((cutLo + cutHi) * 0.5, (cutHi.x - cutLo.x) * 0.5, 0.0);
            cut.b = float4(0.0, (cutHi.y - cutLo.y) * 0.5, 0.0, 0.0);
            cut.more.z = KindRect | FlagExact;
        }
        outside = true;
    }

    uint opaqueIdx = at.more.y - k;
    if (opaqueIdx < MaxCanvasPrims)
        opaque[opaqueIdx] = cut;
    if (outside)
        p.more.z = KindSkip;
    if (outIdx < MaxCanvasPrims)
        placed[outIdx] = p;
}

// 8. Publish the expanded streams: each run of the paint order (cut at each look, canvas_look_rects' runEnds) onto a
//    draw entity of its own, a DynamicMesh slice of placed at its DrawOrder, and the opaque pre-pass onto one entity
//    under them all.
system canvas_bind_draws
    after canvas_expand, canvas_look_rects
    once
{
    list uint drawEntities[258];   // [0] runs with an entity, [1] the opaque entity, [2 + k] run k's entity

    uint4 sum = canvas_order_total.sum[0];
    uint n = sum.x;
    uint looks = min(sum.z, MaxCanvasRuns - 1u);
    uint runs = n == 0u ? 0u : looks + 1u;
    if (runs > 0u && drawEntities[1] == 0u) {
        let opq = spawn;
        add CanvasOpaqueLook(flags: 0u) to opq;
        add Target(FinalFrame) to opq;
        add DrawOrder(10u) to opq;
        drawEntities[1] = opq.id;
    }
    for (uint k = drawEntities[0]; k < runs; k++) {
        let ord = spawn;
        add Target(FinalFrame) to ord;
        drawEntities[2u + k] = ord.id;
    }
    drawEntities[0] = max(drawEntities[0], runs);

    for (uint k = 0u; k < drawEntities[0]; k++) {
        Entity run = entityOf(drawEntities[2u + k]);
        uint from = k == 0u ? 0u : min(canvas_look_rects.runEnds[k - 1u], n);
        uint to = k < looks ? min(canvas_look_rects.runEnds[k], n) : n;
        uint2 r = k < runs && to > from ? uint2(from, to - from) : uint2(0u, 0u);
        if (r.y == 0u || r.x + r.y > n) {
            remove DynamicMesh from run;
            continue;
        }
        add CanvasLook(glyphAtlasIdx: canvasGlyphAtlasIdx, flags: 0u) to run;
        add DrawOrder(CanvasRunOrder + 2u * k) to run;
        FrameSlice<Drawn> slice;
        slice.baseAddr = uint64_t(canvas_expand.placed) + uint64_t(r.x) * uint64_t(sizeof(Drawn));
        slice.count = r.y;
        add DynamicMesh(slice) to run;
    }

    if (drawEntities[1] == 0u) return;
    Entity opqEnt = entityOf(drawEntities[1]);
    if (n == 0u) {
        remove DynamicMesh from opqEnt;
        return;
    }
    FrameSlice<Drawn> opqSlice;
    opqSlice.baseAddr = uint64_t(canvas_expand.opaque);
    opqSlice.count = n;
    add DynamicMesh(opqSlice) to opqEnt;
}

// ── Doll 2 Corner Systems (Vertex Stages over DynamicMesh) ───────────────────
void canvasPlaceCorner(inout SpineCorner c, Drawn p) {
    uint kind = p.more.z & 0xFFu;
    float depth = p.extra.x;
    if (kind == KindSkip) {
        c.place(float4(-2.0, -2.0, 2.0, 1.0), float2(0.0, 0.0), float2(0.0, 0.0), float2(0.0, 0.0), float3(0.0, 0.0, 0.0), float3(0.0, 0.0, 0.0));
        return;
    }

    float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));
    if (kind == KindTriangle) {
        uint k = c.index % 6u;
        uint at = k < 3u ? k : 0u;
        float2 px = at == 0u ? p.a.xy : (at == 1u ? p.a.zw : p.b.xy);
        float2 uv = at == 0u ? p.uv.xy : (at == 1u ? p.uv.zw : p.b.zw);
        float4 col = at == 0u ? canvasUnpackHalf4(p.colours.xy)
                   : (at == 1u ? canvasUnpackHalf4(p.colours.zw) : canvasUnpackHalf4(p.more.xy));
        float2 ndc = px * invScreen - 1.0;
        c.place(float4(ndc.x, -ndc.y, depth, 1.0), uv, canvasLoopBlinnUv(at), float2(1.0, 1.0), float3(px, col.a), col.rgb);
        return;
    }

    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 q = quadUv[c.index % 6u];
    float2 cc = q * 2.0 - 1.0;
    float2 axisX = p.a.zw, axisY = p.b.xy;
    float2 halfSz = float2(length(axisX), length(axisY));
    float pad = (kind == KindTexture || kind == KindHalo || (p.more.z & FlagExact) != 0u) ? 0.0 : 1.0;
    float2 grown = halfSz + pad;
    float2 dirX = axisX / max(halfSz.x, 1e-6);
    float2 dirY = axisY / max(halfSz.y, 1e-6);
    float2 px = p.a.xy + dirX * (cc.x * grown.x) + dirY * (cc.y * grown.y);
    float2 local = cc * grown;
    float2 t = saturate(local / max(halfSz, float2(1e-6, 1e-6)) * 0.5 + 0.5);
    float2 uv = lerp(p.uv.xy, p.uv.zw, t);
    if (kind == KindHalo)
        uv = lerp(p.uv.xy, p.uv.zw, cc * halfSz / max(halfSz - p.b.z, float2(1e-6, 1e-6)) * 0.5 + 0.5);
    float along = (p.more.z & FlagVertical) != 0u ? t.y : t.x;
    float4 col = lerp(canvasUnpackHalf4(p.colours.xy), canvasUnpackHalf4(p.colours.zw), along);
    float2 ndc = px * invScreen - 1.0;
    c.place(float4(ndc.x, -ndc.y, depth, 1.0), uv, local, halfSz, float3(px, col.a), col.rgb);
}

system canvas_corners
    each corner c < 6 of Drawn p of entity e (in CanvasLook look)
{
    canvasPlaceCorner(c, p);
}

system canvas_opaque_corners
    each corner c < 6 of Drawn p of entity e (in CanvasOpaqueLook look)
{
    canvasPlaceCorner(c, p);
}

// ── Pure SDF & Halo Helpers (Doll 3) ─────────────────────────────────────────
float canvasSdfBox(float2 p, float2 halfSz, float radius) {
    float r = min(radius, min(halfSz.x, halfSz.y));
    float2 q = abs(p) - (halfSz - float2(r, r));
    return length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - r;
}

float canvasSdfFilled(float d) {
    return saturate(0.5 - d);
}

float canvasLoopBlinn(float2 uv, float signDir) {
    float f = uv.x * uv.x - uv.y;
    float g = length(float2(ddx(f), ddy(f)));
    return saturate(0.5 - (f * signDir) / max(g, 1e-6));
}

float4 canvasHaloOf(Drawn p, float2 halfSz, float2 uv, float4 colour, uint glyphAtlasIdx) {
    float sigma = max(p.b.w, 0.5);
    float2 inner = max(halfSz - p.b.z, float2(1e-6, 1e-6));
    float2 uvPerPixel = (p.uv.zw - p.uv.xy) / (inner * 2.0);
    float spacing = min(0.6 * sigma, 2.0);
    int reach = min((int)ceil(3.0 * sigma / spacing), 12);
    float sum = 0.0, weights = 0.0;
    for (int y = -reach; y <= reach; y++) {
        for (int x = -reach; x <= reach; x++) {
            float2 offset = float2(float(x), float(y)) * spacing;
            float w = exp(-0.5 * dot(offset, offset) / (sigma * sigma));
            float2 at = uv + offset * uvPerPixel;
            bool inside = all(at >= p.uv.xy) && all(at <= p.uv.zw);
            sum += w * (inside ? canvasSampleTex(p.more.w, at, glyphAtlasIdx).a : 0.0);
            weights += w;
        }
    }
    colour.a *= saturate(sum / max(weights, 1e-6) * (float(p.more.z >> 16) / 1000.0));
    return colour;
}

// ── Doll 3 Fragment Systems ──────────────────────────────────────────────────

// Opaque early-Z pre-pass: pixel-aligned plain rects, pre-clipped in canvas_expand
[Opaque] [OrderDepth]
system canvas_prepass_look
    each fragment px of entity e (in CanvasOpaqueLook look, in DynamicMesh mesh)
{
    merge float4(px.normal, 1.0) into e.target;
}

// Ordered canvas look: box, disc, ring, halo, Loop-Blinn curve, bindless texture & glyph pages
[OrderDepth]
system canvas_ordered_look
    each fragment px of entity e (in CanvasLook look, in DynamicMesh mesh)
{
    Drawn p = mesh.at<Drawn>(px.primId);
    // Hardware derivatives in uniform control flow before any branch
    float curveCover = canvasLoopBlinn(px.local, (p.more.z & FlagConcave) != 0u ? -1.0 : 1.0);

    float2 at = px.worldPos.xy;
    if (at.x < p.clip.x || at.y < p.clip.y || at.x >= p.clip.z || at.y >= p.clip.w) {
        discard;
    }

    float4 vertCol = float4(px.normal, px.worldPos.z);
    uint kind = p.more.z & 0xFFu;
    float2 halfSz = float2(length(p.a.zw), length(p.b.xy));
    float radius = p.b.z;
    float stroke = p.b.w;

    float4 result;
    if (kind == KindHalo) {
        result = canvasHaloOf(p, halfSz, px.uv, vertCol, look.glyphAtlasIdx);
    } else {
        float cover = 1.0;
        if (kind == KindTriangle && (p.more.z & FlagCurve) != 0u) {
            cover = curveCover;
        } else if (kind == KindRect) {
            float d = canvasSdfBox(px.local, halfSz, radius);
            cover = stroke > 0.0 ? (canvasSdfFilled(d) - canvasSdfFilled(d + stroke)) : canvasSdfFilled(d);
        } else if (kind == KindDisc) {
            float d = (length(px.local / max(halfSz, float2(1e-6, 1e-6))) - 1.0) * min(halfSz.x, halfSz.y);
            cover = stroke > 0.0 ? (canvasSdfFilled(d) - canvasSdfFilled(d + stroke)) : canvasSdfFilled(d);
        }

        result = vertCol;
        if (p.more.w != NoTexture)
            result *= canvasSampleTex(p.more.w, px.uv, look.glyphAtlasIdx);
        result.a *= cover;
    }
    merge result into e.target with blend mix;
}
