module ui.ui3d_gizmo;
use engine.input;
use engine.view;
use engine.mesh;
import xanadu.space;

// A 3D move/rotate gizmo attached to an entity wearing Transform (engine.mesh): three axis arrows, three plane handles
// and three rotation rings, constant screen size at any distance. Everything is on the GPU: the pointer ray through the
// active view picks the closest handle within GizmoPickPixels, hover highlights it, and dragging projects the ray onto
// the handle's axis, plane or ring, writing the target's Transform in place and emitting GizmoDragStart / GizmoDragged
// / GizmoDragEnd (a later undo journal records them). The rings rewrite the Euler angles (radians, x then y then z);
// with Gizmo.local = 1 the handles use the target's own axes, else the world's. An optional GizmoSnap component snaps
// dragging to `step` (scene units for moving, radians for turning).
//
// Drawing uses the ordinary draw path: the primitives are a DynamicMesh of world-projected screen quads with clip
// depths and a corner system, drawn `into` uiGizmoLayer by an [Opaque] look (depth-tested against the gizmo itself),
// then sampled onto FinalFrame at a high DrawOrder with a tight composite rect. The interaction system's mesh lives in a
// kept pool Buffer and is rebuilt only when the pointer, the view, the target's transform or the gizmo's space changes,
// so an idle gizmo costs almost nothing; the two pool entities (raw mesh and composite) are spawned per target.

// ── Public API ───────────────────────────────────────────────────────────────
public const uint GizmoAxisX = 0u;
public const uint GizmoAxisY = 1u;
public const uint GizmoAxisZ = 2u;
public const uint GizmoPlaneXY = 3u;
public const uint GizmoPlaneYZ = 4u;
public const uint GizmoPlaneZX = 5u;
public const uint GizmoRingX = 6u;
public const uint GizmoRingY = 7u;
public const uint GizmoRingZ = 8u;
public const uint GizmoHandleNone = 0xFFFFFFFFu;

/// Screen lengths of the handles, in 1920×1080 design pixels at the gizmo's origin (scaled with the target's height).
public const float GizmoAxisPixels = 92.0;
public const float GizmoRingPixels = 78.0;

/// Attach a gizmo to an entity wearing Transform (engine.mesh). local = 0 uses the world axes, 1 the target's own.
public component Gizmo {
    uint local = 0;
}
/// Optional: snap a gizmo's drags, moving to `move` scene units and turning to `turn` radians (0: that one free).
public component GizmoSnap {
    float move = 0.25;
    float turn = 0.2617994;
}

/// A drag began on `target`'s gizmo: the handle (GizmoAxisX..GizmoRingZ), the space (1 local), and the transform it
/// started from.
public event GizmoDragStart {
    Entity target;
    uint handle;
    uint local;
    float3 position;
    float3 angles;
}
/// A drag moved the target: the transform it started from and the one it has now, and the total drag amount (axis:
/// signed scene units; plane: scene units in the plane; ring: signed radians).
public event GizmoDragged {
    Entity target;
    uint handle;
    uint local;
    float3 fromPosition;
    float3 fromAngles;
    float3 position;
    float3 angles;
    float amount;
}
/// A drag ended: the transform it started from and the one it ended on. cancelled = 1 when Escape or the right
/// button called it off; the target is then back on its start transform (position == fromPosition).
public event GizmoDragEnd {
    Entity target;
    uint handle;
    uint local;
    float3 fromPosition;
    float3 fromAngles;
    float3 position;
    float3 angles;
    uint cancelled;
}

/// The handle being dragged on `target`, or GizmoHandleNone.
public uint gizmoDragging(Entity target)
{
    if (!has<GizmoState>(target)) return GizmoHandleNone;
    return get<GizmoState>(target).drag;
}

/// The handle under the pointer on `target`, or GizmoHandleNone.
public uint gizmoHoverHandle(Entity target)
{
    if (!has<GizmoState>(target)) return GizmoHandleNone;
    return get<GizmoState>(target).hover;
}

/// Switch `target`'s gizmo between world axes (false) and its own axes (true).
public void gizmoSetLocal(Entity target, bool local)
{
    if (!has<Gizmo>(target)) return;
    at<Gizmo>(target)->local = local ? 1u : 0u;
}

/// Scene units one design pixel covers at `o` through view `v`: GizmoRingPixels * this is the ring's radius there.
public float gizmoWorldPerPixel(View v, float3 o)
{
    float ppw = gizmoPixelsPerWorld(v, o);
    return ppw > 1e-4 ? gizmoScale() / ppw : 0.0;
}

// ── Internal state and rendering components ──────────────────────────────────
// Per target: the persistent interaction state and the two internal entities it drives (raw mesh and composite).
component GizmoState {
    uint slot;
    uint hover = 0xFFFFFFFFu;
    uint drag = 0xFFFFFFFFu;
    uint dragLocal;
    uint lastValid;
    uint lastLocal;
    uint viewHash;
    uint lastHeld;
    uint lastPressed;
    uint lastReleased;
    float2 lastAt;
    float3 lastOffset;
    float3 lastAngles;
    float3 dragOrigin;
    float3 dragAxis;
    float3 dragPoint;
    float3 dragU;
    float3 dragV;
    float3 dragStartOffset;
    float3 dragStartAngles;
    float dragT0;
    float dragAmount;
    float dragTurn;
    uint dragGroup;
}

/// Optional host-edit channel (IDE builds with step 4): when gizmoHostMode[0] != 0, drags report their moves via
/// gizmoEditOut so the host sends grouped SpineEdit.Move rows through the GPU undo journal instead of mutating
/// Transform in place. Non-IDE worlds leave gizmoHostMode empty and mutate Transform directly on the GPU.
public inbox uint gizmoHostMode[1];
public outbox uint gizmoEditOut[8];

