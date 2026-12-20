module ui.menu;
using engine.input;
using engine.text as text;
using ui.theme;
using ui.ui2d as ui;

// Menus: menu bars, dropdowns, context menus and submenus.
//
//     const uint New = 1, Open = 2;
//     singleton Bar : menu.MenuBar { }
//     void BuildMenus()
//     {
//         Entity file = menu.addMenu(bar, "File");
//         menu.addItem(file, New, "New", "Ctrl+N");
//         menu.addItem(file, Open, "Open…", "Ctrl+O");
//     }
//     void HandleMenus() { if (menu.MenuState.value == New) … }
//     void Frame() { ui.HandleInput(); menu.HandleInput(); HandleMenus(); ui.Layout(); }
//
// A Menu is a popup that belongs to its parent widget. Under a control, it opens below it when the control is pressed. Under
// another menu's item, it is a submenu. A ContextMenu opens at the pointer when its parent, or anything in it, is pressed
// with the right button. The pointer and the keys (arrows, Enter, Escape) share one highlighted item per open menu.

/// An item of a menu. `value` is the app's own number for it. Its Text holds the label and, after `labelLength` characters,
/// ShortcutSpaces spaces and the shortcut. addItem fills it in.
public component MenuItem { uint value; uint labelLength; }
/// The value chosen from a Dropdown's menu.
public component Choice { uint value; }
/// The item can't be highlighted or chosen.
public tag Disabled;
/// The item has a check mark.
public tag Checked;

public prefab Menu : ui.PopupColumn { ui.CustomDraw; }
public prefab ContextMenu : Menu { }
/// A row of controls with menus. While one of the menus is open, hovering another control or the Left and Right keys open its.
public prefab MenuBar : ui.Row { ui.Stack(ui.Horizontal, 2); }
/// A button that shows the item last chosen from its menu, which has a check mark there.
public prefab Dropdown : ui.Button { Choice; ui.CustomDraw; ui.Box(float2(120, 24), 8); text.Text(size: 14); }
public prefab Item : ui.Widget { MenuItem; ui.Control; ui.CustomDraw; ui.Box(float2(0, 24), 24); }
public prefab Separator : ui.Widget { ui.CustomDraw; ui.Box(float2(0, 9)); }

/// An item was chosen. `menu` is the outermost menu it was chosen from; its parent is the control or area it belongs to.
public event Chosen { Entity item; Entity menu; uint value; }

/// The open menus. The first three fields have the same information as this frame's Chosen event, for a system that runs once.
public singleton MenuState {
    Entity chosen;          // the item chosen this frame, or ENTITY_NONE
    Entity menu;            // the outermost menu it was chosen from
    uint value;             // its value; 0 in frames without a choice
    Entity target;          // the widget that was under the pointer when a context menu last opened
    Entity highlighted[8];  // the highlighted item in each popup of ui.PopupState.opened
    Entity hovered;         // the control the pointer last moved onto, until a key is used
    float hoverTime;        // seconds since then
    uint canChoose;         // the left button went down on an item or on a control with a menu, and is still held
}

const uint ShortcutSpaces = 8;
/// Seconds the pointer has to stay on an item to close another item's submenu, so that it can cross items on its way there.
const float SubmenuDelay = 0.2;

/// Adds an item to a menu.
public Entity addItem(Entity menu, uint value, Characters label)
{
    text.Text t = text.makeText(label, 14);
    Entity item = cmd.Spawn(Item, MenuItem(value, t.count), t);
    cmd.AddChild(menu, item);
    return item;
}

/// Adds an item with a shortcut at its right. The shortcut is only shown; the app handles its keys.
public Entity addItem(Entity menu, uint value, Characters label, Characters shortcut)
{
    text.Text t = text.makeText(label, 14);
    uint length = t.count;
    for (uint i = 0; i < ShortcutSpaces; i++) text.textAddChar(t, 32);
    text.textAdd(t, shortcut);
    Entity item = cmd.Spawn(Item, MenuItem(value, length), t);
    cmd.AddChild(menu, item);
    return item;
}

public void addSeparator(Entity menu)
{
    Entity line = cmd.Spawn(Separator);
    cmd.AddChild(menu, line);
}

/// Adds a menu to a control and returns it.
public Entity addMenu(Entity control)
{
    Entity menu = cmd.Spawn(Menu);
    cmd.AddChild(control, menu);
    return menu;
}

/// Adds a button with a menu to a menu bar and returns the menu.
public Entity addMenu(Entity bar, Characters label)
{
    Entity button = cmd.Spawn(ui.Button, text.makeText(label, 14), ui.Style(ThemeClear, ThemeText, 4));
    cmd.AddChild(bar, button);
    return addMenu(button);
}

