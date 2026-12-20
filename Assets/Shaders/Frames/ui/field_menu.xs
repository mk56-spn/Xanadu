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

void BuildFieldMenu(FieldMenu items)
{
    menu.addItem(items, FirstValue + fields.CutCommand, "Cut", "Ctrl+X");
    menu.addItem(items, FirstValue + fields.CopyCommand, "Copy", "Ctrl+C");
    menu.addItem(items, FirstValue + fields.PasteCommand, "Paste", "Ctrl+V");
    menu.addSeparator(items);
    menu.addItem(items, FirstValue + fields.SelectAllCommand, "Select all", "Ctrl+A");
}

void UpdateFieldMenu(Pointer p, ui.PointerState pointer, ui.PopupState popups, ui.Focus focus, menu.MenuState menus, fields.FieldState edit, FieldMenu items)
{
    if (menus.value > FirstValue && menus.value <= FirstValue + fields.SelectAllCommand) edit.command = menus.value - FirstValue;
    Entity field = has<fields.FieldSettings>(pointer.pressed) ? pointer.pressed : parentOf(pointer.pressed);   // or its placeholder
    if ((p.pressed & 2) == 0 || !has<fields.FieldSettings>(field)) return;
    if (focus.widget.id != field.id) ui.setFocus(focus, field);
    menu.openContextMenu(popups, menus, items, field, p.position);
}
