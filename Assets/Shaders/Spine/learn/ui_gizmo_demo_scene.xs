module learn.ui_gizmo_demo_scene;
use engine.input;
use engine.view;
use learn.ui_gizmo_script;
use ui.ui3d_gizmo;
use engine.mesh;
use render.lit;
use render.surfaces;
use render.frame;
use render.forward;
use render.lights.clustered;
import xanadu.space;

// UI GIZMO: the 3D move/rotate gizmo (ui/ui3d_gizmo.xs) on three lit objects (engine.mesh shapes, render.forward).
// Click an object to move the gizmo to it (click nothing to let go); drag an axis arrow, plane handle or ring; L
// switches between world and local axes; Escape or the right button cancels a drag. Snap is on (GizmoSnap: 0.25 m,
// 15°). The script uniform (gizmoDemoScript, default 1) drives the pointer for shots (learn/ui_gizmo_script.xs).

// The last drag events seen, for inspection: [0..1] start/end handle+1 and frame+1, [2..3] last dragged handle+1, |amount|.
pool Buffer gizmoDemoEvents[1] { type: uint, rows: 4 };

system gizmo_demo_start once
{
    list Entity objs[3];
    list Entity sel[1];
    list uint made[1];
    if (made[0] != 0u) return;
    made[0] = 1u;

    let cam = spawn;
    View view = viewLooking(float3(0.0, -3.2, -7.8), 0.0, 0.39, 0.78);
    add View(row0: view.row0, row1: view.row1, row2: view.row2, row3: view.row3, eye: view.eye) to cam;

    let ground = spawn;
    add SheetSurface to ground;
    add Size(size: float2(16.0, 16.0)) to ground;
    add Transform(offset: float3(0.0, 0.0, 0.0), scale: 1.0, angles: float3(1.5707963, 0.0, 0.0)) to ground;
    add Finish(albedo: float4(0.20, 0.22, 0.27, 1.0), roughness: 0.85, metal: 0.0, pad: float2(0.0, 0.0)) to ground;
    add Target(target: frameTarget()) to ground;

    let a = spawn;
    add BoxSurface to a;
    add Extent(size: float3(1.1, 1.1, 1.1)) to a;
    add Transform(offset: float3(0.0, -0.55, 0.0), scale: 1.0, angles: float3(0.0, 0.35, 0.0), pad: 0.0) to a;
    add Finish(albedo: float4(0.85, 0.42, 0.22, 1.0), roughness: 0.45, metal: 0.0, pad: float2(0.0, 0.0)) to a;
    add Target(target: frameTarget()) to a;
    add Gizmo(local: 0u) to a;
    add GizmoSnap(move: 0.25, turn: 0.2617994) to a;
    objs[0] = a;
    sel[0] = a;

    let b = spawn;
    add SphereSurface to b;
    add Radius(r: 0.62) to b;
    add Cuts(cells: uint2(16u, 8u)) to b;
    add Transform(offset: float3(-1.9, -0.62, 0.35), scale: 1.0, angles: float3(0.0, 0.0, 0.0), pad: 0.0) to b;
    add Finish(albedo: float4(0.25, 0.62, 0.85, 1.0), roughness: 0.35, metal: 0.0, pad: float2(0.0, 0.0)) to b;
    add Target(target: frameTarget()) to b;
    objs[1] = b;

    let c = spawn;
    add BoxSurface to c;
    add Extent(size: float3(0.9, 1.4, 0.9)) to c;
    add Transform(offset: GizmoDemoGreen, scale: 1.0, angles: float3(0.0, -0.4, 0.0), pad: 0.0) to c;
    add Finish(albedo: float4(0.45, 0.78, 0.35, 1.0), roughness: 0.5, metal: 0.0, pad: float2(0.0, 0.0)) to c;
    add Target(target: frameTarget()) to c;
    objs[2] = c;

}

float3 demoRayDir(View v, float2 uv)
{
    float sx = max(length(v.row0.xyz), 1e-6);
    float sy = max(length(v.row1.xyz), 1e-6);
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    return normalize(v.row3.xyz + v.row0.xyz / sx * (ndc.x / sx) + v.row1.xyz / sy * (ndc.y / sy));
}