/// Data of a gizmo's raw mesh entity and its composite entity: its kept pool slot and its screen bounding box.
component GizmoLayer {
    uint slot;
    float4 rect;
}
link component GizmoView { Entity target; }
link component GizmoShow { Entity target; }
link component GizmoOwner { Entity target; }

/// One gizmo screen quad: four corners (pixel x, y and raw clip z, w), its local extent, params and style.
struct GizmoPrim {
    float4 c0;
    float4 c1;
    float4 c2;
    float4 c3;
    float2 size;
    float2 params;
    float4 colour;
    uint kind;
    uint handle;
    uint state;
    uint pad;
};

// ── Pools and constants ──────────────────────────────────────────────────────
// The gizmo's own offscreen surface: depth-tested against nothing but itself, cleared transparent every frame.
pool Surface uiGizmoLayer[1] { format: rgba8unorm, size: screen, depthStencil: true, life: one_frame };

const uint GizmoMaxSlots = 16u;
const uint GizmoRingSegments = 40u;
const uint GizmoPrimsPerGizmo = 6u + 3u * GizmoRingSegments;
const uint GizmoDrawOrder = 0x7FFFFFFFu;

// Kept geometry, a slot per gizmo, so an idle gizmo's mesh stays valid without rebuilding from the frame arena.
pool Buffer uiGizmoMesh[1] { type: GizmoPrim, rows: GizmoMaxSlots * GizmoPrimsPerGizmo };
pool Buffer uiGizmoSlots[1] { type: uint, rows: 1 };

const float GizmoPickPixels = 9.0;
const float GizmoPlaneOffsetPixels = 22.0;
const float GizmoPlaneSizePixels = 26.0;
// Rings draw their depth this many ring radii farther off, so arrows and planes win where they cross (an edge-on ring
// lies over the two arrows in its plane); rings still hide each other.
const float GizmoRingPush = 1.3;
const float GizmoTau = 6.2831853;

// ── Projection and ray helpers ───────────────────────────────────────────────
struct GizmoScreen {
    float2 px;
    float z;
    float w;
};

/// Target pixels per design pixel: the handles are sized for a 1080-pixel-high target.
float gizmoScale()
{
    return max(screenSize.y, 1.0) / 1080.0;
}

bool gizmoPerspective(View v)
{
    return dot(v.row3.xyz, v.row3.xyz) > 0.5;
}

GizmoScreen gizmoProject(View v, float3 p)
{
    float4 c = viewClip(v, p);
    GizmoScreen s;
    s.w = c.w;
    float iw = abs(c.w) > 1e-6 ? 1.0 / c.w : 0.0;
    float2 ndc = c.xy * iw;
    s.px = float2((ndc.x * 0.5 + 0.5) * screenSize.x, (0.5 - ndc.y * 0.5) * screenSize.y);
    s.z = c.z;
    return s;
}

/// `s` (the projection of q) with the depth of q pushed `push` scene units farther along the line of sight; w kept.
GizmoScreen gizmoPushed(View v, GizmoScreen s, float3 q, float push)
{
    float3 away = gizmoPerspective(v) ? normalize(q - v.eye.xyz) : normalize(v.row2.xyz);
    float4 c = viewClip(v, q + away * push);
    s.z = abs(c.w) > 1e-6 ? c.z / c.w * s.w : s.z;
    return s;
}

float gizmoPixelsPerWorld(View v, float3 o)
{
    if (gizmoPerspective(v)) {
        float ahead = dot(v.row3, float4(o, 1.0));
        return ahead > ViewNear ? v.eye.w / ahead : v.eye.w / ViewNear;
    }
    return max(v.eye.w, 1e-3);
}

float3 gizmoRayDir(View v, float2 uv)
{
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    if (gizmoPerspective(v)) {
        float sx = max(length(v.row0.xyz), 1e-6);
        float sy = max(length(v.row1.xyz), 1e-6);
        return normalize(v.row3.xyz + v.row0.xyz / sx * (ndc.x / sx) + v.row1.xyz / sy * (ndc.y / sy));
    }
    return normalize(v.row2.xyz);
}

float3 gizmoRayOrigin(View v, float2 uv)
{
    if (gizmoPerspective(v)) return v.eye.xyz;
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    float sx = max(length(v.row0.xyz), 1e-6);
    float sy = max(length(v.row1.xyz), 1e-6);
    return v.eye.xyz + normalize(v.row0.xyz) * (ndc.x / sx) + normalize(v.row1.xyz) * (ndc.y / sy);
}

uint gizmoHashWord(uint h, uint w) { return (h ^ w) * 0x01000193u; }

uint gizmoViewHash(View v)
{
    uint h = 0x811C9DC5u;
    h = gizmoHashWord(h, asuint(v.row0.x)); h = gizmoHashWord(h, asuint(v.row0.y));
    h = gizmoHashWord(h, asuint(v.row0.z)); h = gizmoHashWord(h, asuint(v.row0.w));
    h = gizmoHashWord(h, asuint(v.row1.x)); h = gizmoHashWord(h, asuint(v.row1.y));
    h = gizmoHashWord(h, asuint(v.row1.z)); h = gizmoHashWord(h, asuint(v.row1.w));
    h = gizmoHashWord(h, asuint(v.row2.x)); h = gizmoHashWord(h, asuint(v.row2.y));
    h = gizmoHashWord(h, asuint(v.row2.z)); h = gizmoHashWord(h, asuint(v.row2.w));
    h = gizmoHashWord(h, asuint(v.row3.x)); h = gizmoHashWord(h, asuint(v.row3.y));
    h = gizmoHashWord(h, asuint(v.row3.z)); h = gizmoHashWord(h, asuint(v.row3.w));
    h = gizmoHashWord(h, asuint(v.eye.x)); h = gizmoHashWord(h, asuint(v.eye.y));
    h = gizmoHashWord(h, asuint(v.eye.z)); h = gizmoHashWord(h, asuint(v.eye.w));
    h = gizmoHashWord(h, asuint(screenSize.x)); h = gizmoHashWord(h, asuint(screenSize.y));
    return h;
}

