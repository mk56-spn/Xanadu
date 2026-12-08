// Quick start: sensible default 2D UI systems (ui.kit).
// Declare `block Ui ui[24];` and a Screen inbox, describe your layout and widgets in `build`, then call
// `ui.run(view) after build;` (or call `ui.layout()`, `ui.interact(view)`, `ui.draw(view)` separately to replace any piece).
import xanadu;
import ui;
import ui.kit;

const uint NextBtn = 1, ResetBtn = 2, Compact = 3, Borders = 4, Roundness = 5, Swatch0 = 6;

[Screen(960, 540)] inbox Screen view;
block Ui ui[24];
resource uint pickedSwatch;

system build once
{
    uint swatch = pickedSwatch;
    colour accent = colours.oklch(0.74, 0.18, float(swatch) / 6.0);
    bool compact = ui.toggled(Compact, false);
    bool borders = ui.toggled(Borders, true);
    float radius = ui.value(Roundness, 0.45);
    float pad = compact ? 8 : 18;
    float gap = compact ? 6 : 12;

    ui.begin(accent, colour(0.08, 0.09, 0.12), borders);
    uint root = ui.panel(view.rect.centre, float2(820, 440), pad, gap);

    uint header = ui.row(root, 50, 8, 8, true);
    ui.label(header, text("2D UI DEFAULTS"), 34, 1, 16);
    if (ui.button(header, NextBtn, text("NEXT"), 96, 34, accent))
        pickedSwatch = (swatch + 1) % 6;
    if (ui.button(header, ResetBtn, text("RESET"), 96, 34))
    {
        pickedSwatch = 2;
        ui.reset();
    }

    uint body = ui.flexRow(root, 1, 0, gap);
    uint side = ui.column(body, 226, 12, gap);
    ui.toggle(side, Compact, text("COMPACT"), false);
    ui.toggle(side, Borders, text("BORDERS"), true);
    ui.slider(side, Roundness, text("ROUNDNESS"), 0.45);

    uint swatches = ui.grid(body, 3, 1, pad, gap);
    for (uint s = 0; s < 6; s++)
        if (ui.swatch(swatches, Swatch0 + s, colours.oklch(0.66, 0.18, float(s) / 6.0), s == swatch, 4 + radius * 36))
            pickedSwatch = s;

    ui.label(root, text("PICKED SWATCH ").appended(swatch + 1), 36, 0, 14, accent);
    ui.end();
}

ui.run(view) after build;
