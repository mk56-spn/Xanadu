module ar_infinity.apex_settings;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using ar_infinity.apex as apex;
using ar_infinity.apex_particles as embers;
using ui.setting_rows as rows;

// Personal settings declared by the Apex shader skin: particle density, gravity, circle bounce, and molten dissolve strength.
// The card is automatically hidden whenever another skin is active.

singleton Rows { Entity group; Entity density; Entity gravity; Entity bounce; Entity dissolve; }

public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Apex skin", rows.IconStar);
    Rows.group = group;
    Rows.density = rows.addSlider(group, "Particle density", rows.Percent, embers.Settings.density, 0, 1);
    Rows.gravity = rows.addSlider(group, "Gravity", rows.Percent, embers.Settings.gravityScale, 0.1, 2.5);
    Rows.bounce = rows.addSlider(group, "Circle bounce", rows.Percent, embers.Settings.bounce, 0, 0.95);
    Rows.dissolve = rows.addSlider(group, "Slider dissolve", rows.Percent, apex.Options.dissolveStrength, 0, 1);
}

public void Apply()
{
    if (!rows.isMade(Rows.density)) return;
    rows.setShown(Rows.group, draw.Wanted.skin == map.Apex);
    embers.Settings.density = rows.valueOf(Rows.density);
    embers.Settings.gravityScale = rows.valueOf(Rows.gravity);
    embers.Settings.bounce = rows.valueOf(Rows.bounce);
    apex.Options.dissolveStrength = rows.valueOf(Rows.dissolve);
}