float3 gizmoAxisOf(uint k, float3 angles, uint local)
{
    float3 a = k == 0u ? float3(1.0, 0.0, 0.0) : (k == 1u ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0));
    return local != 0u ? rotate3(a, angles) : a;
}

float3 gizmoAxisSel(float3 ax, float3 ay, float3 az, uint k)
{
    return k == 0u ? ax : (k == 1u ? ay : az);
}

float gizmoSegDist(float2 p, float2 a, float2 b)
{
    float2 pa = p - a;
    float2 ba = b - a;
    return length(pa - ba * saturate(dot(pa, ba) / max(dot(ba, ba), 1e-8)));
}

bool gizmoRayPlane(float3 o, float3 d, float3 p0, float3 n, out float3 hit)
{
    float denom = dot(d, n);
    hit = p0;
    if (abs(denom) < 1e-4) return false;
    hit = o + d * (dot(p0 - o, n) / denom);
    return true;
}

float gizmoAxisParam(float3 a0, float3 ax, float3 ro, float3 rd)
{
    float3 w0 = a0 - ro;
    float b = dot(ax, rd);
    float d = dot(ax, w0);
    float e = dot(rd, w0);
    float den = 1.0 - b * b;
    if (abs(den) < 0.04) den = den >= 0.0 ? 0.04 : -0.04;
    return (b * e - d) / den;
}

float3x3 gizmoAxisRotation(float3 a, float ang)
{
    float c = cos(ang), s = sin(ang), t = 1.0 - c;
    return float3x3(
        t * a.x * a.x + c, t * a.x * a.y - s * a.z, t * a.x * a.z + s * a.y,
        t * a.x * a.y + s * a.z, t * a.y * a.y + c, t * a.y * a.z - s * a.x,
        t * a.x * a.z - s * a.y, t * a.y * a.z + s * a.x, t * a.z * a.z + c);
}

float3 gizmoAnglesFromMatrix(float3x3 r)
{
    float b = asin(clamp(-r[2].x, -1.0, 1.0));
    if (abs(cos(b)) > 1e-4)
        return float3(atan2(r[2].y, r[2].z), b, atan2(r[1].x, r[0].x));
    float a = r[2].x < 0.0 ? atan2(r[0].y, r[1].y) : atan2(-r[0].y, r[1].y);
    return float3(a, b, 0.0);
}

// ── Picking and dragging ─────────────────────────────────────────────────────
uint gizmoPickHandle(View v, float3 o, float3 ax, float3 ay, float3 az, float2 pointer)
{
    GizmoScreen origin = gizmoProject(v, o);
    if (origin.w <= 0.001) return GizmoHandleNone;
    float ppw = gizmoPixelsPerWorld(v, o);
    if (ppw <= 1e-4) return GizmoHandleNone;
    float unit = gizmoScale() / ppw;
    float tol = GizmoPickPixels * gizmoScale();
    float best = tol;
    uint bestHandle = GizmoHandleNone;

    for (uint k = 0u; k < 3u; k++) {
        float3 axis = gizmoAxisSel(ax, ay, az, k);
        GizmoScreen tip = gizmoProject(v, o + axis * (GizmoAxisPixels * unit));
        if (tip.w <= 0.001) continue;
        float d = gizmoSegDist(pointer, origin.px, tip.px);
        if (d <= best) { best = d; bestHandle = k; }
    }
    for (uint k = 0u; k < 3u; k++) {
        float3 u = gizmoAxisSel(ax, ay, az, k);
        float3 w = gizmoAxisSel(ax, ay, az, (k + 1u) % 3u);
        float near = GizmoPlaneOffsetPixels * unit;
        float far = (GizmoPlaneOffsetPixels + GizmoPlaneSizePixels) * unit;
        GizmoScreen p00 = gizmoProject(v, o + u * near + w * near);
        GizmoScreen p10 = gizmoProject(v, o + u * far + w * near);
        GizmoScreen p01 = gizmoProject(v, o + u * near + w * far);
        if (p00.w <= 0.001 || p10.w <= 0.001 || p01.w <= 0.001) continue;
        float2 edgeU = p10.px - p00.px;
        float2 edgeV = p01.px - p00.px;
        float det = edgeU.x * edgeV.y - edgeU.y * edgeV.x;
        if (abs(det) < 1e-4) continue;
        float2 rel = pointer - p00.px;
        float2 uvq = float2(rel.x * edgeV.y - rel.y * edgeV.x, edgeU.x * rel.y - edgeU.y * rel.x) / det;
        float mu = tol / max(length(edgeU), 1e-3);
        float mv = tol / max(length(edgeV), 1e-3);
        if (uvq.x < -mu || uvq.x > 1.0 + mu || uvq.y < -mv || uvq.y > 1.0 + mv) continue;
        float2 clamped = clamp(uvq, float2(0.0, 0.0), float2(1.0, 1.0));
        float d = length(rel - (edgeU * clamped.x + edgeV * clamped.y));
        if (d <= best) { best = d; bestHandle = 3u + k; }
    }
    float radius = GizmoRingPixels * unit;
    for (uint k = 0u; k < 3u; k++) {
        float3 u = gizmoAxisSel(ax, ay, az, (k + 1u) % 3u);
        float3 w = gizmoAxisSel(ax, ay, az, (k + 2u) % 3u);
        for (uint s = 0u; s < GizmoRingSegments; s++) {
            float a0 = GizmoTau * float(s) / float(GizmoRingSegments);
            float a1 = GizmoTau * float(s + 1u) / float(GizmoRingSegments);
            GizmoScreen p0 = gizmoProject(v, o + (u * cos(a0) + w * sin(a0)) * radius);
            GizmoScreen p1 = gizmoProject(v, o + (u * cos(a1) + w * sin(a1)) * radius);
            if (p0.w <= 0.001 || p1.w <= 0.001) continue;
            float d = gizmoSegDist(pointer, p0.px, p1.px);
            if (d <= best) { best = d; bestHandle = 6u + k; }
        }
    }
    return bestHandle;
}

