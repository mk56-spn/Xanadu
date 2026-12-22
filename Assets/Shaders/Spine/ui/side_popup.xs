module ui.side_popup;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.theme;

// A popup that slides in over the right side of the screen, as tall as the screen; it scrolls. Tab or the handle at the edge opens and closes it;
// a press outside doesn't, so it can stay open beside what its settings change. A world has one. It knows nothing of its content:
// another file adds its widgets to SidePopup.
//
//     void Start() { my_settings.Build(side.SidePopup); }
//     void Frame() { ui.HandleInput(); side.HandleInput(); …; ui.Layout(); }

const float Width = 340, HandleWidth = 28, HandleHeight = 96, SlideTime = 0.045;

public singleton SidePopup : ui.Column {
    ui.Hidden; ui.Scroll; ui.Box(float2(Width, 0), 14); ui.Stack(ui.Vertical, 12); ui.Style(ThemeRaised, ThemeText, 0); ui.Position(float2(1e5, 0));
}
public singleton Handle : ui.Widget {
    ui.Control; ui.Box(float2(HandleWidth, HandleHeight), 4); ui.Style(ThemeRaised, ThemeText, 6); ui.Position(float2(1e5, 0));
    text.Text(size: 18, align: text.TextCentre);
}

/// `open` can be set at any time. `shown` goes from 0 to 1 as it slides in.
public singleton SideState { bool open; float shown; }

/// Opens, closes and moves the popup. Call it between ui.HandleInput and ui.Layout.
public void HandleInput()
{
    MovePopup();
}

void MovePopup()
{
    if (ui.PointerState.clicked == Handle || keyPressed(KeyTab)) SideState.open = !SideState.open;
    float to = SideState.open ? 1 : 0;
    SideState.shown = lerp(to, SideState.shown, exp(-dt / SlideTime));
    if (abs(SideState.shown - to) < 0.002) SideState.shown = to;

    float left = round(screenSize.x - Width * SideState.shown);
    SidePopup.Position.offset = float2(left, 0);
    SidePopup.Box.minSize = float2(Width, screenSize.y);
    Handle.Position.offset = float2(left - HandleWidth, round(0.5 * (screenSize.y - HandleHeight)));
    cmd.Set(SidePopup, ui.Hidden, SideState.shown <= 0);
    if (SideState.open) text.setText(Handle, ">"); else text.setText(Handle, "<");
}
