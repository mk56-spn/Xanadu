module ui.field_menu;
using engine.input;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.field as fields;

// The right-click menu of every text field and number field: Cut, Copy, Paste and Select all. A world gets it by calling
// HandleInput between menu.HandleInput and fields.HandleInput:
//
//     void Frame() { ui.HandleInput(); menu.HandleInput(); fieldMenu.HandleInput(); fields.HandleInput(); …; ui.Layout(); }

singleton FieldMenu : menu.ContextMenu { }

/// The items' values are this plus the field command, so that they don't equal one of the app's own.
const uint FirstValue = 0x40000000;

void Start() { BuildFieldMenu(); }

/// Opens the menu, and passes the chosen command to the focused field.
public void HandleInput() { UpdateFieldMenu(); }

void BuildFieldMenu()
{
    menu.addItem(FieldMenu, FirstValue + fields.CutCommand, "Cut", "Ctrl+X");
    menu.addItem(FieldMenu, FirstValue + fields.CopyCommand, "Copy", "Ctrl+C");
    menu.addItem(FieldMenu, FirstValue + fields.PasteCommand, "Paste", "Ctrl+V");
    menu.addSeparator(FieldMenu);
    menu.addItem(FieldMenu, FirstValue + fields.SelectAllCommand, "Select all", "Ctrl+A");
}

void UpdateFieldMenu()
{
    if (menu.MenuState.value > FirstValue && menu.MenuState.value <= FirstValue + fields.SelectAllCommand) fields.FieldState.command = menu.MenuState.value - FirstValue;
    Entity field = has<fields.FieldSettings>(ui.PointerState.pressed) ? ui.PointerState.pressed : parentOf(ui.PointerState.pressed);   // or its placeholder
    if ((Pointer.pressed & 2) == 0 || !has<fields.FieldSettings>(field)) return;
    if (ui.Focus.widget.id != field.id) ui.setFocus(field);
    menu.openContextMenu(FieldMenu, field, Pointer.position);
}