float gizmoDragMove(View v, float2 pointer, GizmoState s, float2 snap, out float3 newOffset, out float3 newAngles,
    out float turned)
{
    turned = s.dragTurn;
    newOffset = s.dragStartOffset;
    newAngles = s.dragStartAngles;
    float2 uv = pointer / max(screenSize, float2(1.0, 1.0));
    float3 ro = gizmoRayOrigin(v, uv);
    float3 rd = gizmoRayDir(v, uv);
    uint h = s.drag;
    if (h < 3u) {
        float t = gizmoAxisParam(s.dragOrigin, s.dragAxis, ro, rd);
        float delta = t - s.dragT0;
        if (snap.x > 0.0) delta = round(delta / snap.x) * snap.x;
        newOffset = s.dragStartOffset + s.dragAxis * delta;
        return delta;
    }
    if (h < 6u) {
        float3 hit;
        if (!gizmoRayPlane(ro, rd, s.dragOrigin, s.dragAxis, hit)) return s.dragAmount;
        float3 d = hit - s.dragPoint;
        float du = dot(d, s.dragU);
        float dv = dot(d, s.dragV);
        if (snap.x > 0.0) {
            du = round(du / snap.x) * snap.x;
            dv = round(dv / snap.x) * snap.x;
        }
        newOffset = s.dragStartOffset + s.dragU * du + s.dragV * dv;
        return sqrt(du * du + dv * dv);
    }
    float3 hit;
    if (!gizmoRayPlane(ro, rd, s.dragOrigin, s.dragAxis, hit)) return s.dragAmount;
    float3 vv = hit - s.dragOrigin;
    float3 v0 = s.dragPoint;
    // Unwrapped against last frame's turn, so a drag past half a turn keeps going instead of flipping sign.
    float step = atan2(dot(cross(v0, vv), s.dragAxis), dot(v0, vv)) - s.dragTurn;
    step -= GizmoTau * round(step / GizmoTau);
    turned = s.dragTurn + step;
    float angle = turned;
    if (snap.y > 0.0) angle = round(angle / snap.y) * snap.y;
    uint k = h - 6u;
    float3 axisLocal = k == 0u ? float3(1.0, 0.0, 0.0) : (k == 1u ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0));
    float3x3 r0 = rotation3(s.dragStartAngles);
    float3x3 r1 = s.dragLocal != 0u ? mul(r0, gizmoAxisRotation(axisLocal, angle)) : mul(gizmoAxisRotation(s.dragAxis, angle), r0);
    newAngles = gizmoAnglesFromMatrix(r1);
    return angle;
}

// ── Primitive building ───────────────────────────────────────────────────────
uint gizmoHighlight(uint handle, uint hover, uint drag)
{
    if (handle == drag) return 2u;
    return handle == hover ? 1u : 0u;
}

float4 gizmoColour(uint handle, uint state)
{
    uint axis;
    if (handle < 3u) axis = handle;
    else if (handle < 6u) axis = (handle + 2u) % 3u;
    else axis = handle - 6u;
    float3 c = axis == 0u ? float3(0.95, 0.28, 0.28) : (axis == 1u ? float3(0.32, 0.88, 0.40) : float3(0.30, 0.52, 1.0));
    if (state == 1u) c = lerp(c, float3(1.0, 1.0, 1.0), 0.36);
    else if (state == 2u) c = lerp(c, float3(1.0, 1.0, 1.0), 0.55);
    return float4(c, 1.0);
}

GizmoPrim gizmoMakeAxis(GizmoScreen a, GizmoScreen b, float half, float head, float headLen, float4 colour, uint handle, uint state)
{
    float2 d = b.px - a.px;
    float len = max(length(d), 0.001);
    float2 dir = d / len;
    float2 perp = float2(-dir.y, dir.x);
    float2 basePx = a.px - perp * head;
    GizmoPrim p;
    p.c0 = float4(basePx, a.z, a.w);
    p.c1 = float4(basePx + dir * len, b.z, b.w);
    p.c2 = float4(basePx + dir * len + perp * (2.0 * head), b.z, b.w);
    p.c3 = float4(basePx + perp * (2.0 * head), a.z, a.w);
    p.size = float2(len, 2.0 * head);
    p.params = float2(half, headLen);
    p.colour = colour;
    p.kind = 0u;
    p.handle = handle;
    p.state = state;
    p.pad = 0u;
    return p;
}

