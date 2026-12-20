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

void Frame()
{
    ui.HandleInput();
    HandleClicks();
    SelectTab(); DeselectTab();
    if (State.tab == 2) HideNote(); else ShowNote();
    UpdateCountText();
    UpdateNoteText();
    ui.Layout();
}

void BuildWindow()
{
    cmd.AddChild(Window, Tabs);
    cmd.AddChild(Window, Counter);
    cmd.AddChild(Window, Note);
    addTab(0, "Count");
    addTab(1, "About");
    addTab(2, "No note");
    Entity down = cmd.Spawn(StepButton, Step(-1), ui.buttonText("–", 24));
    cmd.AddChild(Counter, down);
    cmd.AddChild(Counter, CountLabel);
    Entity up = cmd.Spawn(StepButton, Step(1), ui.buttonText("+", 24));
    cmd.AddChild(Counter, up);
}

void addTab(uint index, Characters label)
{
    Entity tab = cmd.Spawn(Tab, TabIndex(index), ui.buttonText(label));
    cmd.AddChild(Tabs, tab);
}

/// Handles clicks on the tabs and the step buttons.
void HandleClicks()
{
    if (has<TabIndex>(ui.PointerState.clicked)) State.tab = get<TabIndex>(ui.PointerState.clicked).index;
    if (has<Step>(ui.PointerState.clicked)) State.count += get<Step>(ui.PointerState.clicked).amount;
}

void SelectTab(Entity e, in TabIndex tab, !ui.Selected) { if (tab.index == State.tab) cmd.Add(e, ui.Selected); }
void DeselectTab(Entity e, in TabIndex tab, ui.Selected) { if (tab.index != State.tab) cmd.Remove(e, ui.Selected); }
void ShowNote(Entity e, Note, ui.Hidden) { cmd.Remove(e, ui.Hidden); }
void HideNote(Entity e, Note, !ui.Hidden) { cmd.Add(e, ui.Hidden); }

void UpdateCountText(ref text.Text t, CountLabel)
{
    text.textClear(t);
    text.textAdd(t, "Count ");
    text.textAdd(t, State.count);
}

void UpdateNoteText(ref text.Text t, Note)
{
    text.textClear(t);
    if (State.tab == 0) text.textAdd(t, "The buttons change the number."); else text.textAdd(t, "Layout, input and drawing all run on the GPU.");
}
