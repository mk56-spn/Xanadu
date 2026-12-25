module ide.canvas_view;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.theme;
using ide.components;
using ide.game_panel as gamePanel;

// How the UI section's canvas (ide.design) looks at the game: its zoom, and the place of the game in its middle. The host
// draws the game's picture where `ideDesignView` says and sends back where it did (ideDesignAt[2]), a frame or two later:
// everything on the canvas is drawn and pressed through that, so an outline never parts from the picture.
//
// The wheel zooms about the pointer. A drag with the middle or right button, or with Space held, pans; so does Shift and the
// wheel, sideways. Ctrl+0 fits the screen, Ctrl+1 is 100 %, Ctrl+2 the selected widget, Ctrl+= and Ctrl+- a step in and out.

/// (the rows' number, rows, widgets, Busy | NoScene | HasGame), (the selected row, the target's size, how many edits aren't saved,
/// TextOnly for the code's own), (left, top and scale the game is drawn with, as asuint, the scale 0 while the host doesn't say).
public inbox uint4 ideDesignAt[3];
/// The game's left top on the world's target, and the pixels one of the game's takes; 0 while the section doesn't show.
outbox float4 ideDesignView[1];
/// A Spine game is shown, so there is something to zoom.
const uint HasGame = 4;

const float Least = 0.1, Most = 32, WheelZoom = 1.15, WheelPan = 64;
/// Round the whole screen when it is fitted, and round the selected widget, in the IDE's pixels.
const float FitMargin = 16, WidgetMargin = 96;
/// Showing the selected widget goes no closer than this.
const float Closest = 4;

/// What the zoom's buttons and its menu do; from Percent on, the zoom itself in percent.
const uint Fit = 1, Widget = 2, ZoomIn = 3, ZoomOut = 4, Percent = 10;

public singleton Canvas : ui.Widget { ui.Hidden; ui.Control; ui.Focusable; ui.HandlesWheel; ui.CustomDraw; ui.Position; }
public singleton ZoomBar : ui.Row { ui.Stack(ui.Horizontal, 0, ui.Stretch); }
component ViewAct { uint what; }
prefab ViewButton : ui.Button { ViewAct; ui.Box(float2(28, 26), half2(7, 0)); ui.Style(ThemeClear, ThemeText, 0); text.Text(size: 14, align: text.TextCentre); }
/// The zoom in percent; a press opens the list.
singleton ZoomLabel : ui.Button { ui.Box(float2(64, 26), half2(4, 0)); ui.ClipText; ui.Style(ThemeClear, ThemeText, 0); text.Text(size: 14, align: text.TextCentre); }

public singleton View {
    uint shows;
    uint loose;             // 0 while the whole screen is fitted, whatever size the canvas gets
    float zoom;             // the IDE's pixels one of the game's takes
    float2 middle;          // the game's place in the canvas's middle
    uint panning;
    float4 selected;        // the selected widget's rect in the game (ide.design keeps it); no width for none
    Entity choices;
}

struct ZoomRow { uint what; Characters words; Characters keys; };
static const ZoomRow Zooms[3] = { { Fit, "Fit the screen", "Ctrl+0" }, { Widget, "Selected widget", "Ctrl+2" }, { Percent + 100, "100%", "Ctrl+1" } };
static const ui.Named Percents[5] = { { Percent + 25, "25%" }, { Percent + 50, "50%" }, { Percent + 200, "200%" }, { Percent + 400, "400%" }, { Percent + 800, "800%" } };
/// The zooms a button or a key steps through.
static const float Steps[16] = { 0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 32 };

