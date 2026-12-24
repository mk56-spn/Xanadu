module ar_infinity.kiai_settings;
using ar_infinity.kiai as kiai;
using ui.setting_rows as rows;
using engine.actions as actions;

// The settings of kiai time (ar_infinity/kiai), and its key.

actions Chorus { Kiai: Key8; }

singleton Rows { Entity on; Entity strength; Entity stars; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Kiai time", rows.IconStar);
    Rows.on = rows.addSwitch(group, "On", kiai.Kiai.on, Chorus.Kiai);
    Rows.strength = rows.addSlider(group, "Flash on the beat", rows.Percent, kiai.Kiai.strength, 0, 1);
    Rows.stars = rows.addSwitch(group, "Star fountains", kiai.Kiai.stars);
}

/// Takes the settings from their rows. Call it after slider.HandleInput.
public void Apply()
{
    if (!rows.isMade(Rows.stars)) return;
    kiai.Kiai.on = rows.isOn(Rows.on);
    kiai.Kiai.strength = rows.valueOf(Rows.strength);
    kiai.Kiai.stars = rows.isOn(Rows.stars);
}
