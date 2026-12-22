module ar_infinity.map_settings;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using ui.setting_rows as rows;
using engine.input as input;

// How a map is shown: the skin's opacity, approach circles and autoplay's cursor, with their keys.

/// What the sliders start at. A new value from outside moves them.
[Default(1)] uniform float skinOpacity;
[Default(0)] uniform float preempt;      // seconds an approach circle takes; 0 is the map's length
[Default(0.05)] uniform float clearOpacity;      // what key 2 sets

const float ShortestApproach = 1;

singleton Rows { Entity opacity; Entity rings; Entity forever; Entity approach; Entity cursor; float lastOpacity = -1; float lastPreempt = -1; }

/// Call it once the map is there.
public void build(Entity parent)
{
    Entity group = rows.addGroup(parent, "Map", rows.IconCircle);
    Rows.opacity = rows.addSlider(group, "Skin opacity  (1, 2)", rows.Percent, skinOpacity, 0.02, 1);
    Rows.rings = rows.addSwitch(group, "Approach circles  (4)", true);
    Rows.approach = rows.addSlider(group, "Approach circles take", rows.PowerOfTwo, log2(map.Map.lastStart), log2(ShortestApproach), log2(map.Map.lastStart));
    Rows.forever = rows.addSwitch(group, "They never close in  (3)", false);
    Rows.cursor = rows.addSwitch(group, "Cursor  (5)", true);
}

/// Opacity and approach time change when their slider is let go, as the pile or the lists are then made again.
public void Apply()
{
    draw.Wanted.opacity = Rows.lastOpacity < 0 ? skinOpacity : draw.Wanted.opacity;
    if (!rows.isMade(Rows.cursor)) return;
    if (skinOpacity != Rows.lastOpacity) { Rows.lastOpacity = skinOpacity; rows.setValue(Rows.opacity, skinOpacity); }
    if (preempt != Rows.lastPreempt) { Rows.lastPreempt = preempt; rows.setValue(Rows.approach, log2(preempt > 0 ? preempt : map.Map.lastStart)); }
    if (input.keyPressed(input.Key1)) rows.setValue(Rows.opacity, 1);
    if (input.keyPressed(input.Key1 + 1)) rows.setValue(Rows.opacity, clearOpacity);
    if (input.keyPressed(input.Key1 + 2)) rows.turn(Rows.forever);
    if (input.keyPressed(input.Key1 + 3)) rows.turn(Rows.rings);
    if (input.keyPressed(input.Key1 + 4)) rows.turn(Rows.cursor);

    draw.Wanted.hideRings = !rows.isOn(Rows.rings);
    draw.Wanted.hideCursor = !rows.isOn(Rows.cursor);
    if (!rows.isHeld(Rows.opacity)) draw.Wanted.opacity = rows.valueOf(Rows.opacity);
    if (!rows.isHeld(Rows.approach)) draw.Wanted.preempt = rows.isOn(Rows.forever) ? draw.Forever : min(exp2(rows.valueOf(Rows.approach)), map.Map.lastStart);
}