GizmoPrim gizmoMakeCapsule(GizmoScreen a, GizmoScreen b, float radius, float4 colour, uint handle, uint state)
{
    float2 d = b.px - a.px;
    float len = length(d);
    float2 dir = len > 1e-4 ? d / len : float2(1.0, 0.0);
    float2 perp = float2(-dir.y, dir.x);
    float pad = radius + 1.0;
    float2 originPx = a.px - dir * pad - perp * pad;
    float2 xAxis = dir * (len + 2.0 * pad);
    float2 yAxis = perp * (2.0 * pad);
    GizmoPrim p;
    p.c0 = float4(originPx, a.z, a.w);
    p.c1 = float4(originPx + xAxis, b.z, b.w);
    p.c2 = float4(originPx + xAxis + yAxis, b.z, b.w);
    p.c3 = float4(originPx + yAxis, a.z, a.w);
    p.size = float2(len + 2.0 * pad, 2.0 * pad);
    p.params = float2(radius, pad);
    p.colour = colour;
    p.kind = 1u;
    p.handle = handle;
    p.state = state;
    p.pad = 0u;
    return p;
}

GizmoPrim gizmoMakePlane(GizmoScreen p00, GizmoScreen p10, GizmoScreen p11, GizmoScreen p01, float4 colour,
    float borderPx, float fillAlpha, uint handle, uint state)
{
    float ex = max(0.5 * (length(p10.px - p00.px) + length(p11.px - p01.px)), 0.001);
    float ey = max(0.5 * (length(p01.px - p00.px) + length(p11.px - p10.px)), 0.001);
    GizmoPrim p;
    p.c0 = float4(p00.px, p00.z, p00.w);
    p.c1 = float4(p10.px, p10.z, p10.w);
    p.c2 = float4(p11.px, p11.z, p11.w);
    p.c3 = float4(p01.px, p01.z, p01.w);
    p.size = float2(ex, ey);
    p.params = float2(borderPx, fillAlpha);
    p.colour = colour;
    p.kind = 2u;
    p.handle = handle;
    p.state = state;
    p.pad = 0u;
    return p;
}

uint gizmoBuild(GizmoPrim* prims, uint base, View v, float3 o, float3 angles, uint local, uint hover, uint drag)
{
    GizmoScreen so = gizmoProject(v, o);
    if (so.w <= 0.001) return 0u;
    float ppw = gizmoPixelsPerWorld(v, o);
    if (ppw <= 1e-4) return 0u;
    float px = gizmoScale();
    float unit = px / ppw;
    float3 ax = gizmoAxisOf(0u, angles, local);
    float3 ay = gizmoAxisOf(1u, angles, local);
    float3 az = gizmoAxisOf(2u, angles, local);
    uint used = 0u;

    for (uint k = 0u; k < 3u; k++) {
        uint st = gizmoHighlight(k, hover, drag);
        float3 axis = gizmoAxisSel(ax, ay, az, k);
        GizmoScreen tip = gizmoProject(v, o + axis * (GizmoAxisPixels * unit));
        if (tip.w <= 0.001) continue;
        float halfShaft = (st == 0u ? 2.0 : 2.9) * px;
        float headHalf = (st == 0u ? 6.5 : 7.8) * px;
        float headLen = (st == 0u ? 14.0 : 15.5) * px;
        prims[base + used] = gizmoMakeAxis(so, tip, halfShaft, headHalf, headLen, gizmoColour(k, st), k, st);
        used = used + 1u;
    }
    for (uint k = 0u; k < 3u; k++) {
        uint h = 3u + k;
        uint st = gizmoHighlight(h, hover, drag);
        float3 u = gizmoAxisSel(ax, ay, az, k);
        float3 w = gizmoAxisSel(ax, ay, az, (k + 1u) % 3u);
        float near = GizmoPlaneOffsetPixels * unit;
        float far = (GizmoPlaneOffsetPixels + GizmoPlaneSizePixels) * unit;
        GizmoScreen p00 = gizmoProject(v, o + u * near + w * near);
        GizmoScreen p10 = gizmoProject(v, o + u * far + w * near);
        GizmoScreen p11 = gizmoProject(v, o + u * far + w * far);
        GizmoScreen p01 = gizmoProject(v, o + u * near + w * far);
        if (p00.w <= 0.001 || p10.w <= 0.001 || p11.w <= 0.001 || p01.w <= 0.001) continue;
        float borderPx = (st == 0u ? 1.5 : 2.4) * px;
        float fillAlpha = st == 0u ? 0.22 : (st == 1u ? 0.38 : 0.5);
        prims[base + used] = gizmoMakePlane(p00, p10, p11, p01, gizmoColour(h, st), borderPx, fillAlpha, h, st);
        used = used + 1u;
    }
    float ringRadius = GizmoRingPixels * unit;
    for (uint k = 0u; k < 3u; k++) {
        uint h = 6u + k;
        uint st = gizmoHighlight(h, hover, drag);
        float3 u = gizmoAxisSel(ax, ay, az, (k + 1u) % 3u);
        float3 w = gizmoAxisSel(ax, ay, az, (k + 2u) % 3u);
        float radiusPx = (st == 0u ? 2.0 : 2.9) * px;
        float4 col = gizmoColour(h, st);
        for (uint s = 0u; s < GizmoRingSegments; s++) {
            float a0 = GizmoTau * float(s) / float(GizmoRingSegments);
            float a1 = GizmoTau * float(s + 1u) / float(GizmoRingSegments);
            GizmoScreen p0 = gizmoProject(v, o + (u * cos(a0) + w * sin(a0)) * ringRadius);
            GizmoScreen p1 = gizmoProject(v, o + (u * cos(a1) + w * sin(a1)) * ringRadius);
            if (p0.w <= 0.001 || p1.w <= 0.001) continue;
            float push = GizmoRingPush * ringRadius;
            p0 = gizmoPushed(v, p0, o + (u * cos(a0) + w * sin(a0)) * ringRadius, push);
            p1 = gizmoPushed(v, p1, o + (u * cos(a1) + w * sin(a1)) * ringRadius, push);
            prims[base + used] = gizmoMakeCapsule(p0, p1, radiusPx, col, h, st);
            used = used + 1u;
        }
    }
    return used;
}

