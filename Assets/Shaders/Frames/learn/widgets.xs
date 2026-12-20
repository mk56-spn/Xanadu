module learn.widgets;
using ui.ui2d as ui;
using ui.theme;
using engine.text as text;

// Widget example: a row of tabs, a counter with two buttons, and a label that is hidden on one of the tabs.

singleton Window : ui.Column { ui.Box(float2(640, 0), 12); ui.Stack(ui.Vertical, 8); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(640, 320)); }
singleton Tabs : ui.Row { ui.Stack(ui.Horizontal, 4); }
singleton Counter : ui.Row { ui.Stack(ui.Horizontal, 8, 0.5); }
singleton CountLabel : ui.Label { ui.Grow(1); ui.Box(float2(0, 40)); text.Text(size: 28); }
singleton Note : ui.Label { ui.Style(ThemeInset, ThemeTextDim, 4); ui.Box(float2(0, 32), 8); }

component TabIndex { uint index; }
component Step { int amount; }
prefab Tab : ui.Button { TabIndex; ui.Grow(1); }
prefab StepButton : ui.Button { Step; ui.Box(float2(40, 40), 8); }

singleton State { uint tab; int count; }

void Start() { BuildWindow(); }

void Frame(State s)
{
    ui.HandleInput();
    HandleClicks();
    SelectTab(); DeselectTab();
    if (s.tab == 2) HideNote(); else ShowNote();
    UpdateCountText();
    UpdateNoteText();
    ui.Layout();
}

void BuildWindow(Window window, Tabs tabs, Counter counter, CountLabel countLabel, Note note)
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
    cmd.AddChild(counter, countLabel);
    Entity up = cmd.Spawn(StepButton, Step(1), more);
    cmd.AddChild(counter, up);
}

/// Handles clicks on the tabs and the step buttons.
void HandleClicks(ui.PointerState pointer, State s)
{
    if (has<TabIndex>(pointer.clicked)) s.tab = get<TabIndex>(pointer.clicked).index;
    if (has<Step>(pointer.clicked)) s.count += get<Step>(pointer.clicked).amount;
}

void SelectTab(Entity e, in TabIndex tab, !ui.Selected, State s) { if (tab.index == s.tab) cmd.Add(e, ui.Selected); }
void DeselectTab(Entity e, in TabIndex tab, ui.Selected, State s) { if (tab.index != s.tab) cmd.Remove(e, ui.Selected); }
void ShowNote(Entity e, Note, ui.Hidden) { cmd.Remove(e, ui.Hidden); }
void HideNote(Entity e, Note, !ui.Hidden) { cmd.Add(e, ui.Hidden); }

void UpdateCountText(ref text.Text t, CountLabel, State s)
{
    text.textClear(t);
    text.textAdd(t, "Count ");
    text.textAdd(t, s.count);
}

void UpdateNoteText(ref text.Text t, Note, State s)
{
    text.textClear(t);
    if (s.tab == 0) text.textAdd(t, "The buttons change the number."); else text.textAdd(t, "Layout, input and drawing all run on the GPU.");
}
