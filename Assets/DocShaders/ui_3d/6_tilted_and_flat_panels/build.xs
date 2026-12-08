// Step 6: Tilted and flat panels (stage.upright, stage.tilted, stage.flat) built on ui.kit + ui.kit3d.
// One Ui block holds three independent panels placed into 3D space as an upright kiosk, a tilted desk, and a floor pad.
import xanadu;
import ui;
import ui.kit;
import ui.kit3d;

[Default(8)] uniform float rise;

[Screen(1920, 1080)] inbox Screen view;
block Ui ui[24];
block WalkRig rig;
block SpatialUi stage[3];

system build once
{
    ui.begin(colours.oklch(0.76, 0.18, 0.14));

    for (uint p = 0; p < 3; p++)
    {
        uint id = p * 3;
        colour accent = colours.oklch(0.76, 0.18, float(p) / 3.0 + 0.12);
        Text title = p == 0 ? text("UPRIGHT KIOSK") : p == 1 ? text("TILTED DESK") : text("FLOOR PAD");

        uint root = ui.panel(float2(0), float2(420, 240), 14, 10);
        ui.label(root, title, 40, 0, 16, accent);
        ui.button(root, id + 0, text("CLICKS ").appended(ui.clicks(id + 0)), 360, 44, accent, 1);
        ui.toggle(root, id + 1, text("ACTIVE"), p == 1, 44, 1);
        ui.slider(root, id + 2, text("LEVEL"), 0.35 + float(p) * 0.2, 44, 1);

        if (p == 0)
            stage.upright(0, root, float3(0, 0, 620), float3(0, 0, -1), 1.0, rise);
        else if (p == 1)
            stage.tilted(1, root, float3(-185, -80, 340), normalize(float3(0.40, 0, -0.92)), -0.60, 0.72, rise);
        else
            stage.flat(2, root, float3(185, -2, 320), normalize(float3(-0.30, 0, -0.95)), 0.74, rise);
    }

    ui.end();
}

stage.run(rig, ui, view) after build;
