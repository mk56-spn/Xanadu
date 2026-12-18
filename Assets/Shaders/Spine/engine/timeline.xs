module engine.timeline;

// GPU Timeline Engine on the 3-Doll Spine (full parity with Engine/timeline/marks.xs + pick.xs):
// - Doll 1 picking systems (`timeline_clear_pick`, `timeline_bid`, `timeline_name`, `timeline_part`, `timeline_cover`)
//   writing `picked[4]` and `covered[4096]` outboxes;
// - Doll 1 `timeline_bind_marks` publishing `marks` inbox into a DynamicMesh entity;
// - Doll 2 `timeline_corners` placing all 11 mark kinds;
// - Doll 3 `timeline_look`.

public const uint TL_LINE        = 0u;
public const uint TL_PLAYHEAD    = 1u;
public const uint TL_KEY_SQUARE  = 2u;
public const uint TL_KEY_DIAMOND = 3u;
public const uint TL_KEY_CIRCLE  = 4u;
public const uint TL_BAND        = 5u;
public const uint TL_STEP_BAND   = 6u;
public const uint TL_BAR         = 7u;
public const uint TL_HAIRLINE    = 8u;
public const uint TL_GRADIENT    = 9u;
public const uint TL_POLYGON     = 10u;

public const uint TL_CLAMPED     = 1u;
public const uint TL_PIXELS      = 2u;
public const uint TL_OUTLINE     = 4u;
public const uint TL_EDGE_START  = 8u;
public const uint TL_EDGE_END    = 16u;

public const uint TL_SAMPLES     = 49u;
public const float TL_ROW_PAD    = 4.0;
public const float TL_HAIR_HALF  = 0.75;
public const float TL_MIN_SHAPE  = 12.0;
public const float TL_STEP_TICK  = 2.0;

public const uint TL_SPAN        = 1u;
public const uint TL_SELECTABLE  = 2u;
public const uint TL_NONE        = 0xFFFFFFFFu;
public const uint TL_PANEL       = 1u;
public const uint TL_SCRUB       = 2u;
public const uint TL_TIME_BAR    = 4u;
public const uint TL_ROW_BAR     = 8u;
public const uint TL_BODY        = 16u;

public struct TimelineMark {
    float4 place;   // from, to (ms or px), top, bottom (px); polygon: anchorX, 0, anchorY, cornerCount
    float4 colour;
    float4 other;   // band backwards colour; playhead tab size in x; bar end pad in xy + min width in z; gradient bottom; key ring x + shift y
    uint4 look;     // kind, curve/point start, flags, width/radius/thickness (float bits)
};

public struct TimelinePickable {
    float4 time;    // from ms, to ms, reach px, half marker size
    float4 area;    // fixed: min x, y, max x, y
    uint4 what;     // lane + 1 (0 fixed), group rank, SPAN | SELECTABLE, spare
};

public component TimelineLook {
    uint flags;
}

inbox TimelineMark tlMarks;
inbox float tlCurves;
inbox float2 tlPoints;
inbox TimelinePickable tlPickables;

[Default(0)] uniform uint tlMarkCount;
[Default(0)] uniform uint tlPickableCount;
[Default(0, 0)] uniform float2 tlOrigin;
[Default(1, 1)] uniform float2 tlArea;
[Default(0, 0)] uniform float2 tlTargetCorner;
[Default(1, 1)] uniform float2 tlTargetSize;
[Default(0, 1000, 0, 1)] uniform float4 tlAxis;

[Default(0, 0)] uniform float2 tlPointer;
[Default(0, 0, 0, 0)] uniform float4 tlPanel;
[Default(0, 0, 0, 0)] uniform float4 tlScrubBand;
[Default(0, 0, 0, 0)] uniform float4 tlTimeBar;
[Default(0, 0, 0, 0)] uniform float4 tlRowBar;
[Default(0, 0, 0, 0)] uniform float4 tlBody;
[Default(0, 0, 0, 0)] uniform float4 tlLabels;
[Default(1, 0, 0, 0)] uniform float4 tlRows;
[Default(0, 0, 0, 0)] uniform float4 tlBox;
[Default(0)] uniform uint tlStamp;

