module learn.menus;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.theme;
using engine.text as text;

// Menu example: a menu bar, a dropdown, and a context menu on an area. A label shows the last choice.

singleton Window : ui.Column { ui.Box(float2(640, 0), 12); ui.Stack(ui.Vertical, 8); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(640, 320)); }
singleton Bar : menu.MenuBar { }
singleton ChoiceLabel : ui.Label { ui.Box(float2(0, 40)); text.makeText("Nothing chosen", 28); }
singleton Controls : ui.Row { ui.Stack(ui.Horizontal, 8); }
singleton ResetButton : ui.Button { ui.buttonText("Reset"); }
singleton Difficulty : menu.Dropdown { }
/// A second window, at the target's bottom right corner, where menus have to open towards the left and upwards.
singleton Canvas : ui.Label { ui.Box(float2(400, 240), 8); ui.Style(ThemeInset, ThemeTextDim, 8); text.makeText("Right-click here", 14, text.TextCentre); ui.Position(float2(1500, 820)); }

/// The items' values. 0 means no choice.
const uint New = 1, Open = 2, Save = 3, Quit = 4, OpenRecent = 5, WordWrap = 10, LineNumbers = 11, Zoom = 12, Cut = 20, Copy = 21, Paste = 22, Colour = 23;
const uint Easy = 1, Normal = 2, Hard = 3;

void Start() { BuildWindow(); BuildMenus(); SetFirstDifficulty(); }

void Frame()
{
    ui.HandleInput();
    menu.HandleInput();
    HandleChoice();
    ui.Layout();
}

void BuildWindow()
{
    cmd.AddChild(Window, Bar);
    cmd.AddChild(Window, ChoiceLabel);
    cmd.AddChild(Window, Controls);
    cmd.AddChild(Controls, ResetButton);
    cmd.AddChild(Controls, Difficulty);
}

void BuildMenus()
{
    Entity file = menu.addMenu(Bar, "File");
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

    Entity view = menu.addMenu(Bar, "View");
    Entity wrap = menu.addItem(view, WordWrap, "Word wrap", "Alt+Z");
    cmd.Add(wrap, menu.Checked);
    menu.addItem(view, LineNumbers, "Line numbers");
    menu.addSeparator(view);
    menu.addItem(view, Zoom, "Reset zoom");

    Entity levels = menu.addMenu(Difficulty);
    menu.addItem(levels, Easy, "Easy");
    menu.addItem(levels, Normal, "Normal");
    menu.addItem(levels, Hard, "Hard");

    Entity edit = menu.addContextMenu(Canvas);
    menu.addItem(edit, Cut, "Cut", "Ctrl+X");
    menu.addItem(edit, Copy, "Copy", "Ctrl+C");
    menu.addItem(edit, Paste, "Paste", "Ctrl+V");
    menu.addSeparator(edit);
    Entity colours = menu.addSubmenu(edit, "Colour");
    menu.addItem(colours, Colour, "Red");
    menu.addItem(colours, Colour, "Green");
}

void SetFirstDifficulty() { menu.setChoice(Difficulty, Normal); }

/// Shows the chosen item's label. Word wrap and Line numbers also turn their check mark on and off.
void HandleChoice()
{
    if (ui.PointerState.clicked.id == ResetButton.id) text.setText(ChoiceLabel, "Nothing chosen");
    if (menu.MenuState.value == 0) return;
    text.setText(ChoiceLabel, "Chosen: ");
    menu.addLabel(*at<text.Text>(ChoiceLabel), menu.MenuState.chosen);
    if (menu.MenuState.value != WordWrap && menu.MenuState.value != LineNumbers) return;
    if (has<menu.Checked>(menu.MenuState.chosen)) cmd.Remove(menu.MenuState.chosen, menu.Checked); else cmd.Add(menu.MenuState.chosen, menu.Checked);
}