// ── Lifecycle systems ────────────────────────────────────────────────────────
// Each entity wearing Gizmo gets a state component and two internal entities: its raw mesh (drawn into
// uiGizmoLayer) and its composite rect (sampled onto FinalFrame). A kept slot holds its primitives.
system gizmo_attach
    each entity e (in Gizmo g)
{
    if (has<GizmoState>(e)) return;
    uint* mask = uiGizmoSlots.slot(0u);
    uint slot = GizmoHandleNone;
    uint prev = mask[0];
    for (uint tries = 0u; tries < GizmoMaxSlots; tries++) {
        if (prev == 0xFFFFFFFFu) break;
        uint bit = firstbitlow(~prev);
        uint expected = prev;
        uint old;
        InterlockedCompareExchange(mask[0], expected, expected | (1u << bit), old);
        if (old == expected) { slot = bit; break; }
        prev = old;
    }
    if (slot == GizmoHandleNone) return;

    FrameSlice<GizmoPrim> slice;
    slice.baseAddr = uint64_t(uiGizmoMesh.slot(0u)) + uint64_t(slot * GizmoPrimsPerGizmo) * uint64_t(sizeof(GizmoPrim));
    slice.count = 0u;

    let view = spawn;
    add GizmoLayer(slot: slot, rect: float4(0.0, 0.0, 0.0, 0.0)) to view;
    add GizmoOwner(target: e) to view;
    add DynamicMesh(slice) to view;

    let show = spawn;
    add GizmoLayer(slot: slot, rect: float4(0.0, 0.0, 0.0, 0.0)) to show;
    add GizmoOwner(target: e) to show;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to show;
    add Target(target: FinalFrame) to show;
    add DrawOrder(order: GizmoDrawOrder) to show;

    add GizmoView(target: view) to e;
    add GizmoShow(target: show) to e;
    add GizmoState(slot: slot, hover: GizmoHandleNone, drag: GizmoHandleNone) to e;
}

// A target that lost its Gizmo gives up its state (its two internal entities go when they see the owner gone).
system gizmo_cleanup_targets
    each entity e (in GizmoState s) without Gizmo
{
    remove GizmoState from e;
    remove GizmoView from e;
    remove GizmoShow from e;
}

// An internal mesh or composite entity whose owner is gone (or no longer wears Gizmo) despawns and frees its slot.
system gizmo_cleanup_views
    each entity view (in GizmoLayer l)
{
    bool dead = !has<GizmoOwner>(view);
    if (!dead) {
        Entity owner = get<GizmoOwner>(view).target;
        dead = owner.id == 0xFFFFFFFFu || !has<Gizmo>(owner);
    }
    if (!dead) return;
    uint* mask = uiGizmoSlots.slot(0u);
    uint old;
    InterlockedAnd(mask[0], ~(1u << l.slot), old);
    despawn view;
}

