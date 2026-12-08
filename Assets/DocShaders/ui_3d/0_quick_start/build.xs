// Quick start: sensible default 3D UI systems (ui.kit + ui.kit3d).
// Declare `block Ui`, `block WalkRig` and `block SpatialUi`, build your UI and place panels in 3D, then call
// `stage.run(rig, ui, view) after build;` (or call `ui.layout()`, `rig.walk()`, `rig.pick()`, `stage.draw()`, `stage.compose()` separately).
import xanadu;
import ui;
import ui.kit;
import ui.kit3d;

const uint Btn1 = 1, Btn2 = 2, Tog1 = 3, Tog2 = 4, HueSlider = 5, GlowSlider = 6;

[Default(10)] uniform float rise;

[Screen(1920, 1080)] inbox Screen view;
block Ui ui[16];
block WalkRig rig;
block SpatialUi stage[1];

system build once
{
    float hue = ui.value(HueSlider, 0.14);
    colour accent = colours.oklch(0.75, 0.18, hue);

    ui.begin(accent);
    uint root = ui.panel(float2(0), float2(500, 320), 16, 12);
    ui.label(root, text("3D UI DEFAULTS"), 46, 0, 18, accent);

    uint body = ui.flexRow(root, 1, 0, 12);
    uint left = ui.flexColumn(body, 1, 12, 10);
    uint right = ui.flexColumn(body, 1, 12, 10);

    ui.button(left, Btn1, text("PRESSES ").appended(ui.clicks(Btn1)), 180, 48, 1);
    ui.button(left, Btn2, text("PRESSES ").appended(ui.clicks(Btn2)), 180, 48, 1);
    ui.toggle(left, Tog1, text("TOGGLE 1"), false, 48, 1);

    ui.toggle(right, Tog2, text("TOGGLE 2"), true, 48, 1);
    ui.slider(right, HueSlider, text("HUE"), 0.14, 48, 1);
    ui.slider(right, GlowSlider, text("GLOW"), 0.65, 48, 1);
    ui.end();

    stage.upright(0, root, float3(0, 0, 520), float3(0, 0, -1), 1.0, rise);
}

stage.run(rig, ui, view) after build;
