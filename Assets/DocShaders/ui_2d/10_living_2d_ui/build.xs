// Step 10: A living 2D GPU UI studio built on ui.kit (backed by xanadu.world ECS entities).
// Combines panels, rows, columns, a 3x2 swatch grid, sliders, toggles, a live custom preview slot, and a footer.
import xanadu;
import ui;
import ui.kit;

const uint ResetBtn = 1, SpeedSlider = 2, GlowSlider = 3, SpinToggle = 4, Swatch0 = 5, Preset0 = 11;

[Screen(960, 540)] inbox Screen view;
block Ui ui[32];
resource uint pickedSwatch;
resource uint pickedPreset;
resource uint previewRow;

system build once
{
    uint swatch = pickedSwatch;
    uint preset = pickedPreset;
    colour accent = colours.oklch(0.75, 0.19, float(swatch) / 6.0);

    ui.begin(accent, colour(0.07, 0.08, 0.11));
    uint root = ui.panel(view.rect.centre, float2(840, 456), 16, 10);

    uint header = ui.row(root, 46, 8, 8, true);
    ui.label(header, text("LIVING 2D GPU STUDIO"), 30, 1, 16, accent);
    if (ui.button(header, ResetBtn, text("RESET"), 96, 30))
    {
        pickedSwatch = 1;
        pickedPreset = 0;
        ui.reset();
    }

    uint body = ui.flexRow(root, 1, 0, 12);
    uint side = ui.column(body, 236, 10, 8);
    ui.slider(side, SpeedSlider, text("SPEED"), 0.55, 44);
    ui.slider(side, GlowSlider, text("GLOW"), 0.70, 44);
    ui.toggle(side, SpinToggle, text("SPIN"), true, 38);
    previewRow = ui.slot(side, 120, 1, 10);

    uint right = ui.flexColumn(body, 1, 0, 10);
    uint swatches = ui.grid(right, 3, 1, 10, 8);
    for (uint s = 0; s < 6; s++)
    {
        if (ui.swatch(swatches, Swatch0 + s, colours.oklch(0.66, 0.19, float(s) / 6.0), s == swatch))
            pickedSwatch = s;
    }

    uint presets = ui.row(right, 54, 8, 8, true);
    for (uint p = 0; p < 4; p++)
    {
        if (ui.button(presets, Preset0 + p, text("PRESET ").appended(p + 1), 100, 38, p == preset ? accent : colour(0, 0, 0, 0), 1))
            pickedPreset = p;
    }

    ui.label(root, text("SWATCH ").appended(swatch + 1).appended(text("   PRESET ")).appended(preset + 1), 36, 0, 13, accent);
    ui.end();
}

ui.run(view) after build;

// Custom GPU preview rendered directly into the UI slot, using the live slider & toggle values:
system preview after ui_run once
{
    ItemVertex corner(uint k) => ui.rowQuad(view, item.corner(k), previewRow);
    raster quad of corner

    each fragment i
    {
        float speed = ui.value(SpeedSlider, 0.55);
        float glow = ui.value(GlowSlider, 0.70);
        float angle = ui.toggled(SpinToggle, true) ? time * (0.6 + speed * 2.4) : 0.0;
        colour accent = colours.oklch(0.75, 0.19, float(pickedSwatch) / 6.0);
        float2 size = ui.size(previewRow);
        colour c = colour(0.09, 0.11, 0.16);
        float ring = Circle(min(size.x, size.y) * (0.26 + glow * 0.12)).measured(i.local).outlined(4, 1.5);
        float orb = Circle(9).moved(float2(cos(angle), sin(angle)) * 28).filled(i.local, 1.5);
        c.paint(ring, accent);
        c.paint(orb, colours.white);
        merge c.withAlpha(Box(size, 10).filled(i.local, 1)) into frame with blend mix;
    }
}