void Start()
{
    cmd.AddChild(gamePanel.Viewport, Canvas);
    cmd.SpawnChild(ZoomBar, ViewButton, ViewAct(ZoomOut), text.makeText("-", 16, text.TextCentre));
    cmd.AddChild(ZoomBar, ZoomLabel);
    cmd.SpawnChild(ZoomBar, ViewButton, ViewAct(ZoomIn), text.makeText("+", 16, text.TextCentre));
    cmd.SpawnChild(ZoomBar, ViewButton, ViewAct(Fit), text.makeText("Fit", 14, text.TextCentre));
    Entity choices = cmd.SpawnChild(ZoomLabel, menu.Menu, OwnMenu);
    for (uint z = 0; z < 3; z++) menu.addItem(choices, Zooms[z].what, Zooms[z].words, Zooms[z].keys);
    menu.addSeparator(choices);
    for (uint p = 0; p < 5; p++) menu.addItem(choices, Percents[p].verb, Percents[p].words);
    View.choices = choices;
}

public void show(bool shows)
{
    View.shows = shows ? 1 : 0;
    View.panning = 0;
    cmd.Set(Canvas, ui.Hidden, !shows);
    cmd.Set(gamePanel.LookBar, ui.Hidden, shows);
}

bool hasGame() { return View.shows != 0 && ideDesignAt.count > 2 && (ideDesignAt[0].w & HasGame) != 0; }

public float2 gameSize() { return ideDesignAt.count < 2 ? float2(1920, 1080) : max(float2(ideDesignAt[1].yz), 1); }

float2 canvasMiddle() { float4 r = Canvas.Box.rect; return r.xy + 0.5 * r.zw; }

/// The view asked for: the game's left top in the IDE's pixels, whole ones so that 100 % is pixel for pixel, and the scale.
float3 wantedView() { return float3(round(canvasMiddle() - View.middle * View.zoom), View.zoom); }

/// The view the game's picture is drawn through this frame.
public float3 canvasView()
{
    float3 drawn = ideDesignAt.count > 2 ? asfloat(ideDesignAt[2].xyz) : float3(0, 0, 0);
    if (drawn.z > 0) return drawn;
    float3 wanted = wantedView();
    return float3(wanted.xy, max(wanted.z, 1e-4));
}

/// Where a place on the target is in the game, and back.
public float2 onGame(float2 at) { float3 view = canvasView(); return (at - view.xy) / view.z; }
public float2 onCanvas(float2 at) { float3 view = canvasView(); return view.xy + at * view.z; }

/// Zooms to `zoom`, and what is under `at` stays there. It stops at 100 % on the way past.
void zoomAbout(float2 at, float zoom)
{
    if (View.zoom <= 0) return;
    if ((View.zoom < 0.999 && zoom > 1) || (View.zoom > 1.001 && zoom < 1)) zoom = 1;
    zoom = clamp(zoom, Least, Most);
    float2 from = at - canvasMiddle(), under = View.middle + from / View.zoom;
    View.zoom = zoom;
    View.middle = under - from / zoom;
    View.loose = 1;
}

void showRect(float4 rect, float margin, float most)
{
    float2 room = max(Canvas.Box.rect.zw - 2 * margin, 16);
    View.zoom = clamp(min(room.x / max(rect.z, 1), room.y / max(rect.w, 1)), Least, most);
    View.middle = rect.xy + 0.5 * rect.zw;
}

/// Brings a widget that is outside the canvas into its middle, at the same zoom.
public void reveal(float4 rect)
{
    float4 r = Canvas.Box.rect;
    float2 low = onCanvas(rect.xy), high = onCanvas(rect.xy + rect.zw);
    if (View.loose == 0 || (all(high > r.xy + 16) && all(low < r.xy + r.zw - 16))) return;
    View.middle = rect.xy + 0.5 * rect.zw;
}

void act(uint what)
{
    if (what == Fit) View.loose = 0;
    else if (what == Widget && View.selected.z > 0) { showRect(View.selected, WidgetMargin, Closest); View.loose = 1; }
    else if (what == ZoomIn) zoomAbout(canvasMiddle(), stepFrom(View.zoom, true));
    else if (what == ZoomOut) zoomAbout(canvasMiddle(), stepFrom(View.zoom, false));
    else if (what > Percent) { zoomAbout(canvasMiddle(), 1); zoomAbout(canvasMiddle(), 0.01 * float(what - Percent)); }
}

