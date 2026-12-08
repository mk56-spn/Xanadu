// Step 10: A complete 3D GPU UI arcade plaza built on ui.kit + ui.kit3d (backed by xanadu.world ECS entities).
// Panel 0 sits as a tilted master desk right in front of you: RISE, BREATHE, TINT and SPIN drive all 24 panels live.
import xanadu;
import ui;
import ui.kit;
import ui.kit3d;

const uint Panels = 24;
const uint DeskTint = 0, DeskSpin = 2, DeskRise = 3, DeskBreathe = 4;

[Screen(1920, 1080)] inbox Screen view;
block Ui ui[256];
block WalkRig rig;
block SpatialUi stage[24];

system build once
{
    uint palette = ui.clicks(DeskTint);
    float rise = 2.0 + ui.value(DeskRise, 0.35) * 22.0;
    float amp = ui.value(DeskBreathe, 0.25) * 0.22;
    float spin = ui.toggled(DeskSpin, true) ? 1.0 : 0.0;
    colour deskAccent = colours.oklch(0.76, 0.19, frac(float(palette) * 0.15));

    ui.begin(deskAccent);

    for (uint p = 0; p < Panels; p++)
    {
        uint id = p * 5;
        float pulse = p == 0 ? 1.0 : 1.0 + amp * sin(time * 2.2 * spin + float(p) * 0.65);
        colour accent = colours.oklch(0.74, 0.19, frac(float(p) / float(Panels) + float(palette) * 0.15));

        uint root = ui.panel(float2(0), float2(430 * pulse, 255), 14, 10);
        Text title = p == 0 ? text("MASTER DESK") : text("ARCADE ").appended(p);
        ui.label(root, title, 38, 0, 18, accent);

        uint body = ui.flexRow(root, 1, 0, 10);
        uint left = ui.flexColumn(body, 1, 8, 8);
        uint right = ui.flexColumn(body, 1, 8, 8);

        Text b0 = p == 0 ? text("TINT") : text("GO ").appended(ui.clicks(id + 0));
        Text b1 = p == 0 ? text("PING ").appended(ui.clicks(id + 1)) : text("PRESS ").appended(ui.clicks(id + 1));
        ui.button(left, id + 0, b0, 160, 44, accent, 1);
        ui.button(left, id + 1, b1, 160, 44, 1);
        ui.toggle(left, id + 2, p == 0 ? text("SPIN") : text("LOCK"), p == 0, 44, 1);

        ui.slider(right, id + 3, p == 0 ? text("RISE") : text("GAIN"), p == 0 ? 0.35 : 0.5, 44, 1);
        ui.slider(right, id + 4, p == 0 ? text("BREATHE") : text("RATE"), p == 0 ? 0.25 : 0.6, 44, 1);

        if (p == 0)
        {
            stage.tilted(0, root, float3(0, -85, 360), float3(0, 0, -1), -0.58, 0.72, rise);
        }
        else
        {
            float angle = (float(p - 1) / float(Panels - 1)) * TAU;
            float radius = 1100 + ((p - 1) % 3) * 260;
            float3 at = float3(sin(angle) * radius, 0, cos(angle) * radius);
            float3 inward = normalize(float3(-sin(angle), 0, -cos(angle)));
            uint style = (p - 1) % 4;
            if (style == 1)
                stage.tilted(p, root, at - float3(0, 340, 0), inward, 0.36, 0.92, rise);
            else if (style == 2)
                stage.flat(p, root, at - float3(0, 2, 0) + inward * 140, inward, 0.75, rise);
            else
                stage.upright(p, root, at, inward, 1.0, rise);
        }
    }

    ui.end();
}

stage.run(rig, ui, view) after build;
