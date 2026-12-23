module ar_infinity.break_settings;
using ar_infinity.breaks as breaks;
using ui.setting_rows as rows;
using engine.input as input;

// The settings of breaks (ar_infinity/breaks), and their key.

singleton Rows { Entity on; Entity dim; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Breaks", rows.IconPause);
    Rows.on = rows.addSwitch(group, "Dim and timer  (9)", breaks.Breaks.on);
    Rows.dim = rows.addSlider(group, "Dim the playfield by", rows.Percent, breaks.Breaks.dim, 0, 1);
}

/// Takes the settings from their rows. Call it after slider.HandleInput.
public void Apply()
{
    if (!rows.isMade(Rows.dim)) return;
    if (input.keyPressed(input.Key1 + 8)) rows.turn(Rows.on);
    breaks.Breaks.on = rows.isOn(Rows.on);
    breaks.Breaks.dim = rows.valueOf(Rows.dim);
}
