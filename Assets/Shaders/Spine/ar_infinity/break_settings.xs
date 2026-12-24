module ar_infinity.break_settings;
using ar_infinity.breaks as breaks;
using ui.setting_rows as rows;
using engine.actions as actions;

// The settings of breaks (ar_infinity/breaks), and their key.

actions Rests { BreakTimer: Key9; }

singleton Rows { Entity on; Entity dim; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Breaks", rows.IconPause);
    Rows.on = rows.addSwitch(group, "Dim and timer", breaks.Breaks.on, Rests.BreakTimer);
    Rows.dim = rows.addSlider(group, "Dim the playfield by", rows.Percent, breaks.Breaks.dim, 0, 1);
}

/// Takes the settings from their rows. Call it after slider.HandleInput.
public void Apply()
{
    if (!rows.isMade(Rows.dim)) return;
    breaks.Breaks.on = rows.isOn(Rows.on);
    breaks.Breaks.dim = rows.valueOf(Rows.dim);
}