outbox uint4 tlPicked[4];
outbox uint tlCovered[4096];

// ── Shared Pure Timeline Helpers ─────────────────────────────────────────────
public float tlXOf(float ms) {
    return tlAxis.z + (ms - tlAxis.x) / max(tlAxis.y - tlAxis.x, 1e-6) * (tlAxis.w - tlAxis.z);
}
public float tlWidthOf(TimelineMark m) { return asfloat(m.look.w); }
public bool tlShows(float ms) { return ms >= tlAxis.x - 1.0 && ms <= tlAxis.y + 1.0; }

public float2 tlAcross(TimelineMark m) {
    if ((m.look.z & TL_PIXELS) != 0u) return m.place.xy;
    float2 x = float2(tlXOf(m.place.x), tlXOf(m.place.y)) + m.other.xy;
    if (m.look.x == TL_BAR && x.y - x.x < m.other.z)
        x = (x.x + x.y) * 0.5 + float2(-0.5, 0.5) * m.other.z;
    float w = tlWidthOf(m);
    if ((m.look.z & TL_EDGE_START) != 0u) x.y = x.x + w;
    if ((m.look.z & TL_EDGE_END) != 0u) x.x = x.y - w;
    return x;
}

public float4 tlExtent(TimelineMark m) {
    uint kind = m.look.x;
    float w = tlWidthOf(m), top = m.place.z, bottom = m.place.w;
    if (kind == TL_LINE || kind == TL_PLAYHEAD) {
        if (!tlShows(m.place.x)) return float4(0.0, 0.0, 0.0, 0.0);
        float x = tlXOf(m.place.x);
        if ((m.look.z & TL_CLAMPED) != 0u || kind == TL_PLAYHEAD)
            x = clamp(x, tlAxis.z, tlAxis.w);
        float reach = kind == TL_PLAYHEAD ? max(w, m.other.x) * 0.5 + 1.0 : w * 0.5 + 1.0;
        return float4(x - reach, top - (kind == TL_PLAYHEAD ? 4.0 : 0.0), x + reach, bottom);
    }
    if (kind <= TL_KEY_CIRCLE) {
        if (!tlShows(m.place.x)) return float4(0.0, 0.0, 0.0, 0.0);
        float2 c = float2(tlXOf(m.place.x) + m.other.y, (top + bottom) * 0.5);
        float reach = w + max(m.other.x, 0.0) + 1.0;
        return float4(c - reach, c + reach);
    }
    if (kind == TL_POLYGON) {
        float2 anchor = float2((m.look.z & TL_PIXELS) != 0u ? m.place.x : tlXOf(m.place.x), m.place.z);
        float2 lo = float2(1e9, 1e9), hi = float2(-1e9, -1e9);
        uint n = uint(m.place.w);
        for (uint k = 0u; k < n; k++) {
            float2 pt = tlPoints[m.look.y + k];
            lo = min(lo, pt);
            hi = max(hi, pt);
        }
        return n > 0u ? float4(anchor + lo - 1.0, anchor + hi + 1.0) : float4(0.0, 0.0, 0.0, 0.0);
    }
    if (kind == TL_BAR || kind == TL_GRADIENT) {
        float2 x = tlAcross(m);
        if ((m.look.z & TL_PIXELS) == 0u)
            x = float2(max(x.x, tlAxis.z), min(x.y, tlAxis.w));
        return x.y > x.x ? float4(x.x, top, x.y, bottom) : float4(0.0, 0.0, 0.0, 0.0);
    }
    float from = max(tlXOf(m.place.x), tlAxis.z), to = min(tlXOf(m.place.y), tlAxis.w);
    return to > from ? float4(from, top, to, bottom) : float4(0.0, 0.0, 0.0, 0.0);
}

bool tlInRect(float2 p, float4 r) { return p.x >= r.x && p.y >= r.y && p.x < r.z && p.y < r.w; }
bool tlTouches(float4 a, float4 b) { return a.x <= b.z && b.x <= a.z && a.y <= b.w && b.y <= a.w; }

