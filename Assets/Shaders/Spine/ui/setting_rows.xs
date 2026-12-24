module ui.setting_rows;
using ui.ui2d as ui;
using ui.slider as slider;
using ui.theme;
using engine.text as text;
using engine.actions as actions;

// Groups of settings: a title over rows, each a name with a switch, or a name and value over a slider. A file of settings adds its
// group to any widget, keeps the entities it gets back, and reads them each frame. ar_infinity/flashlight_settings is an example.
//
//     void Frame() { ui.HandleInput(); slider.HandleInput(); my_settings.Apply(); …; rows.UpdateValues(); ui.Layout(); }

/// How a slider's value is written. Seconds are shown as ms for Milliseconds. PowerOfTwo: the slider holds log2 of the seconds.
public const uint Pixels = 0, Percent = 1, Milliseconds = 2, PowerOfTwo = 3;

/// The symbol of a group, for a skin that draws one (ui.aero): a hit circle, a note, a light, a star, a pause sign or a list.
public const uint IconCircle = 0, IconSound = 1, IconLight = 2, IconStar = 3, IconPause = 4, IconList = 5;
public component Group { uint icon; }

component Shows { Entity bar; uint unit; }
prefab Card : ui.Column { Group; ui.Stack(ui.Vertical, 8); ui.Box(float2(0, 0), 12); ui.Style(ThemeInset, ThemeText, 10); }
public prefab Title : ui.Label { ui.Box(float2(0, 32)); ui.Style(ThemeNone, ThemeTextBright, 0); }
prefab Block : ui.Column { ui.Stack(ui.Vertical, 0); }
prefab Row : ui.Row { ui.Stack(ui.Horizontal, 8, 0.5); }
prefab Name : ui.Label { ui.Grow(1); ui.Box(float2(0, 24)); }
prefab Value : ui.Label { Shows; ui.Style(ThemeNone, ThemeTextDim, 0); ui.Box(float2(0, 24)); }

/// Returns the group, which its rows are added to.
public Entity addGroup(Entity parent, Characters title, uint icon)
{
    Entity group = cmd.SpawnChild(parent, Card, Group(icon));
    cmd.SpawnChild(group, Title, text.makeText(title, 20));
    return group;
}

/// Returns the switch.
public Entity addSwitch(Entity parent, Characters name, bool on)
{
    Entity row = cmd.SpawnChild(parent, Row);
    cmd.SpawnChild(row, Name, text.makeText(name, 14));
    return cmd.SpawnChild(row, slider.SwitchBox, slider.Switch(on, on ? 1 : 0));
}

/// A switch that an action turns too. The key the player has it on stands beside it.
public Entity addSwitch(Entity parent, Characters name, bool on, uint action)
{
    Entity row = cmd.SpawnChild(parent, Row);
    cmd.SpawnChild(row, Name, text.makeText(name, 14));
    cmd.SpawnChild(row, Hint, ShowsKey(action));
    Entity e = cmd.SpawnChild(row, slider.SwitchBox, slider.Switch(on, on ? 1 : 0));
    cmd.Add(e, TurnedBy(action));
    return e;
}

/// The key an action is on, in a row of its own or anywhere else.
public component ShowsKey { uint action; }
public prefab Hint : ui.Label { ShowsKey; text.Text(size: 13); ui.Style(ThemeNone, ThemeTextDim, 0); ui.Box(float2(0, 24)); }

/// A row to press, one of a list: a name, and something shorter at its end. ui.PointerState.clicked is it when it is.
/// It looks chosen while Picked.on is.
public component Picked { bool on; }
public prefab Choice : ui.Row { Picked; ui.Control; ui.Focusable; ui.Stack(ui.Horizontal, 8, 0.5); ui.Box(float2(0, 26), 6); ui.Style(ThemeNone, ThemeText, 4); }

prefab Side : ui.Row { ui.Stack(ui.Horizontal, 4, 0.5); }
/// A line of its own for choices side by side.
public Entity addChoices(Entity parent) { return cmd.SpawnChild(parent, Side); }
/// Returns the choice.
public Entity addChoice(Entity line, Characters name)
{
    Entity e = cmd.SpawnChild(line, Choice);
    cmd.Add(e, ui.Grow(1));
    cmd.SpawnChild(e, Name, text.makeText(name, 14));
    return e;
}
public Entity addChoice(Entity line, Characters name, uint action)
{
    Entity e = addChoice(line, name);
    cmd.SpawnChild(e, Hint, ShowsKey(action));
    return e;
}
public void pick(Entity e, bool on) { if (has<Picked>(e)) at<Picked>(e)->on = on; }