float demoObjectHit(Entity o, Transform t, float3 ro, float3 rd)
{
    if (has<SphereSurface>(o)) {
        float r = get<Radius>(o).r * t.scale;
        float3 oc = ro - t.offset;
        float b = dot(oc, rd);
        float c = dot(oc, oc) - r * r;
        float h = b * b - c;
        if (h < 0.0) return -1.0;
        float t0 = -b - sqrt(h);
        return t0 > 0.0 ? t0 : -1.0;
    }
    if (has<BoxSurface>(o)) {
        float3 half = get<Extent>(o).size * 0.5;
        Placement3 place = Placement3(t.offset, t.angles, t.scale);
        float3 lo = place.toLocal(ro);
        float3 ld = unrotate3(rd, t.angles);
        float3 tlo;
        float3 thi;
        if (abs(ld.x) < 1e-6) {
            if (abs(lo.x) > half.x) return -1.0;
            tlo.x = -1e9; thi.x = 1e9;
        } else {
            float a = (-half.x - lo.x) / ld.x;
            float b = (half.x - lo.x) / ld.x;
            tlo.x = min(a, b); thi.x = max(a, b);
        }
        if (abs(ld.y) < 1e-6) {
            if (abs(lo.y) > half.y) return -1.0;
            tlo.y = -1e9; thi.y = 1e9;
        } else {
            float a = (-half.y - lo.y) / ld.y;
            float b = (half.y - lo.y) / ld.y;
            tlo.y = min(a, b); thi.y = max(a, b);
        }
        if (abs(ld.z) < 1e-6) {
            if (abs(lo.z) > half.z) return -1.0;
            tlo.z = -1e9; thi.z = 1e9;
        } else {
            float a = (-half.z - lo.z) / ld.z;
            float b = (half.z - lo.z) / ld.z;
            tlo.z = min(a, b); thi.z = max(a, b);
        }
        float tn = max(max(tlo.x, tlo.y), tlo.z);
        float tf = min(min(thi.x, thi.y), thi.z);
        if (tf < max(tn, 0.0)) return -1.0;
        return tn > 0.0 ? tn : -1.0;
    }
    return -1.0;
}

system gizmo_demo_select
    after gizmo_demo_start, input_ingest, view_find, gizmo_demo_script
    once
{
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Entity selE = gizmo_demo_start.sel[0];
    bool selected = has<Transform>(selE);
    if (selected) {
        Transform st = get<Transform>(selE);
        gizmoDemoTarget[0] = float4(st.offset, 1.0);
        gizmoDemoTarget[1] = float4(st.angles, 1.0);
    } else {
        gizmoDemoTarget[1] = float4(0.0, 0.0, 0.0, 0.0);
    }
    // L switches the selection's gizmo between world and local axes; the script switches it once, at frame 160.
    bool toggle = gizmoDemoScript != 0u && frameIndex == 160u;
    if (has<KeyBits>(input - 1u) && keyPressed(get<KeyBits>(input - 1u), KeyL)) toggle = true;
    if (selected && toggle && has<Gizmo>(selE)) gizmoSetLocal(selE, get<Gizmo>(selE).local == 0u);

    Pointer p = get<Pointer>(input - 1u);
    if ((p.pressed & 1u) == 0u) return;
    // A press on the gizmo is the gizmo's, not a pick.
    if (selected && (gizmoDragging(selE) != GizmoHandleNone || gizmoHoverHandle(selE) != GizmoHandleNone)) return;
    uint viewId = view_find.found[0];
    if (viewId == 0u || !has<View>(viewId - 1u)) return;
    View v = get<View>(viewId - 1u);
    float2 uv = p.at / max(screenSize, float2(1.0, 1.0));
    float3 ro = v.eye.xyz;
    float3 rd = demoRayDir(v, uv);
    uint best = 0xFFFFFFFFu;
    float bestT = 1e9;
    for (uint i = 0u; i < 3u; i++) {
        Entity o = gizmo_demo_start.objs[i];
        if (!has<Transform>(o)) continue;
        float hit = demoObjectHit(o, get<Transform>(o), ro, rd);
        if (hit > 0.0 && hit < bestT) {
            bestT = hit;
            best = i;
        }
    }
    Entity next = best == 0xFFFFFFFFu ? ENTITY_NONE : gizmo_demo_start.objs[best];
    if (selected && next.id == selE.id) return;
    if (selected) {
        remove Gizmo from selE;
        remove GizmoSnap from selE;
    }
    if (best != 0xFFFFFFFFu) {
        add Gizmo(local: 0u) to next;
        add GizmoSnap(move: 0.25, turn: 0.2617994) to next;
    }
    gizmo_demo_start.sel[0] = next;
}

// Event consumers: the demo records the last drag events the gizmo emitted to its pool buffer (so they are live).
system gizmo_demo_on_start each event s of GizmoDragStart
{
    gizmoDemoEvents[0] = s.handle + 1u;
    gizmoDemoEvents[1] = frameIndex + 1u;
}

system gizmo_demo_on_drag each event g of GizmoDragged
{
    gizmoDemoEvents[2] = g.handle + 1u;
    gizmoDemoEvents[3] = uint(abs(g.amount) * 100.0) + 1u;
}

system gizmo_demo_on_end each event e of GizmoDragEnd
{
    gizmoDemoEvents[0] = e.handle + 1u;
    gizmoDemoEvents[1] = frameIndex + 1u;
}