// ── Interaction and geometry build ───────────────────────────────────────────
system gizmo_interact
    after gizmo_attach, gizmo_cleanup_targets, gizmo_cleanup_views, input_ingest, view_find
    each entity e (inout Transform t, inout GizmoState s, in Gizmo g)
{
    list uint editSeq[2];
    bool hostEdits = gizmoHostMode.count > 0u && gizmoHostMode[0] != 0u;
    Entity viewE = get<GizmoView>(e).target;
    Entity showE = get<GizmoShow>(e).target;
    if (has<DynamicMesh>(viewE)) {
        uint64_t want = uint64_t(uiGizmoMesh.slot(0u)) + uint64_t(s.slot * GizmoPrimsPerGizmo) * uint64_t(sizeof(GizmoPrim));
        if (at<DynamicMesh>(viewE)->base != want) at<DynamicMesh>(viewE)->base = want;
    }

    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    uint viewId = view_find.found[0];
    if (viewId == 0u || !has<View>(viewId - 1u)) return;
    View v = get<View>(viewId - 1u);

    uint localNow = g.local != 0u ? 1u : 0u;
    uint viewState = gizmoViewHash(v);
    bool dragging = s.drag != GizmoHandleNone;
    bool transformChanged = s.lastValid == 0u || s.lastOffset.x != t.offset.x || s.lastOffset.y != t.offset.y
        || s.lastOffset.z != t.offset.z || s.lastAngles.x != t.angles.x || s.lastAngles.y != t.angles.y
        || s.lastAngles.z != t.angles.z;
    bool viewChanged = s.lastValid == 0u || s.viewHash != viewState;
    bool localChanged = s.lastValid == 0u || s.lastLocal != localNow;
    bool pointerChanged = s.lastValid == 0u || s.lastAt.x != p.at.x || s.lastAt.y != p.at.y
        || s.lastHeld != p.held || s.lastPressed != p.pressed || s.lastReleased != p.released;
    if (!dragging && !transformChanged && !viewChanged && !localChanged && !pointerChanged) return;

    bool geometryDirty = transformChanged || viewChanged || localChanged;
    bool inside = p.at.x >= 0.0 && p.at.y >= 0.0 && p.at.x <= screenSize.x && p.at.y <= screenSize.y;
    if (dragging) {
        bool held = (p.held & 1u) != 0u;
        bool cancel = (p.pressed & 2u) != 0u;
        bool isRotate = s.drag >= GizmoRingX;
        if (has<KeyBits>(input - 1u) && keyPressed(get<KeyBits>(input - 1u), KeyEscape)) cancel = true;
        if (cancel) {
            if (hostEdits) {
                uint seq; InterlockedAdd(editSeq[0], 1u, seq);
                float3 restore = isRotate ? s.dragStartAngles : s.dragStartOffset;
                gizmoEditOut[0] = seq + 1u;
                gizmoEditOut[1] = e.id;
                gizmoEditOut[2] = isRotate ? 1u : 0u;
                gizmoEditOut[3] = s.dragGroup;
                gizmoEditOut[4] = asuint(restore.x);
                gizmoEditOut[5] = asuint(restore.y);
                gizmoEditOut[6] = asuint(restore.z);
                gizmoEditOut[7] = 1u;
            } else {
                t.offset = s.dragStartOffset;
                t.angles = s.dragStartAngles;
            }
        }
        if (cancel || !held || (p.released & 1u) != 0u) {
            emit GizmoDragEnd(target: e, handle: s.drag, local: s.dragLocal, fromPosition: s.dragStartOffset,
                fromAngles: s.dragStartAngles, position: cancel ? s.dragStartOffset : t.offset,
                angles: cancel ? s.dragStartAngles : t.angles, cancelled: cancel ? 1u : 0u);
            s.drag = GizmoHandleNone;
            s.hover = GizmoHandleNone;
            geometryDirty = true;
        } else {
            float2 snap = has<GizmoSnap>(e) ? float2(get<GizmoSnap>(e).move, get<GizmoSnap>(e).turn) : float2(0.0, 0.0);
            float3 newOffset = t.offset;
            float3 newAngles = t.angles;
            float turned;
            float amount = gizmoDragMove(v, p.at, s, snap, newOffset, newAngles, turned);
            s.dragTurn = turned;
            if (newOffset.x != t.offset.x || newOffset.y != t.offset.y || newOffset.z != t.offset.z
                || newAngles.x != t.angles.x || newAngles.y != t.angles.y || newAngles.z != t.angles.z) {
                if (hostEdits) {
                    uint seq; InterlockedAdd(editSeq[0], 1u, seq);
                    float3 val = isRotate ? newAngles : newOffset;
                    gizmoEditOut[0] = seq + 1u;
                    gizmoEditOut[1] = e.id;
                    gizmoEditOut[2] = isRotate ? 1u : 0u;
                    gizmoEditOut[3] = s.dragGroup;
                    gizmoEditOut[4] = asuint(val.x);
                    gizmoEditOut[5] = asuint(val.y);
                    gizmoEditOut[6] = asuint(val.z);
                    gizmoEditOut[7] = 0u;
                } else {
                    t.offset = newOffset;
                    t.angles = newAngles;
                }
                s.dragAmount = amount;
                emit GizmoDragged(target: e, handle: s.drag, local: s.dragLocal, fromPosition: s.dragStartOffset,
                    fromAngles: s.dragStartAngles, position: newOffset, angles: newAngles, amount: amount);
                geometryDirty = true;
            }
        }
    } else {
        if (inside) {
            float3 ax = gizmoAxisOf(0u, t.angles, localNow);
            float3 ay = gizmoAxisOf(1u, t.angles, localNow);
            float3 az = gizmoAxisOf(2u, t.angles, localNow);
            uint hit = gizmoPickHandle(v, t.offset, ax, ay, az, p.at);
            uint oldHover = s.hover;
            s.hover = hit;
            if (hit != oldHover) geometryDirty = true;
            if ((p.pressed & 1u) != 0u && hit != GizmoHandleNone) {
                uint grp; InterlockedAdd(editSeq[1], 1u, grp);
                s.dragGroup = grp + 1u;
                s.drag = hit;
                s.dragLocal = localNow;
                s.dragStartOffset = t.offset;
                s.dragStartAngles = t.angles;
                s.dragOrigin = t.offset;
                s.dragAmount = 0.0;
                s.dragTurn = 0.0;
                s.dragT0 = 0.0;
                float2 uv = p.at / max(screenSize, float2(1.0, 1.0));
                float3 ro = gizmoRayOrigin(v, uv);
                float3 rd = gizmoRayDir(v, uv);
                if (hit < 3u) {
                    float3 axis = gizmoAxisOf(hit, t.angles, localNow);
                    s.dragAxis = axis;
                    s.dragPoint = t.offset;
                    s.dragU = axis;
                    s.dragV = axis;
                    s.dragT0 = gizmoAxisParam(t.offset, axis, ro, rd);
                } else if (hit < 6u) {
                    uint k = hit - 3u;
                    float3 u = gizmoAxisOf(k, t.angles, localNow);
                    float3 w = gizmoAxisOf((k + 1u) % 3u, t.angles, localNow);
                    float3 n = gizmoAxisOf((k + 2u) % 3u, t.angles, localNow);
                    s.dragAxis = n;
                    s.dragU = u;
                    s.dragV = w;
                    float3 hit0;
                    if (gizmoRayPlane(ro, rd, t.offset, n, hit0)) s.dragPoint = hit0;
                    else s.dragPoint = t.offset;
                } else {
                    uint k = hit - 6u;
                    float3 axis = gizmoAxisOf(k, t.angles, localNow);
                    float3 u = gizmoAxisOf((k + 1u) % 3u, t.angles, localNow);
                    s.dragAxis = axis;
                    s.dragU = u;
                    s.dragV = gizmoAxisOf((k + 2u) % 3u, t.angles, localNow);
                    float3 hit0;
                    if (gizmoRayPlane(ro, rd, t.offset, axis, hit0)) s.dragPoint = hit0 - t.offset;
                    else s.dragPoint = u * (GizmoRingPixels * gizmoWorldPerPixel(v, t.offset));
                }
                emit GizmoDragStart(target: e, handle: hit, local: s.dragLocal, position: t.offset, angles: t.angles);
                geometryDirty = true;
            }
        } else if (s.hover != GizmoHandleNone) {
            s.hover = GizmoHandleNone;
            geometryDirty = true;
        }
    }

    s.lastValid = 1u;
    s.viewHash = viewState;
    s.lastLocal = localNow;
    s.lastAt = p.at;
    s.lastHeld = p.held;
    s.lastPressed = p.pressed;
    s.lastReleased = p.released;
    s.lastOffset = t.offset;
    s.lastAngles = t.angles;
    if (!geometryDirty) return;
    if (!has<GizmoLayer>(viewE) || !has<GizmoLayer>(showE)) return;

    uint localDraw = s.drag != GizmoHandleNone ? s.dragLocal : localNow;
    GizmoPrim* prims = uiGizmoMesh.slot(0u);
    uint base = s.slot * GizmoPrimsPerGizmo;
    uint used = gizmoBuild(prims, base, v, t.offset, t.angles, localDraw, s.hover, s.drag);

    float4 bounds = float4(0.0, 0.0, 0.0, 0.0);
    if (used > 0u) {
        float2 mn = float2(1e9, 1e9);
        float2 mx = float2(-1e9, -1e9);
        for (uint i = 0u; i < used; i++) {
            GizmoPrim gp = prims[base + i];
            mn = min(mn, min(min(gp.c0.xy, gp.c1.xy), min(gp.c2.xy, gp.c3.xy)));
            mx = max(mx, max(max(gp.c0.xy, gp.c1.xy), max(gp.c2.xy, gp.c3.xy)));
        }
        mn = max(mn - float2(2.0, 2.0), float2(0.0, 0.0));
        mx = min(mx + float2(2.0, 2.0), screenSize);
        float2 wh = max(mx - mn, float2(0.0, 0.0));
        if (wh.x >= 1.0 && wh.y >= 1.0) bounds = float4(mn, wh);
    }
    at<DynamicMesh>(viewE)->count = used;
    at<GizmoLayer>(viewE)->rect = bounds;
    at<GizmoLayer>(showE)->rect = bounds;
    at<DrawRect>(showE)->rect = bounds;
}