uint tlLaneAt(float2 p) {
    float h = max(tlRows.x, 1e-3);
    if (p.x < tlLabels.x || p.x > tlBody.z || p.y < tlBody.y || p.y >= tlBody.y + tlRows.z * h)
        return TL_NONE;
    uint lane = uint(tlRows.y) + uint((p.y - tlBody.y) / h);
    return lane < uint(tlRows.w) ? lane : TL_NONE;
}
bool tlLaneShown(uint lane) {
    return lane >= uint(tlRows.y) && lane < uint(tlRows.y + tlRows.z) && lane < uint(tlRows.w);
}
bool tlInPlay(TimelinePickable it, out uint slot) {
    slot = it.what.x == 0u ? 0u : 1u;
    if (slot == 0u) return tlInRect(tlPointer, it.area);
    uint lane = it.what.x - 1u;
    return lane == tlLaneAt(tlPointer) && tlLaneShown(lane) && tlInRect(tlPointer, tlBody);
}
uint tlDistanceTo(TimelinePickable it) {
    if ((it.what.z & TL_SPAN) != 0u) {
        float left = tlXOf(it.time.x), right = tlXOf(it.time.y);
        return tlPointer.x >= left - it.time.z && tlPointer.x <= right + it.time.z ? 0u : TL_NONE;
    }
    float d = abs(tlPointer.x - tlXOf(it.time.x));
    return d <= it.time.z ? 1u + min(uint(d * 100.0), 0xFFFEu) : TL_NONE;
}

// ── Doll 1 Picking & Draw Binding Systems ────────────────────────────────────
system timeline_clear_pick
    when tlPickableCount > 0u || tlMarkCount > 0u
    each i < 4
{
    uint bands = (tlInRect(tlPointer, tlPanel) ? TL_PANEL : 0u)
        | (tlInRect(tlPointer, tlScrubBand) ? TL_SCRUB : 0u)
        | (tlInRect(tlPointer, tlTimeBar) ? TL_TIME_BAR : 0u)
        | (tlInRect(tlPointer, tlRowBar) ? TL_ROW_BAR : 0u)
        | (tlInRect(tlPointer, tlBody) ? TL_BODY : 0u);
    if (i == 0u) {
        tlPicked[0] = uint4(bands, tlLaneAt(tlPointer), TL_NONE, TL_NONE);
        tlCovered[0] = 0u;
    } else if (i == 1u) {
        tlPicked[1] = uint4(TL_NONE, TL_NONE, 0u, 0u);
    } else if (i == 2u) {
        tlPicked[2] = uint4(asuint(tlBox.z), asuint(tlBox.w), tlStamp, 0u);
    } else {
        tlPicked[3] = uint4(asuint(tlPointer.x), asuint(tlPointer.y), asuint(tlBox.x), asuint(tlBox.y));
    }
}

system timeline_bid
    after timeline_clear_pick
    when tlPickableCount > 0u
    each i < tlPickableCount
{
    TimelinePickable it = tlPickables[i];
    uint slot = 0u;
    uint d = tlDistanceTo(it);
    if (d == TL_NONE || !tlInPlay(it, slot)) return;
    uint bid = (it.what.y << 16) | min(d, 0xFFFFu);
    uint prev;
    if (slot == 0u) InterlockedMin(tlPicked[0].z, bid, prev);
    else InterlockedMin(tlPicked[0].w, bid, prev);
}

system timeline_name
    after timeline_bid
    when tlPickableCount > 0u
    each i < tlPickableCount
{
    TimelinePickable it = tlPickables[i];
    uint slot = 0u;
    uint d = tlDistanceTo(it);
    uint best = slot == 0u ? tlPicked[0].z : tlPicked[0].w;
    if (d == TL_NONE || !tlInPlay(it, slot) || ((it.what.y << 16) | min(d, 0xFFFFu)) != best) return;
    uint key = (it.what.z & TL_SPAN) != 0u ? i : (0x7FFFFFFFu - i);
    uint prev;
    if (slot == 0u) InterlockedMin(tlPicked[1].x, key, prev);
    else InterlockedMin(tlPicked[1].y, key, prev);
}

