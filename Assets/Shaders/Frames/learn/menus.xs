module learn.menus;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.theme;
using engine.text as text;

// Menu example: a menu bar, a dropdown, and a context menu on an area. A label shows the last choice.

singleton Window : ui.Column { ui.Box(float2(640, 0), 12); ui.Stack(ui.Vertical, 8); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(640, 320)); }
singleton Bar : menu.MenuBar { }
singleton ChoiceLabel : ui.Label { ui.Box(float2(0, 40)); text.Text(size: 28); }
singleton Controls : ui.Row { ui.Stack(ui.Horizontal, 8); }
singleton ResetButton : ui.Button { }
singleton Difficulty : menu.Dropdown { }
/// A second window, at the target's bottom right corner, where menus have to open towards the left and upwards.
singleton Canvas : ui.Label { ui.Box(float2(400, 240), 8); ui.Style(ThemeInset, ThemeTextDim, 8); text.Text(size: 14, align: text.TextCentre); ui.Position(float2(1500, 820)); }

/// The items' values. 0 means no choice.
const uint New = 1, Open = 2, Save = 3, Quit = 4, OpenRecent = 5, WordWrap = 10, LineNumbers = 11, Zoom = 12, Cut = 20, Copy = 21, Paste = 22, Colour = 23;
const uint Easy = 1, Normal = 2, Hard = 3;

void Start() { BuildWindow(); BuildMenus(); SetFirstValues(); }

void Frame()
{
    ui.HandleInput();
    menu.HandleInput();
    HandleChoice();
    ui.Layout();
}

void BuildWindow(Window window, Bar bar, ChoiceLabel label, Controls controls, ResetButton reset, Difficulty difficulty)
{
    cmd.AddChild(window, bar);
    cmd.AddChild(window, label);
    cmd.AddChild(window, controls);
    cmd.AddChild(controls, reset);
    cmd.AddChild(controls, difficulty);
}

void BuildMenus(Bar bar, Difficulty difficulty, Canvas canvas)
{
    Entity file = menu.addMenu(bar, "File");
    menu.addItem(file, New, "New", "Ctrl+N");
    menu.addItem(file, Open, "Open…", "Ctrl+O");
    Entity recent = menu.addSubmenu(file, "Open recent");
    menu.addItem(recent, OpenRecent, "song.sm");
    menu.addItem(recent, OpenRecent, "another song.sm");
    Entity older = menu.addSubmenu(recent, "Older");
    menu.addItem(older, OpenRecent, "first song.sm");
    Entity save = menu.addItem(file, Save, "Save", "Ctrl+S");
    cmd.Add(save, menu.Disabled);
    menu.addSeparator(file);
    menu.addItem(file, Quit, "Quit");

    Entity view = menu.addMenu(bar, "View");
    Entity wrap = menu.addItem(view, WordWrap, "Word wrap", "Alt+Z");
    cmd.Add(wrap, menu.Checked);
    menu.addItem(view, LineNumbers, "Line numbers");
    menu.addSeparator(view);
    menu.addItem(view, Zoom, "Reset zoom");

    Entity levels = menu.addMenu(difficulty);
    menu.addItem(levels, Easy, "Easy");
    menu.addItem(levels, Normal, "Normal");
    menu.addItem(levels, Hard, "Hard");

    Entity edit = menu.addContextMenu(canvas);
    menu.addItem(edit, Cut, "Cut", "Ctrl+X");
    menu.addItem(edit, Copy, "Copy", "Ctrl+C");
    menu.addItem(edit, Paste, "Paste", "Ctrl+V");
    menu.addSeparator(edit);
    Entity colours = menu.addSubmenu(edit, "Colour");
    menu.addItem(colours, Colour, "Red");
    menu.addItem(colours, Colour, "Green");
}

void SetFirstValues(Difficulty difficulty, ResetButton reset, Canvas canvas, ChoiceLabel label)
{
    menu.setChoice(difficulty, Normal);
    text.textAdd(*at<text.Text>(reset), "Reset");
    text.textAdd(*at<text.Text>(canvas), "Right-click here");
    text.textAdd(*at<text.Text>(label), "Nothing chosen");
}

/// Shows the chosen item's label. Word wrap and Line numbers also turn their check mark on and off.
void HandleChoice(menu.MenuState menus, ui.PointerState pointer, ChoiceLabel label)
{
    text.Text* t = at<text.Text>(label);
    if (has<ResetButton>(pointer.clicked)) { text.textClear(*t); text.textAdd(*t, "Nothing chosen"); }
    if (menus.value == 0) return;
    text.textClear(*t);
    text.textAdd(*t, "Chosen: ");
    menu.addLabel(*t, menus.chosen);
    if (menus.value != WordWrap && menus.value != LineNumbers) return;
    if (has<menu.Checked>(menus.chosen)) cmd.Remove(menus.chosen, menu.Checked); else cmd.Add(menus.chosen, menu.Checked);
}
