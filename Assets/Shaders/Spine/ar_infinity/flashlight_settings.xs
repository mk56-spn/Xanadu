module ar_infinity.flashlight_settings;
using ar_infinity.draw as draw;
using ui.setting_rows as rows;
using engine.input as input;

// The settings of the flashlight in ar_infinity/draw, and its key. `build` adds them to any widget; the world decides which one.

singleton Rows { Entity on; Entity size; Entity softness; Entity darkness; Entity delay; Entity dims; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Flashlight", rows.IconLight);
    Rows.on = rows.addSwitch(group, "On  (7)", draw.Light.on);
    Rows.size = rows.addSlider(group, "Size", rows.Pixels, draw.Light.radius, 60, 700);
    Rows.softness = rows.addSlider(group, "Soft edge", rows.Percent, draw.Light.softness, 0, 1);
    Rows.darkness = rows.addSlider(group, "Darkness outside", rows.Percent, draw.Light.darkness, 0, 1);
    Rows.delay = rows.addSlider(group, "Trails the cursor by", rows.Milliseconds, draw.Light.delay, 0, 0.5);
    Rows.dims = rows.addSwitch(group, "Dim while holding a slider", draw.Light.dimOnSliders);
}

/// Takes the settings from their rows. Call it after slider.HandleInput.
public void Apply()
{
    if (!rows.isMade(Rows.dims)) return;
    if (input.keyPressed(input.Key1 + 6)) rows.turn(Rows.on);
    draw.Light.on = rows.isOn(Rows.on);
    draw.Light.radius = rows.valueOf(Rows.size);
    draw.Light.softness = rows.valueOf(Rows.softness);
    draw.Light.darkness = rows.valueOf(Rows.darkness);
    draw.Light.delay = rows.valueOf(Rows.delay);
    draw.Light.dimOnSliders = rows.isOn(Rows.dims);
}
