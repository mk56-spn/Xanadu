module learn.dock;
using ui.ui2d as ui;
using ui.dock as dock;
using ui.theme;
using engine.text as text;

// Dock example: three stacks of tabs in two splits. Drag a splitter to resize, click a header to show its tab, and drag a
// header onto another stack, or onto a stack's edge to split it.

singleton Window : ui.Widget { ui.Grow(1); ui.Style(ThemeBackdrop, ThemeText, 0); }
prefab Page : ui.Label { ui.Box(float2(0, 0), 16); ui.Style(ThemeNone, ThemeText, 0); }

void Start() { BuildDock(); }

void Frame()
{
    ui.HandleInput();
    dock.HandleInput();
    dock.Update();
    ui.Layout();
}

void BuildDock()
{
    Entity split = dock.addSplit(Window, ui.Horizontal, 0.25);
    Entity left = dock.addStack(split);
    Entity right = dock.addSplit(split, ui.Vertical, 0.65);
    Entity middle = dock.addStack(right);
    Entity bottom = dock.addStack(right);
    addPage(left, "Explorer", "The files of the project");
    addPage(left, "Resources", "Textures and sounds");
    addPage(middle, "Game", "The game draws here");
    addPage(bottom, "Inspect", "The selected entity's components");
    addPage(bottom, "Output", "Prints and failed checks");
    addPage(bottom, "Data", "Watched rows");
}

void addPage(Entity stack, Characters title, Characters words)
{
    Entity tab = dock.addTab(stack, title);
    cmd.SpawnChild(tab, Page, text.makeText(words, 20, text.TextCentre));
}
