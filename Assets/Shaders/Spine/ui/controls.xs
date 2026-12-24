module ui.controls;
using engine.text as text;
using ui.ui2d as ui;
using ui.slider as slider;
using ui.theme;

// Checkboxes, radio buttons, progress bars, dividers, spacers and cards.
//
//     prefab Subtitles : controls.CheckBox { ui.buttonText("Subtitles", 16); }
//     void Frame() { ui.HandleInput(); slider.HandleInput(); controls.HandleInput(); …; ui.Layout(); }
//
// A checkbox and a radio button hold a slider.Switch, whose `on` can be read and set at any time, and their Text stands beside
// the mark. Radio buttons with the same parent are one choice: a click on one turns the others off.

/// How far along a ProgressBar is, 0..1.
public component Progress { float value = 0.5; }

public prefab CheckBox : ui.Widget { slider.Switch; ui.Control; ui.CustomDraw; ui.Box(float2(0, 26), half2(MarkRoom, 0)); }
public prefab RadioButton : ui.Widget { slider.Switch; ui.Control; ui.CustomDraw; ui.Box(float2(0, 26), half2(MarkRoom, 0)); }
public prefab ProgressBar : ui.Widget { Progress; ui.CustomDraw; ui.Box(float2(160, 8)); ui.Style(ThemeInset, ThemeAccent, 4); }
/// A line between things in a stack that stretches them.
public prefab Divider : ui.Widget { ui.Box(float2(1, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
/// Takes the room that is left in a line.
public prefab Spacer : ui.Widget { ui.Grow(1); }
/// A raised column with an edge.
public prefab Card : ui.Column { ui.Box(float2(0, 0), 16); ui.Stack(ui.Vertical, 12, ui.Stretch); ui.Style(ThemeRaised, ThemeText, 8); ui.Border(ThemeEdge); }

/// The side of a mark, and the room beside the text on either side.
const float Mark = 18, MarkRoom = 26;

/// Turns the other radio buttons off when one is clicked. Call it after slider.HandleInput.
public void HandleInput() { PickRadios(); }

void PickRadios()
{
    Entity e = ui.PointerState.clicked, group = parentOf(e);
    if (!has<RadioButton>(e) || (ui.PointerState.buttons & 1) == 0) return;
    at<slider.Switch>(e)->on = true;
    if (!has<ui.Box>(group)) return;
    for (uint i = 0; i < childCount(group); i++) {
        Entity other = childAt(group, i);
        if (other != e && has<RadioButton>(other)) at<slider.Switch>(other)->on = false;
    }
}

/// The text beside a mark drawn already.
float4 withText(Entity e, ui.Box b, text.Text* t, float2 offset, float4 mark)
{
    if (t.count == 0) return mark;
    float4 ink = t.colour;
    ink.a *= text.textCoverage(t, float4(b.rect.x + MarkRoom, b.rect.y, b.rect.z, b.rect.w), b.rect.xy + 0.5 * b.rect.zw + offset);
    return ui.over(ink, mark);
}

float distanceToLine(float2 p, float2 a, float2 b)
{
    float2 edge = b - a;
    return length(p - a - edge * saturate(dot(p - a, edge) / dot(edge, edge)));
}

colour CheckLook(Entity e, in ui.Box b, in slider.Switch s, in text.Text t, CheckBox, !ui.Skinned, Pixel px)
{
    float2 p = float2(px.local.x + 0.5 * b.rect.z - 0.5 * Mark, px.local.y);
    float4 edge = Theme.colours[ui.PointerState.hovered == e ? ThemeAccent : ThemeEdge], fill = lerp(Theme.colours[ThemeInset], Theme.colours[ThemeAccent], s.shown);
    edge.a *= ui.boxCoverage(p, float2(Mark, Mark), 4);
    fill.a *= ui.boxCoverage(p, float2(Mark - 2, Mark - 2), 3);
    float4 tick = Theme.colours[ThemeSurface];
    tick.a = s.shown * saturate(1.5 - min(distanceToLine(p, float2(-4.5, 0), float2(-1.5, 3.5)), distanceToLine(p, float2(-1.5, 3.5), float2(4.5, -3.5))));
    return withText(e, b, t, px.local, ui.over(tick, ui.over(fill, edge)));
}

colour RadioLook(Entity e, in ui.Box b, in slider.Switch s, in text.Text t, RadioButton, !ui.Skinned, Pixel px)
{
    float2 p = float2(px.local.x + 0.5 * b.rect.z - 0.5 * Mark, px.local.y);
    float4 edge = Theme.colours[ui.PointerState.hovered == e || s.on ? ThemeAccent : ThemeEdge], fill = Theme.colours[ThemeInset], dot = Theme.colours[ThemeAccent];
    float away = length(p);
    edge.a *= saturate(0.5 * Mark + 0.5 - away);
    fill.a *= saturate(0.5 * Mark - 0.5 - away);
    dot.a *= s.shown * saturate(5 - away);
    return withText(e, b, t, px.local, ui.over(dot, ui.over(fill, edge)));
}

colour ProgressLook(in ui.Box b, in ui.Style s, in Progress p, ProgressBar, !ui.Skinned, Pixel px)
{
    float whole = ui.boxCoverage(px.local, b.rect.zw, s.cornerRadius);
    float4 c = float4(b.background), done = Theme.colours[min(s.textColour, ThemeColours - 1)];
    c = lerp(c, done, saturate(b.rect.z * saturate(p.value) - (px.local.x + 0.5 * b.rect.z) + 0.5));
    return float4(c.rgb, c.a * whole);
}