// ── Draw path: corner system, layer look, composite look ─────────────────────
system gizmo_corners
    each corner c < 6 of GizmoPrim p of entity e (in GizmoLayer l)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    float4 corner;
    if (uv.x < 0.5 && uv.y < 0.5) corner = p.c0;
    else if (uv.x > 0.5 && uv.y < 0.5) corner = p.c1;
    else if (uv.x > 0.5 && uv.y > 0.5) corner = p.c2;
    else corner = p.c3;
    float2 ndc = float2(corner.x / max(screenSize.x, 1.0) * 2.0 - 1.0, 1.0 - corner.y / max(screenSize.y, 1.0) * 2.0);
    float4 clip = float4(ndc * corner.w, corner.z, corner.w);
    c.place(clip, uv, uv * p.size, p.size, float3(corner.xy, 0.0), float3(0.0, 0.0, 1.0));
}

[Opaque]
system gizmo_layer_look
    each fragment px of entity e (in GizmoLayer l, in DynamicMesh mesh) into uiGizmoLayer
{
    GizmoPrim p = mesh.at<GizmoPrim>(px.primId);
    float2 q = px.local;
    float2 sz = max(px.rectSize, float2(1e-3, 1e-3));
    float3 rgb = p.colour.rgb;
    float alpha = 0.0;
    if (p.kind == 0u) {
        float across = abs(q.y - sz.y * 0.5);
        float headLen = max(p.params.y, 1.0);
        float cov;
        if (q.x <= sz.x - headLen)
            cov = saturate(p.params.x + 0.5 - across);
        else {
            float t = saturate((sz.x - q.x) / headLen);
            cov = saturate(sz.y * 0.5 * t + 0.5 - across);
        }
        alpha = p.colour.a * cov;
    } else if (p.kind == 1u) {
        float2 p0 = float2(p.params.y, sz.y * 0.5);
        float2 p1 = float2(sz.x - p.params.y, sz.y * 0.5);
        float2 pa = q - p0;
        float2 ba = p1 - p0;
        float d = length(pa - ba * saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6)));
        alpha = p.colour.a * saturate(p.params.x + 0.5 - d);
    } else {
        float2 c = q - sz * 0.5;
        float2 d2 = abs(c) - sz * 0.5;
        float d = max(d2.x, d2.y);
        float border = saturate(d + p.params.x + 0.5);
        rgb = lerp(rgb * 0.72, rgb, border);
        alpha = lerp(p.params.y, p.colour.a, border);
    }
    if (alpha <= 0.002) discard;
    merge float4(rgb, alpha) into e.target;
}

system gizmo_show_look
    each fragment px of entity e (in GizmoLayer l)
{
    float4 c = sampleSurface(uiGizmoLayer.claim(), px.screenUv);
    if (c.a <= 0.0) discard;
    merge c into e.target with blend mix;
}
