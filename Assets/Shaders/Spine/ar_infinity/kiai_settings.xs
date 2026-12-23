module ar_infinity.kiai_settings;
using ar_infinity.kiai as kiai;
using ui.setting_rows as rows;
using engine.input as input;

// The settings of kiai time (ar_infinity/kiai), and its key.

singleton Rows { Entity on; Entity strength; Entity stars; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Kiai time", rows.IconStar);
    Rows.on = rows.addSwitch(group, "On  (8)", kiai.Kiai.on);
    Rows.strength = rows.addSlider(group, "Flash on the beat", rows.Percent, kiai.Kiai.strength, 0, 1);
    Rows.stars = rows.addSwitch(group, "Star fountains", kiai.Kiai.stars);
}

/// Takes the settings from their rows. Call it after slider.HandleInput.
public void Apply()
{
    if (!rows.isMade(Rows.stars)) return;
    if (input.keyPressed(input.Key1 + 7)) rows.turn(Rows.on);
    kiai.Kiai.on = rows.isOn(Rows.on);
    kiai.Kiai.strength = rows.valueOf(Rows.strength);
    kiai.Kiai.stars = rows.isOn(Rows.stars);
}