system timeline_part
    after timeline_name
    when tlPickableCount > 0u
    each slot < 2
{
    uint tie = slot == 0u ? tlPicked[1].x : tlPicked[1].y;
    if (tie == TL_NONE) return;
    uint idx = tie >= 0x40000000u ? (0x7FFFFFFFu - tie) : tie;
    if (slot == 0u) tlPicked[1].x = idx; else tlPicked[1].y = idx;
    TimelinePickable it = tlPickables[idx];
    uint grabbed = 0u;
    if ((it.what.z & TL_SPAN) != 0u) {
        float left = tlXOf(it.time.x), right = tlXOf(it.time.y);
        float toLeft = abs(tlPointer.x - left), toRight = abs(tlPointer.x - right);
        if (min(toLeft, toRight) <= it.time.z)
            grabbed = toLeft <= toRight ? 1u : 2u;
    }
    if (slot == 0u) tlPicked[1].z = grabbed; else tlPicked[1].w = grabbed;
}

system timeline_cover
    after timeline_clear_pick
    when tlPickableCount > 0u
    each i < tlPickableCount
{
    TimelinePickable it = tlPickables[i];
    if (tlBox.z <= tlBox.x || (it.what.z & TL_SELECTABLE) == 0u || !tlShows(it.time.x)) return;
    float middle;
    if (it.what.x > 0u) {
        float4 row = float4(tlBody.x, tlBody.y + float(it.what.x - 1u) * tlRows.x, tlBody.z, tlBody.y + float(it.what.x) * tlRows.x);
        if (!tlTouches(tlBox, row)) return;
        middle = (row.y + row.w) * 0.5;
    } else {
        middle = (it.area.y + it.area.w) * 0.5 + tlRows.y * tlRows.x;
    }
    float2 c = float2(tlXOf(it.time.x), middle);
    if (!tlTouches(tlBox, float4(c - it.time.w, c + it.time.w))) return;
    uint at;
    InterlockedAdd(tlCovered[0], 1u, at);
    if (1u + at < 4096u) tlCovered[1u + at] = i;
}

system timeline_bind_marks
    after timeline_clear_pick
    when tlMarkCount > 0u
    once
{
    list uint tlEntity[1];
    if (tlEntity[0] == 0u) {
        let e = spawn;
        add TimelineLook(flags: 0u) to e;
        add Target(FinalFrame) to e;
        add DrawOrder(200u) to e;
        tlEntity[0] = e.id;
    }
    Entity ent = entityOf(tlEntity[0]);
    FrameSlice<TimelineMark> slice;
    slice.baseAddr = uint64_t(tlMarks);
    slice.count = tlMarkCount;
    add DynamicMesh(slice) to ent;
}

// ── Doll 2 Corner System ─────────────────────────────────────────────────────
system timeline_corners
    each corner c < 6 of TimelineMark m of entity e (in TimelineLook look)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float4 r = tlExtent(m);
    if (r.z <= r.x || r.w <= r.y) {
        c.place(float4(-2.0, -2.0, 2.0, 1.0), float2(0.0, 0.0), float2(0.0, 0.0), float2(0.0, 0.0), float3(0.0, 0.0, 0.0), float3(0.0, 0.0, 1.0));
    } else {
        float2 uv = quadUv[c.index % 6u];
        float2 p = lerp(r.xy, r.zw, uv);
        float2 onTarget = tlTargetCorner + (p - tlOrigin) * tlTargetSize / max(tlArea, float2(1e-6, 1e-6));
        c.place(onTarget, uv, p, r.zw - r.xy);
    }
}

float tlRectCoverage(float4 r, float2 p) {
    float2 d = max(r.xy - p, p - r.zw);
    return saturate(0.5 - max(d.x, d.y));
}

