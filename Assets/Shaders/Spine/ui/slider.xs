module ui.slider;
using engine.input;
using ui.ui2d as ui;
using ui.theme;

// Sliders and switches. Neither takes the keyboard focus, so a game's own keys go on working after one is used.
//
//     singleton VolumeBar : slider.SliderBar { slider.Slider(0.8, 0, 1); }
//     singleton MuteSwitch : slider.SwitchBox { }
//     void Frame() { ui.HandleInput(); slider.HandleInput(); …; ui.Layout(); }

/// `value` can be set at any time.
public component Slider { float value; float minimum; float maximum = 1; }
/// `on` can be set at any time. `shown` follows it, for the picture.
public component Switch { bool on; float shown; }

public prefab SliderBar : ui.Widget { Slider; ui.Control; ui.CustomDraw; ui.Box(float2(0, 24)); }
public prefab SwitchBox : ui.Widget { Switch; ui.Control; ui.CustomDraw; ui.Box(float2(44, 24)); }

/// Moves the slider that is held and turns the switch that was clicked. Call it after ui.HandleInput.
public void HandleInput() { DragSlider(); TurnSwitches(); }

/// Radius of the knob in pixels.
public const float Knob = 9;
const float SwitchTime = 0.03;

/// Where the knob of a slider `width` pixels wide is, from the slider's middle.
public float knobAt(Slider s, float width)
{
    return lerp(Knob, width - Knob, saturate((s.value - s.minimum) / max(s.maximum - s.minimum, 1e-6))) - 0.5 * width;
}

/// How large a switch is drawn in a box this size: a wider box has it at its left, as a column's children are as wide as it is.
public float2 switchSize(float2 box) { return float2(min(box.x, box.y * 44 / 24), box.y); }

void DragSlider()
{
    Entity e = ui.PointerState.active;
    if (!has<Slider>(e) || (Pointer.held & 1) == 0) return;
    float4 rect = get<ui.Box>(e).rect;
    Slider* s = at<Slider>(e);
    s->value = lerp(s->minimum, s->maximum, saturate((ui.pointerFor(e).x - rect.x - Knob) / max(rect.z - 2 * Knob, 1)));
}

void TurnSwitches(Entity e, ref Switch s)
{
    if (ui.PointerState.clicked == e && (ui.PointerState.buttons & 1) != 0) s.on = !s.on;
    s.shown = lerp(s.on ? 1 : 0, s.shown, exp(-dt / SwitchTime));
}

colour SliderLook(Entity e, in ui.Box b, in Slider s, SliderBar, !ui.Skinned, Pixel px)
{
    float knob = knobAt(s, b.rect.z);
    float track = ui.boxCoverage(px.local, float2(b.rect.z, 6), 3);
    bool used = ui.PointerState.hovered == e || ui.PointerState.active == e;
    float4 c = px.local.x < knob ? Theme.colours[ThemePressed] : Theme.colours[ThemeInset];
    c.a *= track;
    float disc = saturate(Knob + 0.5 - length(px.local - float2(knob, 0)));
    float4 top = Theme.colours[used ? ThemeTextBright : ThemeText];
    return float4(lerp(c.rgb, top.rgb, disc), max(c.a, disc));
}

colour SwitchLook(Entity e, in ui.Box b, in Switch s, SwitchBox, !ui.Skinned, Pixel px)
{
    float4 c = lerp(Theme.colours[ThemeInset], Theme.colours[ThemePressed], s.shown);
    float2 size = switchSize(b.rect.zw), at = px.local + float2(0.5 * (b.rect.z - size.x), 0);
    c.a *= ui.boxCoverage(at, size, 0.5 * size.y);
    float reach = 0.5 * (size.x - size.y);
    float disc = saturate(Knob + 0.5 - length(at - float2(lerp(-reach, reach, s.shown), 0)));
    float4 top = Theme.colours[ui.PointerState.hovered == e ? ThemeTextBright : ThemeText];
    return float4(lerp(c.rgb, top.rgb, disc), max(c.a, disc));
}
