module learn.ui_gizmo_script;
use engine.input;
use engine.view;
use ui.ui3d_gizmo;
import xanadu.space;

// The gizmo demo's scripted pointer, for shots: it writes engine.input's Pointer component after input_ingest and
// before the gizmo and the demo's selection read it. Timeline, by world frame:
//   20..44   hover the X arrow (highlight)
//   45..74   drag the X arrow +0.62 m (GizmoSnap snaps it to +0.5)
//   90..104  hover the Z ring
//   105..134 drag the Z ring +0.85 rad (snaps to 0.785, three 15° steps)
//   150..152 click the green box: the gizmo moves to it (the demo turns it to local axes at 160)
//   170..184 hover its ZX plane handle (local: turned with the box)
//   185..214 drag the plane 0.7 m along its local z and 0.4 m along its local x (snapped to 0.75, 0.5)
// The pointer aims at projected world points on the selected object's transform (gizmoDemoTarget, written each frame
// by the demo; a drag aims from the transform it started on).

[Default(1)] public uniform uint gizmoDemoScript;

/// The selected target's transform, written by the demo for the script: [0] = position, [1] = angles (w = 1 when
/// something is selected).
public pool Buffer gizmoDemoTarget[1] { type: float4, rows: 2 };

/// The green box's place, where the script clicks to select it.
public const float3 GizmoDemoGreen = float3(1.9, -0.7, 0.15);

float2 demoScriptProject(View v, float3 p)
{
    float4 c = viewClip(v, p);
    float2 ndc = c.xy / max(abs(c.w), 1e-6);
    return float2((ndc.x * 0.5 + 0.5) * screenSize.x, (0.5 - ndc.y * 0.5) * screenSize.y);
}

/// A point on the Z ring (in the world's XY plane) at `ang` round a gizmo at `base`.
float3 demoRingPoint(View v, float3 base, float ang)
{
    return base + float3(cos(ang), sin(ang), 0.0) * (GizmoRingPixels * gizmoWorldPerPixel(v, base));
}

/// The middle of a local ZX plane handle (its square runs 22..48 design pixels out along both axes).
float3 demoPlanePoint(View v, float3 base, float3 angles)
{
    float3 u = rotate3(float3(0.0, 0.0, 1.0), angles);
    float3 w = rotate3(float3(1.0, 0.0, 0.0), angles);
    return base + (u + w) * (35.0 * gizmoWorldPerPixel(v, base));
}

system gizmo_demo_script
    after input_ingest
    each entity cam (in View v)
{
    if (gizmoDemoScript == 0u) return;
    list float4 dragStart[2];
    list float2 lastAt[1];
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    if (gizmoDemoTarget[1].w == 0.0) return;
    uint f = frameIndex;
    float2 at = float2(8.0, 8.0);
    uint held = 0u;
    uint pressed = 0u;
    uint released = 0u;
    // A drag: pressed on its first frame, held through, let go on its last.
    uint dragFirst = 0xFFFFFFFFu;
    uint dragLast = 0u;
    if (f >= 20u && f < 45u) {
        at = demoScriptProject(v, gizmoDemoTarget[0].xyz + float3(0.35, 0.0, 0.0));
    } else if (f >= 45u && f < 75u) {
        if (f == 45u) dragStart[0] = gizmoDemoTarget[0];
        float t = saturate(float(f - 45u) / 25.0);
        at = demoScriptProject(v, dragStart[0].xyz + float3(0.35 + 0.62 * t, 0.0, 0.0));
        dragFirst = 45u; dragLast = 74u;
    } else if (f >= 90u && f < 105u) {
        at = demoScriptProject(v, demoRingPoint(v, gizmoDemoTarget[0].xyz, 0.6));
    } else if (f >= 105u && f < 135u) {
        if (f == 105u) dragStart[0] = gizmoDemoTarget[0];
        float t = saturate(float(f - 105u) / 25.0);
        at = demoScriptProject(v, demoRingPoint(v, dragStart[0].xyz, 0.6 + 0.85 * t));
        dragFirst = 105u; dragLast = 134u;
    } else if (f >= 150u && f < 153u) {
        at = demoScriptProject(v, GizmoDemoGreen);
        if (f == 151u) pressed = 1u;
        held = f == 151u ? 1u : 0u;
        released = f == 152u ? 1u : 0u;
    } else if (f >= 170u && f < 185u) {
        at = demoScriptProject(v, demoPlanePoint(v, gizmoDemoTarget[0].xyz, gizmoDemoTarget[1].xyz));
    } else if (f >= 185u && f < 215u) {
        if (f == 185u) { dragStart[0] = gizmoDemoTarget[0]; dragStart[1] = gizmoDemoTarget[1]; }
        float t = saturate(float(f - 185u) / 25.0);
        float3 angles = dragStart[1].xyz;
        float3 move = rotate3(float3(0.4, 0.0, 0.7), angles) * t;
        at = demoScriptProject(v, demoPlanePoint(v, dragStart[0].xyz, angles) + move);
        dragFirst = 185u; dragLast = 214u;
    }
    if (f == dragFirst) { pressed = 1u; held = 1u; }
    else if (f == dragLast) released = 1u;
    else if (f > dragFirst && f < dragLast) held = 1u;
    Pointer* p = at<Pointer>(input - 1u);
    p->at = at;
    p->moved = at - lastAt[0];
    lastAt[0] = at;
    p->held = held;
    p->pressed = pressed;
    p->released = released;
    p->wheel = 0;
}
