module bench_gizmo;
use engine.input;
use engine.view;
use engine.mesh;
use ui.ui3d_gizmo;

// The bench's probe for ui3d's move/rotate gizmo (Tools/Bench/Spine/gizmo.json): an eye and benchGizmos targets in a
// row, each wearing Gizmo. With benchActive 0 nothing moves (the gizmo at rest: its interaction gate holds and only
// the kept mesh is drawn); with 1 the eye orbits every frame, so every gizmo re-picks and rebuilds its mesh each frame.

[Default(1)] uniform uint benchGizmos;
[Default(0)] uniform uint benchActive;

system bench_gizmo
    once
{
    list uint s[2];   // targets made, eye's id + 1
    if (s[1] == 0u) {
        let eye = spawn;
        add View() to eye;
        s[1] = eye.id + 1u;
    }
    uint want = min(benchGizmos, 16u);
    for (uint i = s[0]; i < want; i++) {
        let e = spawn;
        float x = (float(i % 4u) - 1.5) * 2.2;
        float y = (float(i / 4u) - 1.5) * 1.6;
        add Transform(offset: float3(x, y, 0.0), scale: 1.0, angles: float3(0.0, 0.3 * float(i), 0.0)) to e;
        add Gizmo(local: i & 1u) to e;
    }
    s[0] = max(s[0], want);
    uint eyeId = s[1] - 1u;
    if (!has<View>(eyeId)) return;
    float turn = benchActive != 0u ? float(frameIndex) * 0.01 : 0.0;
    float3 at = float3(sin(turn) * -9.0, -2.5, cos(turn) * -9.0);
    View v = viewLooking(at, turn, 0.25, 0.9);
    at<View>(eyeId)->row0 = v.row0;
    at<View>(eyeId)->row1 = v.row1;
    at<View>(eyeId)->row2 = v.row2;
    at<View>(eyeId)->row3 = v.row3;
    at<View>(eyeId)->eye = v.eye;
}