/// Adds an item with a submenu and returns the submenu.
public Entity addSubmenu(Entity menu, Characters label) { return addMenu(addItem(menu, 0, label)); }

/// Adds a context menu to a widget and returns it.
public Entity addContextMenu(Entity widget)
{
    Entity menu = cmd.Spawn(ContextMenu);
    cmd.AddChild(widget, menu);
    return menu;
}

/// Sets a Dropdown to the item of its menu with this value. The items have to exist, so call it in a later system than addItem.
public void setChoice(Entity dropdown, uint value)
{
    Entity item = itemWithValue(menuOf(dropdown, false), value);
    if (!has<MenuItem>(item)) return;
    text.Text t = get<text.Text>(dropdown);
    text.textClear(t);
    addLabel(t, item);
    *at<text.Text>(dropdown) = t;
    at<Choice>(dropdown)->value = value;
}

/// Appends an item's label, without its shortcut, to a text.
public void addLabel(inout text.Text t, Entity item)
{
    text.Text from = get<text.Text>(item);
    for (uint i = 0; i < get<MenuItem>(item).labelLength && t.count < text.MaxTextChars; i++, t.count++)
        t.chars[t.count >> 4][(t.count >> 2) & 3] |= ((from.chars[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF) << ((t.count & 3) * 8);
}

/// Opens a ContextMenu at a point. The right button does this by itself for a menu made with addContextMenu. Use it for a menu
/// that several widgets share, which has no parent.
public void openContextMenu(Entity menu, Entity target, float2 point)
{
    ui.openPopup(menu, point);
    MenuState.highlighted[ui.PopupState.count - 1] = ENTITY_NONE;
    MenuState.hovered = ENTITY_NONE;
    MenuState.target = target;
}

/// Opens, moves through and closes menus, and emits Chosen events. Call it after ui.HandleInput.
public void HandleInput() { UpdateMenus(); }

void UpdateMenus()
{
    MenuState.chosen = ENTITY_NONE;
    MenuState.menu = ENTITY_NONE;
    MenuState.value = 0;
    Entity hovered = ui.PointerState.hovered;
    openPressedMenu();

    if ((any(Pointer.moved != 0) || Pointer.pressed != 0) && hovered.id != MenuState.hovered.id) {
        MenuState.hovered = hovered;
        MenuState.hoverTime = 0;
    }
    MenuState.hoverTime += dt;
    // Escape closed a menu. Forget the item under the pointer, or its submenu would open again.
    if (keyPressed(KeyEscape)) MenuState.hovered = ENTITY_NONE;
    followPointer();

    if ((Pointer.released & 1) != 0) {
        if (MenuState.canChoose != 0 && !has<Menu>(menuOf(hovered, false))) choose(hovered);
        MenuState.canChoose = 0;
    }
    handleMenuKeys();
}

/// Opens the menu of a control when the left button goes down on it, or when it is clicked without that, by a key. Opens a
/// context menu when the right button goes down.
void openPressedMenu()
{
    bool pressed = (Pointer.pressed & 1) != 0;
    Entity control = pressed ? ui.PointerState.active : ui.PointerState.clicked, menu = menuOf(control, false);
    if (has<Menu>(menu) && !has<MenuItem>(control) && !isOpen(menu)) openMenu(menu, ui.Below, !pressed);
    if (pressed) MenuState.canChoose = has<MenuItem>(ui.PointerState.hovered) || has<Menu>(menu) ? 1 : 0;
    if ((Pointer.pressed & 2) == 0) return;
    for (Entity e = ui.PointerState.pressed; has<ui.Box>(e) && !has<ui.Popup>(e); e = parentOf(e)) {
        menu = menuOf(e, true);
        if (!has<Menu>(menu)) continue;
        openContextMenu(menu, ui.PointerState.pressed, Pointer.position);
        return;
    }
}

/// Highlights the item the pointer moved onto and opens its submenu, or the menu of a menu bar's control.
void followPointer()
{
    Entity e = MenuState.hovered;
    if (ui.PopupState.count == 0) return;
    if (has<MenuItem>(e)) {
        uint level = ui.popupLevel(e);
        if (level == 0) return;
        for (uint k = 1; k < level; k++) MenuState.highlighted[k - 1] = parentOf(ui.PopupState.opened[k]);
        MenuState.highlighted[level - 1] = isSelectable(e) ? e : ENTITY_NONE;
        Entity submenu = menuOf(e, false);
        if (isOpen(submenu) || (ui.PopupState.count > level && MenuState.hoverTime < SubmenuDelay)) return;
        ui.closePopups(level);
        if (isSelectable(e) && has<Menu>(submenu)) openMenu(submenu, ui.RightOf, false);
    } else if (has<MenuBar>(parentOf(e)) && parentOf(e).id == parentOf(parentOf(ui.PopupState.opened[0])).id) {
        Entity menu = menuOf(e, false);
        if (has<Menu>(menu) && !isOpen(menu)) openMenu(menu, ui.Below, false);
    }
}

/// The keys go to the top menu, unless it opened or another closed this frame.
void handleMenuKeys()
{
    uint level = ui.PopupState.count;
    Entity menu = ui.PopupState.top;
    if (level == 0 || ui.PopupState.opened[level - 1].id != menu.id || !has<Menu>(menu)) return;
    bool down = keyTyped(KeyDown), up = keyTyped(KeyUp), left = keyTyped(KeyLeft);
    bool right = keyTyped(KeyRight), enter = keyPressed(KeyReturn);
    if (!down && !up && !left && !right && !enter) return;
    MenuState.hovered = ENTITY_NONE;
    Entity item = MenuState.highlighted[level - 1], submenu = menuOf(item, false);
    if (down || up) MenuState.highlighted[level - 1] = nextItem(menu, item, down ? 1 : -1);
    else if (!left && has<Menu>(submenu)) openMenu(submenu, ui.RightOf, true);
    else if (enter) choose(item);
    else if (left && has<MenuItem>(parentOf(menu))) ui.closePopups(level - 1);
    else openNextInBar(left ? -1 : 1);
}

/// Opens the next menu of the menu bar that the open menus belong to.
void openNextInBar(int step)
{
    Entity control = parentOf(ui.PopupState.opened[0]), bar = parentOf(control);
    if (!has<MenuBar>(bar)) return;
    int n = int(childCount(bar)), at = 0;
    for (int i = 0; i < n; i++) if (childAt(bar, uint(i)).id == control.id) at = i;
    for (int i = 0; i < n; i++) {
        at = (at + step + n) % n;
        Entity menu = menuOf(childAt(bar, uint(at)), false);
        if (!has<Menu>(menu)) continue;
        openMenu(menu, ui.Below, true);
        return;
    }
}

/// Opens a menu. Highlights a dropdown's chosen item, or else, for the keys, the first item.
void openMenu(Entity menu, uint side, bool byKey)
{
    ui.openPopup(menu, side);
    Entity owner = parentOf(menu), item = ENTITY_NONE;
    if (has<Choice>(owner)) item = itemWithValue(menu, get<Choice>(owner).value);
    else if (byKey) item = nextItem(menu, ENTITY_NONE, 1);
    MenuState.highlighted[ui.PopupState.count - 1] = item;
}

/// Chooses an item and closes its menus. Does nothing for anything else.
void choose(Entity item)
{
    uint level = ui.popupLevel(item);
    if (level == 0 || !isSelectable(item)) return;
    while (level > 1 && has<MenuItem>(parentOf(ui.PopupState.opened[level - 1]))) level--;
    MenuState.chosen = item;
    MenuState.menu = ui.PopupState.opened[level - 1];
    MenuState.value = get<MenuItem>(item).value;
    cmd.Emit(Chosen(item, MenuState.menu, MenuState.value));
    if (has<Choice>(parentOf(MenuState.menu))) setChoice(parentOf(MenuState.menu), MenuState.value);
    ui.closePopups(level - 1);
}

bool isOpen(Entity menu)
{
    for (uint k = 0; k < ui.PopupState.count; k++) if (ui.PopupState.opened[k].id == menu.id) return true;
    return false;
}

bool isSelectable(Entity e) { return has<MenuItem>(e) && !has<Disabled>(e) && !has<ui.Hidden>(e); }

/// The menu or context menu that belongs to a widget, or ENTITY_NONE.
Entity menuOf(Entity e, bool context)
{
    for (uint i = 0; i < childCount(e); i++) {
        Entity child = childAt(e, i);
        if (has<Menu>(child) && has<ContextMenu>(child) == context) return child;
    }
    return ENTITY_NONE;
}

Entity itemWithValue(Entity menu, uint value)
{
    for (uint i = 0; i < childCount(menu); i++) {
        Entity item = childAt(menu, i);
        if (has<MenuItem>(item) && get<MenuItem>(item).value == value) return item;
    }
    return ENTITY_NONE;
}

/// The next item after `from` that can be highlighted, from the first one if `from` isn't in the menu. `step` is 1 or -1.
Entity nextItem(Entity menu, Entity from, int step)
{
    int n = int(childCount(menu)), at = step > 0 ? -1 : n;
    for (int i = 0; i < n; i++) if (childAt(menu, uint(i)).id == from.id) at = i;
    for (int i = 0; i < n; i++) {
        at = (at + step + n) % n;
        if (isSelectable(childAt(menu, uint(at)))) return childAt(menu, uint(at));
    }
    return from;
}

/// Coverage of a line with two segments, 1.5 pixels wide.
float strokeCoverage(float2 p, float2 a, float2 b, float2 c)
{
    float2 ab = b - a, bc = c - b;
    float first = length(p - a - ab * saturate(dot(p - a, ab) / dot(ab, ab)));
    float second = length(p - b - bc * saturate(dot(p - b, bc) / dot(bc, bc)));
    return saturate(1.25 - min(first, second));
}

/// `top` drawn over `under`, both with straight alpha.
float4 drawOver(float4 top, float4 under)
{
    float a = top.a + under.a * (1 - top.a);
    return float4((top.rgb * top.a + under.rgb * under.a * (1 - top.a)) / max(a, 1e-4), a);
}

/// The menu's background with a one-pixel edge.
colour MenuLook(in ui.Box b, in ui.Style s, Menu, Pixel px)
{
    float4 edge = Theme.colours[ThemeEdge], inside = float4(b.background);
    edge.a *= ui.boxCoverage(px.local, b.rect.zw, s.cornerRadius);
    inside.a *= ui.boxCoverage(px.local, b.rect.zw - 2, s.cornerRadius - 1);
    return drawOver(inside, edge);
}

colour SeparatorLook(Separator, Pixel px)
{
    float4 line = Theme.colours[ThemeEdge];
    line.a *= saturate(1 - abs(px.local.y));
    return line;
}

/// The highlight, the check mark at the left, the label, the shortcut, and the arrow of a submenu at the right.
colour ItemLook(Entity e, in ui.Box b, in MenuItem item, Pixel px)
{
    float4 background = float4(0, 0, 0, 0);
    for (uint k = 0; k < ui.PopupState.count; k++) if (MenuState.highlighted[k].id == e.id) background = Theme.colours[ThemeSelectedRow];
    background.a *= ui.boxCoverage(px.local, b.rect.zw, 4);

    float x = 0.5 * b.rect.z + px.local.x, right = b.rect.z - b.padding, coverage = 0;
    uint textColour = has<Disabled>(e) ? ThemeTextMuted : ThemeText;
    if (x < b.padding) {
        Entity owner = parentOf(parentOf(e));
        bool isChecked = has<Checked>(e) || (has<Choice>(owner) && get<Choice>(owner).value == item.value);
        if (isChecked) coverage = strokeCoverage(float2(x - 0.5 * b.padding, px.local.y), float2(-4, 0), float2(-1, 3), float2(4, -3));
    } else if (x >= right) {
        if (childCount(e) != 0) coverage = strokeCoverage(float2(x - right - 0.5 * b.padding, px.local.y), float2(-2, -4), float2(2, 0), float2(-2, 4));
    } else {
        // Label and shortcut are one line of text. The label is drawn from the left, the shortcut to the right edge.
        text.Text* t = at<text.Text>(e);
        float left = b.padding, middle = right;
        if (item.labelLength < t.count) middle = 0.5 * (text.textGapAt(t, item.labelLength) + text.textGapAt(t, item.labelLength + ShortcutSpaces));
        bool onLabel = x - left < middle;
        if (!onLabel) { left = max(right - t.width, left); textColour = ThemeTextMuted; }
        if (onLabel || x - left >= middle) coverage = text.textCoverage(t, float4(b.rect.x + left, b.rect.y, t.width, b.rect.w), b.rect.xy + 0.5 * b.rect.zw + px.local);
    }
    float4 ink = Theme.colours[textColour];
    ink.a *= coverage;
    return drawOver(ink, background);
}

/// The button, the chosen item's label and an arrow.
colour DropdownLook(Entity e, in ui.Box b, in ui.Style s, Dropdown, Pixel px)
{
    float4 background = float4(b.background), ink = Theme.colours[ThemeText];
    background.a *= ui.boxCoverage(px.local, b.rect.zw, s.cornerRadius);
    float x = 0.5 * b.rect.z + px.local.x;
    if (x > b.rect.z - 24) ink.a *= strokeCoverage(float2(x - b.rect.z + 14, px.local.y), float2(-4, -2), float2(0, 2), float2(4, -2));
    else ink.a *= text.textCoverage(at<text.Text>(e), float4(b.rect.x + b.padding, b.rect.y, 0, b.rect.w), b.rect.xy + 0.5 * b.rect.zw + px.local);
    return drawOver(ink, background);
}
