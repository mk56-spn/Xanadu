module learn.ui_gizmo_script;
use engine.input;
use engine.view;
use ui.ui3d_gizmo;

// The gizmo demo's scripted pointer, for shots: it writes engine.input's Pointer component after input_ingest and
// before the gizmo's interaction (the demo imports this module before ui.ui3d_gizmo, and systems order by buffer
// access in author order). Timeline, by world frame:
//   20..44  hover X axis (highlight)
//   45..74  drag X axis by 0.62 m (GizmoSnap snaps it to 0.5)
//   90..104 hover Z ring
//   105..134 drag Z ring by 0.85 rad (snaps to 0.75)
// The scripted pointer aims at projected world points on the selected object's start transform (gizmoDemoTarget,
// written each frame by the demo).

[Default(1)] public uniform uint gizmoDemoScript;

/// The selected target's transform, written by the demo for the script: [0] = position (w unused), [1] = angles (w = 1 when valid).
public pool Buffer gizmoDemoTarget[1] { type: float4, rows: 2 };

float2 demoScriptProject(View v, float3 p)
{
    float4 c = viewClip(v, p);
    float2 ndc = c.xy / max(abs(c.w), 1e-6);
    return float2((ndc.x * 0.5 + 0.5) * screenSize.x, (0.5 - ndc.y * 0.5) * screenSize.y);
}

float demoScriptPixelsPerWorld(View v, float3 p)
{
    float ahead = dot(v.row3, float4(p, 1.0));
    return ahead > ViewNear ? v.eye.w / ahead : v.eye.w / ViewNear;
}

system gizmo_demo_script
    after input_ingest
    each entity cam (in View v)
{
    if (gizmoDemoScript == 0u) return;
    list float4 dragStart[1];
    list float2 lastAt[1];
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    if (gizmoDemoTarget[1].w == 0.0) return;
    uint f = frameIndex;
    float2 at = float2(8.0, 8.0);
    uint held = 0u;
    uint pressed = 0u;
    uint released = 0u;
    if (f >= 20u && f < 45u) {
        at = demoScriptProject(v, gizmoDemoTarget[0].xyz + float3(0.35, 0.0, 0.0));
    } else if (f >= 45u && f < 75u) {
        if (f == 45u) dragStart[0] = gizmoDemoTarget[0];
        float t = saturate(float(f - 45u) / 25.0);
        at = demoScriptProject(v, dragStart[0].xyz + float3(0.35 + 0.62 * t, 0.0, 0.0));
        if (f == 45u) { pressed = 1u; held = 1u; }
        else if (f >= 74u) { released = 1u; }
        else held = 1u;
    } else if (f >= 90u && f < 105u) {
        float3 base = gizmoDemoTarget[0].xyz;
        float r = GizmoRingPixels / max(demoScriptPixelsPerWorld(v, base), 1e-4);
        at = demoScriptProject(v, base + float3(cos(0.6), sin(0.6), 0.0) * r);
    } else if (f >= 105u && f < 135u) {
        if (f == 105u) dragStart[0] = gizmoDemoTarget[0];
        float t = saturate(float(f - 105u) / 25.0);
        float ang = 0.6 + 0.85 * t;
        float3 base = dragStart[0].xyz;
        float r = GizmoRingPixels / max(demoScriptPixelsPerWorld(v, base), 1e-4);
        at = demoScriptProject(v, base + float3(cos(ang), sin(ang), 0.0) * r);
        if (f == 105u) { pressed = 1u; held = 1u; }
        else if (f >= 134u) { released = 1u; }
        else held = 1u;
    }
    Pointer* p = at<Pointer>(input - 1u);
    p->at = at;
    p->moved = at - lastAt[0];
    lastAt[0] = at;
    p->held = held;
    p->pressed = pressed;
    p->released = released;
    p->wheel = 0;
}
