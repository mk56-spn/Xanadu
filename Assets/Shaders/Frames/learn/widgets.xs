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

void Start()
{
    cmd.AddChild(Window, Tabs);
    cmd.AddChild(Window, Counter);
    cmd.AddChild(Window, Note);
    addTab(0, "Count");
    addTab(1, "About");
    addTab(2, "No note");
    cmd.SpawnChild(Counter, StepButton, Step(-1), ui.buttonText("–", 24));
    cmd.AddChild(Counter, CountLabel);
    cmd.SpawnChild(Counter, StepButton, Step(1), ui.buttonText("+", 24));
}

void Frame()
{
    ui.HandleInput();
    PickTab(); StepCount();
    UpdateTabSelection();
    UpdateNoteVisibility();
    UpdateCountText();
    UpdateNoteText();
    ui.Layout();
}

void addTab(uint index, Characters label)
{
    cmd.SpawnChild(Tabs, Tab, TabIndex(index), ui.buttonText(label));
}

void PickTab(in TabIndex tab, ui.Clicked[] clicks) { State.tab = tab.index; }
void StepCount(in Step step, ui.Clicked[] clicks) { State.count += step.amount; }
void UpdateTabSelection(Entity e, in TabIndex tab) { cmd.Set(e, ui.Selected, tab.index == State.tab); }
void UpdateNoteVisibility(Entity e, Note) { cmd.Set(e, ui.Hidden, State.tab == 2); }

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