float tlPolyDistance(uint start, uint count, float2 p) {
    float d2 = 1e20;
    float s = 1.0;
    for (uint i = 0u, j = count - 1u; i < count; j = i, i++) {
        float2 a = tlPoints[start + j];
        float2 b = tlPoints[start + i];
        float2 e = b - a;
        float2 w = p - a;
        float2 q = w - e * saturate(dot(w, e) / max(dot(e, e), 1e-12));
        d2 = min(d2, dot(q, q));
        bool c1 = p.y >= a.y;
        bool c2 = p.y < b.y;
        bool c3 = e.x * w.y > e.y * w.x;
        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
    }
    return s * sqrt(d2);
}

system timeline_look
    each fragment px of entity e (in TimelineLook look, in DynamicMesh mesh)
{
    TimelineMark m = mesh.at<TimelineMark>(px.primId);
    float2 p = px.local;
    uint kind = m.look.x;
    float w = tlWidthOf(m), top = m.place.z, bottom = m.place.w, middle = (top + bottom) * 0.5;
    float cover = 0.0;
    float4 c = m.colour;

    if (kind == TL_LINE || kind == TL_PLAYHEAD) {
        float x = tlXOf(m.place.x);
        if ((m.look.z & TL_CLAMPED) != 0u || kind == TL_PLAYHEAD)
            x = clamp(x, tlAxis.z, tlAxis.w);
        cover = tlRectCoverage(float4(x - w * 0.5, top, x + w * 0.5, bottom), p);
        if (kind == TL_PLAYHEAD && m.other.x > 0.0)
            cover = max(cover, tlRectCoverage(float4(x - m.other.x * 0.5, top - 4.0, x + m.other.x * 0.5, top - 4.0 + m.other.x), p));
    } else if (kind <= TL_KEY_CIRCLE) {
        float2 d = abs(p - float2(tlXOf(m.place.x) + m.other.y, middle));
        float edge = kind == TL_KEY_SQUARE ? max(d.x, d.y) : (kind == TL_KEY_DIAMOND ? (d.x + d.y) * 0.70710678 : length(d));
        float r = kind == TL_KEY_DIAMOND ? w * 0.70710678 : w;
        cover = (m.look.z & TL_OUTLINE) != 0u ? saturate(m.other.x * 0.5 + 0.5 - abs(r - edge)) : saturate(r - edge + 0.5);
    } else if (kind == TL_BAR || kind == TL_GRADIENT) {
        float2 x = tlAcross(m);
        cover = tlRectCoverage(float4(x.x, top, x.y, bottom), p);
        if ((m.look.z & TL_OUTLINE) != 0u)
            cover = min(cover, 1.0 - tlRectCoverage(float4(x.x + w, top + w, x.y - w, bottom - w), p));
        if (kind == TL_GRADIENT)
            c = lerp(m.colour, m.other, saturate((p.y - top) / max(bottom - top, 1.0)));
    } else if (kind == TL_POLYGON) {
        float2 anchor = float2((m.look.z & TL_PIXELS) != 0u ? m.place.x : tlXOf(m.place.x), m.place.z);
        cover = saturate(0.5 - tlPolyDistance(m.look.y, uint(m.place.w), p - anchor));
    } else {
        float from = tlXOf(m.place.x), to = tlXOf(m.place.y);
        float halfH = TL_HAIR_HALF;
        if (kind == TL_STEP_BAND && to - from >= TL_MIN_SHAPE && p.x >= to - TL_STEP_TICK) {
            halfH = (bottom - top) * 0.5 - 1.0;
        } else if (kind == TL_BAND && to - from >= TL_MIN_SHAPE) {
            float u = saturate((p.x - from) / max(to - from, 1e-6)) * float(TL_SAMPLES - 1u);
            uint a = uint(floor(u));
            uint b = min(a + 1u, TL_SAMPLES - 1u);
            float spd = lerp(tlCurves[m.look.y + a], tlCurves[m.look.y + b], u - float(a));
            if (spd < 0.0) c = m.other;
            halfH = max(TL_HAIR_HALF, abs(spd) * max((bottom - top) * 0.5 - TL_ROW_PAD, TL_HAIR_HALF));
        }
        cover = tlRectCoverage(float4(from, middle - halfH, to, middle + halfH), p);
    }

    if (cover <= 0.0) discard;
    merge float4(c.rgb, c.a * cover) into e.target with blend mix;
}
