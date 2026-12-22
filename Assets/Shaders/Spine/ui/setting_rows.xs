module ui.setting_rows;
using ui.ui2d as ui;
using ui.slider as slider;
using ui.theme;
using engine.text as text;

// Rows of settings: a title, a name with a switch, a name and value over a slider. A file of settings adds its rows to any widget, keeps
// the entities it gets back, and reads them each frame. learn/flashlight_settings is an example.
//
//     void Frame() { ui.HandleInput(); slider.HandleInput(); my_settings.Apply(); …; rows.UpdateValues(); ui.Layout(); }

/// How a slider's value is written. Seconds are shown as ms for Milliseconds. PowerOfTwo: the slider holds log2 of the seconds.
public const uint Pixels = 0, Percent = 1, Milliseconds = 2, PowerOfTwo = 3;

component Shows { Entity bar; uint unit; }
prefab Title : ui.Label { ui.Box(float2(0, 40)); ui.Style(ThemeNone, ThemeTextBright, 0); }
prefab Block : ui.Column { ui.Stack(ui.Vertical, 0); }
prefab Row : ui.Row { ui.Stack(ui.Horizontal, 8, 0.5); }
prefab Name : ui.Label { ui.Grow(1); ui.Box(float2(0, 24)); }
prefab Value : ui.Label { Shows; ui.Style(ThemeNone, ThemeTextDim, 0); ui.Box(float2(0, 24)); }

public void addTitle(Entity parent, Characters words) { cmd.SpawnChild(parent, Title, text.makeText(words, 20)); }

/// Returns the switch.
public Entity addSwitch(Entity parent, Characters name, bool on)
{
    Entity row = cmd.SpawnChild(parent, Row);
    cmd.SpawnChild(row, Name, text.makeText(name, 14));
    return cmd.SpawnChild(row, slider.SwitchBox, slider.Switch(on, on ? 1 : 0));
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
/// Whether the slider is being dragged. A setting that is slow to change can wait until it isn't.
public bool isHeld(Entity e) { return ui.PointerState.active == e; }

/// Writes the sliders' values beside their names. Call it before ui.Layout.
public void UpdateValues(ref text.Text t, in Shows s)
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