float stepFrom(float zoom, bool closer)
{
    float found = closer ? Most : Least;
    for (uint i = 0; i < 16; i++) {
        float at = Steps[i];
        if (closer && at > zoom * 1.01) found = min(found, at);
        if (!closer && at < zoom * 0.99) found = max(found, at);
    }
    return found;
}

/// Zooms and pans. Call it before what is pressed on the canvas is looked at.
public void HandleInput() { HearButtons(); HearMenu(); HearKeys(); HearPointer(); }

void HearButtons()
{
    Entity clicked = ui.PointerState.clicked;
    if ((ui.PointerState.buttons & 1) != 0 && has<ViewAct>(clicked)) act(get<ViewAct>(clicked).what);
}

void HearMenu() { if (menu.MenuState.value != 0 && menu.MenuState.menu == View.choices) act(menu.MenuState.value); }

void HearKeys()
{
    if (!hasGame() || !(keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl)) || keyHeld(KeyLeftAlt) || keyHeld(KeyRightAlt)) return;
    if (keyPressed(Key0)) act(Fit);
    if (keyPressed(Key1)) act(Percent + 100);
    if (keyPressed(Key2)) act(Widget);
    if (keyTyped(KeyEquals) || keyTyped(KeyPadPlus)) act(ZoomIn);
    if (keyTyped(KeyMinus) || keyTyped(KeyPadMinus)) act(ZoomOut);
}

void HearPointer()
{
    if (Pointer.held == 0 || !hasGame()) View.panning = 0;
    if (!hasGame()) return;
    bool pressed = ui.PointerState.active == Canvas;
    if ((pressed || ui.PointerState.hovered == Canvas) && Pointer.wheel != 0) {
        float notches = float(Pointer.wheel);
        if (keyHeld(KeyLeftShift) || keyHeld(KeyRightShift)) { View.middle.x -= notches * WheelPan / View.zoom; View.loose = 1; }
        else zoomAbout(Pointer.position, View.zoom * pow(WheelZoom, notches));
    }
    if (pressed && Pointer.pressed != 0 && ((Pointer.pressed & 6) != 0 || keyHeld(KeySpace))) View.panning = 1;
    if (View.panning == 0 || all(Pointer.moved == 0)) return;
    View.middle -= Pointer.moved / View.zoom;
    View.loose = 1;
}

/// The canvas covers the game's panel and the view stays on the game. Call it before ui.Layout.
public void Update() { FitCanvas(); FitView(); UpdateZoomLabel(); }

/// With a game to zoom the canvas is as large as the page has room for; else the picture keeps its shape.
void FitCanvas()
{
    bool fills = hasGame();
    if (has<ui.Grow>(gamePanel.Viewport) != fills) {
        if (fills) cmd.Add(gamePanel.Viewport, ui.Grow(1));
        else cmd.Remove(gamePanel.Viewport, ui.Grow);
    }
    if (fills) gamePanel.Viewport.Box.minSize = float2(0, 0);
    Canvas.Box.minSize = gamePanel.Viewport.Box.rect.zw;
}

/// The canvas's middle is always on the game, so it can't be lost.
void FitView()
{
    float2 size = gameSize();
    if (View.loose == 0 || View.zoom <= 0) showRect(float4(0, 0, size), FitMargin, Most);
    View.middle = clamp(View.middle, 0, size);
}

void UpdateZoomLabel()
{
    text.textClear(ZoomLabel.Text);
    text.textAdd(ZoomLabel.Text, uint(round(View.zoom * 100)));
    text.textAdd(ZoomLabel.Text, "%");
}

/// Tells the host where the game goes. Call it after ui.Layout.
public void Report() { ideDesignView[0] = hasGame() ? float4(wantedView(), 0) : float4(0, 0, 0, 0); }
