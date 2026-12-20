module learn.widgets;
using ui.ui2d as ui;
using ui.theme;
using engine.text as text;

// Widgets, small: a row of tabs over a panel, a counter two buttons change, and a widget that comes and goes.

singleton Window : ui.Column { ui.Box(float2(640, 0), 12); ui.Stack(ui.Down, 8); ui.Style(ThemeSurface, ThemeText, 8); ui.Place(float2(640, 320)); }
singleton Tabs : ui.Row { ui.Stack(ui.Across, 4); }
singleton Counter : ui.Row { ui.Stack(ui.Across, 8, 0.5); }
singleton Reading : ui.Label { ui.Grow(1); ui.Box(float2(0, 40)); text.Text(size: 28); }
singleton Note : ui.Label { ui.Style(ThemeInset, ThemeTextDim, 4); ui.Box(float2(0, 32), 8); }

component TabIndex { uint index; }
component Step { int by; }
prefab Tab : ui.Button { TabIndex; ui.Grow(1); }
prefab StepButton : ui.Button { Step; ui.Box(float2(40, 40), 8); }

singleton State { uint tab; int count; }

void Start() { Build(); }

void Frame(State s)
{
    ui.React();
    Answer();
    PickTab(); UnpickTab();
    if (s.tab == 2) HideNote(); else ShowNote();
    SayCount();
    SayNote();
    ui.Layout();
}

void Build(Window window, Tabs tabs, Counter counter, Reading reading, Note note)
{
    cmd.AddChild(window, tabs);
    cmd.AddChild(window, counter);
    cmd.AddChild(window, note);
    for (uint i = 0; i < 3; i++) {
        text.Text t = {};
        t.size = 14;
        t.align = text.TextCentre;
        if (i == 0) text.textAdd(t, "Count"); else if (i == 1) text.textAdd(t, "About"); else text.textAdd(t, "No note");
        Entity tab = cmd.Spawn(Tab, TabIndex(i), t);
        cmd.AddChild(tabs, tab);
    }
    text.Text less = {}, more = {};
    less.size = 24; less.align = text.TextCentre; text.textAdd(less, "–");
    more.size = 24; more.align = text.TextCentre; text.textAdd(more, "+");
    Entity down = cmd.Spawn(StepButton, Step(-1), less);
    cmd.AddChild(counter, down);
    cmd.AddChild(counter, reading);
    Entity up = cmd.Spawn(StepButton, Step(1), more);
    cmd.AddChild(counter, up);
}

/// What this frame's press does, by what the widget pressed is.
void Answer(ui.Pointed at, State s)
{
    if (has<TabIndex>(at.pressed)) s.tab = get<TabIndex>(at.pressed).index;
    if (has<Step>(at.pressed)) s.count += get<Step>(at.pressed).by;
}

void PickTab(Entity e, in TabIndex tab, !ui.Picked, State s) { if (tab.index == s.tab) cmd.Add(e, ui.Picked); }
void UnpickTab(Entity e, in TabIndex tab, ui.Picked, State s) { if (tab.index != s.tab) cmd.Remove(e, ui.Picked); }
void ShowNote(Entity e, Note, ui.Hidden) { cmd.Remove(e, ui.Hidden); }
void HideNote(Entity e, Note, !ui.Hidden) { cmd.Add(e, ui.Hidden); }

void SayCount(ref text.Text t, Reading, State s)
{
    text.textClear(t);
    text.textAdd(t, "Count ");
    text.textAdd(t, s.count);
}

void SayNote(ref text.Text t, Note, State s)
{
    text.textClear(t);
    if (s.tab == 0) text.textAdd(t, "The buttons change the number."); else text.textAdd(t, "Laid out, pressed and drawn on the GPU.");
}
