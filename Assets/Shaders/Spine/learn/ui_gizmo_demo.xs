module learn.ui_gizmo_demo;
use engine.input;
use engine.view;
use learn.ui_gizmo_script;
use ui.ui3d_gizmo;
use learn.ui_gizmo_demo_scene;

// UI GIZMO: the 3D move/rotate gizmo (ui/ui3d_gizmo.xs) on three lit objects (engine.mesh shapes, render.forward).
// Click an object to attach the gizmo; drag an axis arrow, plane handle or ring; snap is on (GizmoSnap, 0.25).
// The script uniform (gizmoDemoScript, default 1) drives the pointer for shots: hover the X arrow, drag it +0.62 m
// (snapped to +0.5), hover the Z ring, drag it +0.85 rad (snapped to 0.75). Set it to 0 for live input.
// Open: ./run.sh shaders --open=Spine/learn/ui_gizmo_demo --shot=... --shot-frame=...