/// The action that turns a switch.
public component TurnedBy { uint action; }
/// A singleton switch setting: `public singleton On : rows.SwitchSetting { slider.Switch(true, 1); rows.TurnedBy(Keys.Light); }`.
public prefab SwitchSetting : slider.SwitchBox { }
/// A singleton slider setting: `public singleton Flash : rows.SliderSetting { slider.Slider(0.35, 0, 1); }`.
public prefab SliderSetting : slider.SliderBar { }

/// Attaches a singleton switch setting to `parent` with label `name`.
public void add(Entity parent, Characters name, Entity control)
{
    Entity row = cmd.SpawnChild(parent, Row);
    cmd.SpawnChild(row, Name, text.makeText(name, 14));
    cmd.AddChild(row, control);
}

/// Attaches a singleton slider setting to `parent` with label `name` and value display `unit`.
public void add(Entity parent, Characters name, uint unit, Entity control)
{
    Entity block = cmd.SpawnChild(parent, Block);
    Entity row = cmd.SpawnChild(block, Row);
    cmd.SpawnChild(row, Name, text.makeText(name, 14));
    cmd.AddChild(block, control);
    cmd.SpawnChild(row, Value, Shows(control, unit));
}

/// Returns the slider.
public Entity addSlider(Entity parent, Characters name, uint unit, float value, float minimum, float maximum)
{
    Entity block = cmd.SpawnChild(parent, Block);
    Entity row = cmd.SpawnChild(block, Row);
    cmd.SpawnChild(row, Name, text.makeText(name, 14));
    Entity bar = cmd.SpawnChild(block, slider.SliderBar, slider.Slider(value, minimum, maximum));
    cmd.SpawnChild(row, Value, Shows(bar, unit));
    return bar;
}

/// Whether the row is there yet.
public bool isMade(Entity e) { return has<slider.Switch>(e) || has<slider.Slider>(e); }
public bool isOn(Entity e) { return get<slider.Switch>(e).on; }
public void setOn(Entity e, bool on) { at<slider.Switch>(e)->on = on; }
public void turn(Entity e) { setOn(e, !isOn(e)); }
public float valueOf(Entity e) { return get<slider.Slider>(e).value; }
public void setValue(Entity e, float value) { at<slider.Slider>(e)->value = value; }
public void setMaximum(Entity e, float maximum) { at<slider.Slider>(e)->maximum = maximum; }
/// Whether the slider is being dragged. A setting that is slow to change can wait until it isn't.
public bool isHeld(Entity e) { return ui.PointerState.active == e; }
/// Shows or hides a group card, or a switch/slider's row (its parent Row or Block).
public void setShown(Entity e, bool shown) { cmd.Set(e, ui.Hidden, !shown); }
public void setRowShown(Entity e, bool shown) { cmd.Set(parentOf(e), ui.Hidden, !shown); }

/// Turns the switches whose action was pressed, writes the keys they are on, marks picked choices, and writes slider values beside their names. Call it before ui.Layout.
public void UpdateValues()
{
    TurnByAction();
    WriteKeys();
    MarkChoices();
    WriteValues();
}

void TurnByAction(in TurnedBy by, ref slider.Switch sw) { if (actions.pressed(by.action)) sw.on = !sw.on; }

void WriteKeys(ref text.Text t, in ShowsKey s)
{
    text.textClear(t);
    if (actions.bindAt(s.action, 0) != 0) actions.addKeys(t, actions.bindAt(s.action, 0));
}

void MarkChoices(Entity e, in Picked p, ref ui.Style style) { style.background = p.on ? ThemeSelected : ui.PointerState.hovered == e ? ThemeHover : ThemeNone; }

void WriteValues(ref text.Text t, in Shows s)
{
    if (!has<slider.Slider>(s.bar)) return;
    float v = valueOf(s.bar);
    text.textClear(t);
    if (s.unit == Pixels) { text.textAddFixed(t, v, 0); text.textAdd(t, " px"); }
    if (s.unit == Percent) { text.textAddFixed(t, 100 * v, 0); text.textAdd(t, "%"); }
    if (s.unit == Milliseconds) { text.textAddFixed(t, 1000 * v, 0); text.textAdd(t, " ms"); }
    if (s.unit == PowerOfTwo) {
        float seconds = exp2(v);
        if (seconds < 60) { text.textAddFixed(t, seconds, 1); text.textAdd(t, " s"); }
        else { text.textAddFixed(t, seconds / 60, 1); text.textAdd(t, " min"); }
    }
}
