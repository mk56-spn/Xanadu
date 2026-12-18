module ui.ui2d_menu;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.rich.rich;

// Dropdown menus on ui2d. A menu is an entity tree the app builds: a root UiNode (UiMenuRoot) holding a button
// (UiMenuButton), its popup list (UiMenuList, level 0) of item nodes (UiMenuItem), and under a parent item its submenu
// list (UiMenuList, level 1) of items (level 1), as deep as UiMenuDepth. Every menu node links its root with
// UiMenuOwner; labels are RichText+UiNode nodes with UiMenuLabel(full) so hiding a list hides its text too.
// Pressing the button opens/closes the menu; clicking an item with a submenu opens it, a leaf item raises MenuChosen
// and closes the menu; an outside press closes it. The keyboard moves the highlight (Up/Down), opens a submenu
// (Right/Enter), steps back (Left) and closes (Escape). Hovering an item highlights it and opens its submenu. A press
// on no node at all closes it too. Its fills come from the theme (ui.ui2d_theme).

public const uint UiMenuDepth = 4u;

/// The menu's root node (a UiNode the app placed).
public tag UiMenuRoot;
/// The button node opening and closing the menu.
public tag UiMenuButton;
/// A menu item: the value MenuChosen reports, and its list's level (0 top list, 1 submenu, ...).
public component UiMenuItem {
    uint value;
    uint level;
}
/// A popup list node: its level, and whether it is showing this frame.
public component UiMenuList {
    uint level;
    uint shown;
}
/// Every node of a menu links the menu's root with this.
public link component UiMenuOwner { Entity target; }
/// A menu RichText label's full markup byte count when shown.
public component UiMenuLabel { uint full; }

/// An item was chosen: the menu root it belongs to and the item node chosen.
public event MenuChosen { Entity menu; Entity item; uint value; }

// ── What a menu holds between frames ────────────────────────────────────────
// Kept in a pool so the public open/close helpers (which are plain functions) can drive it as the pointer does.
// Slots: 0 hasOpen, 1 depth, 2 open menu root id, 3..6 the active list ids, 7..10 the highlighted item ids.
const uint MenuStHasOpen = 0u;
const uint MenuStDepth = 1u;
const uint MenuStOpen = 2u;
const uint MenuStListAt = 3u;
const uint MenuStItemAt = 7u;
pool Buffer uiMenuState[1] { type: uint, rows: 16 };

/// Opens `menu` (a UiMenuRoot) on its popup `list` with `highlight` selected. `menu`, `list` and `highlight` are
/// the entities the app built; an item's submenu opens with ui2dMenuOpenSub.
public void ui2dMenuOpen(Entity menu, Entity list, Entity highlight)
{
    uiMenuState[MenuStHasOpen] = 1u;
    uiMenuState[MenuStDepth] = 1u;
    uiMenuState[MenuStOpen] = menu.id;
    uiMenuState[MenuStListAt] = list.id;
    uiMenuState[MenuStItemAt] = highlight.id;
    for (uint k = 1u; k < UiMenuDepth; k++) {
        uiMenuState[MenuStListAt + k] = 0xFFFFFFFFu;
        uiMenuState[MenuStItemAt + k] = 0xFFFFFFFFu;
    }
}
/// Opens `submenu` (a UiMenuList) under the deepest shown item, highlighting `item` in it.
public void ui2dMenuOpenSub(Entity submenu, Entity item)
{
    uint depth = uiMenuState[MenuStDepth];
    if (depth == 0u || depth >= UiMenuDepth) return;
    uiMenuState[MenuStListAt + depth] = submenu.id;
    uiMenuState[MenuStItemAt + depth] = item.id;
    uiMenuState[MenuStDepth] = depth + 1u;
}
/// Closes whatever menu is open.
public void ui2dMenuClose()
{
    uiMenuState[MenuStHasOpen] = 0u;
    uiMenuState[MenuStDepth] = 0u;
}
/// Whether a menu is open: while one is, the pointer is the menu's (a host can keep it from what lies under).
public bool ui2dMenuIsOpen()
{
    return uiMenuState[MenuStHasOpen] != 0u;
}

// ── Reading the entity tree ─────────────────────────────────────────────────
Entity uiMenuNone() { Entity n = { 0xFFFFFFFFu, 0u }; return n; }

Entity uiMenuFirstItem(Entity list)
{
    if (list.id == 0xFFFFFFFFu) return uiMenuNone();
    uint n = childCount(list);
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(list, i);
        if (c.id != 0xFFFFFFFFu && has<UiMenuItem>(c)) return c;
    }
    return uiMenuNone();
}

Entity uiMenuSubList(Entity item)
{
    uint n = childCount(item);
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(item, i);
        if (c.id != 0xFFFFFFFFu && has<UiMenuList>(c)) return c;
    }
    return uiMenuNone();
}

Entity uiMenuTopList(Entity root)
{
    uint n = childCount(root);
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(root, i);
        if (c.id != 0xFFFFFFFFu && has<UiMenuList>(c) && get<UiMenuList>(c).level == 0u) return c;
    }
    return uiMenuNone();
}

// ── Opening, closing and choosing ───────────────────────────────────────────
system ui2d_menu_press each event p of UiPress
{
    if (uiMenuState[MenuStHasOpen] == 0u) return;
    uint open = uiMenuState[MenuStOpen];
    bool inside = has<UiMenuOwner>(p.target) && get<UiMenuOwner>(p.target).target.id == open;
    if (!inside) ui2dMenuClose();
}

// A press that hit no node of any tree (empty space, or outside the world's target) closes the menu too.
system ui2d_menu_miss
    after ui2d_widget_apply, input_ingest
    once
{
    if (uiMenuState[MenuStHasOpen] == 0u) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u) || get<Pointer>(input - 1u).pressed == 0u) return;
    for (uint o = 0u; o < UiMostTrees; o++)
        if (ui2d_widget_state.hasWin[o] != 0u) return;
    ui2dMenuClose();
}

system ui2d_menu_click
    after ui2d_menu_press, ui2d_menu_miss
    each event c of UiClick
{
    if ((c.button & 1u) == 0u) return;
    Entity t = c.target;
    if (!has<UiMenuOwner>(t)) return;
    Entity root = get<UiMenuOwner>(t).target;
    if (has<UiMenuButton>(t)) {
        bool open = uiMenuState[MenuStHasOpen] != 0u && uiMenuState[MenuStOpen] == root.id;
        if (open) {
            ui2dMenuClose();
        } else {
            Entity list = uiMenuTopList(root);
            if (list.id == 0xFFFFFFFFu) return;
            ui2dMenuOpen(root, list, uiMenuFirstItem(list));
        }
        return;
    }
    if (!has<UiMenuItem>(t)) return;
    if (uiMenuState[MenuStHasOpen] == 0u || uiMenuState[MenuStOpen] != root.id) return;
    UiMenuItem m = get<UiMenuItem>(t);
    uint level = m.level;
    if (level >= UiMenuDepth) return;
    uiMenuState[MenuStItemAt + level] = t.id;
    uiMenuState[MenuStListAt + level] = parentOf(t).id;
    Entity sub = uiMenuSubList(t);
    if (sub.id != 0xFFFFFFFFu && level + 1u < UiMenuDepth) {
        Entity first = uiMenuFirstItem(sub);
        if (first.id != 0xFFFFFFFFu) {
            uiMenuState[MenuStListAt + level + 1u] = sub.id;
            uiMenuState[MenuStItemAt + level + 1u] = first.id;
            uiMenuState[MenuStDepth] = level + 2u;
        } else {
            uiMenuState[MenuStDepth] = level + 1u;
        }
    } else {
        emit MenuChosen(menu: root, item: t, value: m.value);
        ui2dMenuClose();
    }
}

// Pointer hovering an item (when it moves): highlight it and open its submenu.
system ui2d_menu_hover
    after ui2d_menu_click, ui2d_settle
    each entity e (in UiMenuItem m, in UiMenuOwner o)
{
    if (!has<UiHovered>(e)) return;
    if (uiMenuState[MenuStHasOpen] == 0u || uiMenuState[MenuStOpen] != o.target.id) return;
    uint level = m.level;
    if (level >= UiMenuDepth) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer ptr = get<Pointer>(input - 1u);
    if (ptr.moved.x == 0.0 && ptr.moved.y == 0.0 && ptr.pressed == 0u) return;
    uiMenuState[MenuStItemAt + level] = e.id;
    uiMenuState[MenuStListAt + level] = parentOf(e).id;
    uiMenuState[MenuStDepth] = level + 1u;
    Entity sub = uiMenuSubList(e);
    if (sub.id != 0xFFFFFFFFu && level + 1u < UiMenuDepth) {
        Entity first = uiMenuFirstItem(sub);
        if (first.id != 0xFFFFFFFFu) {
            uiMenuState[MenuStListAt + level + 1u] = sub.id;
            uiMenuState[MenuStItemAt + level + 1u] = first.id;
            uiMenuState[MenuStDepth] = level + 2u;
        }
    }
}

// Keyboard: Up/Down move the highlight at the deepest open level, Right/Enter open a submenu or choose, Left steps
// back, Escape closes.
system ui2d_menu_keys
    after ui2d_menu_hover, input_ingest
    once
{
    if (uiMenuState[MenuStHasOpen] == 0u) return;
    uint depth = uiMenuState[MenuStDepth];
    if (depth == 0u) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<KeyBits>(input - 1u)) return;
    KeyBits k = get<KeyBits>(input - 1u);
    if (keyPressed(k, KeyEscape)) {
        ui2dMenuClose();
        return;
    }
    if (depth > 1u && keyPressed(k, KeyLeft)) {
        uiMenuState[MenuStDepth] = depth - 1u;
        return;
    }
    Entity cur = entityOf(uiMenuState[MenuStItemAt + depth - 1u]);
    if (cur.id == 0xFFFFFFFFu) return;
    if (keyPressed(k, KeyDown) || keyPressed(k, KeyUp)) {
        Entity list = entityOf(uiMenuState[MenuStListAt + depth - 1u]);
        if (list.id == 0xFFFFFFFFu) return;
        uint n = childCount(list);
        uint count = 0u, at = 0u;
        for (uint i = 0u; i < n; i++) {
            Entity c = childAt(list, i);
            if (c.id != 0xFFFFFFFFu && has<UiMenuItem>(c)) {
                if (c.id == cur.id) at = count;
                count++;
            }
        }
        if (count == 0u) return;
        uint next = keyPressed(k, KeyDown) ? (at + 1u) % count : (at + count - 1u) % count;
        uint seen = 0u;
        for (uint i = 0u; i < n; i++) {
            Entity c = childAt(list, i);
            if (c.id != 0xFFFFFFFFu && has<UiMenuItem>(c)) {
                if (seen == next) { uiMenuState[MenuStItemAt + depth - 1u] = c.id; break; }
                seen++;
            }
        }
        return;
    }
    if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter) || keyPressed(k, KeyRight)) {
        Entity sub = uiMenuSubList(cur);
        if (sub.id != 0xFFFFFFFFu && depth < UiMenuDepth) {
            Entity first = uiMenuFirstItem(sub);
            if (first.id != 0xFFFFFFFFu) {
                uiMenuState[MenuStListAt + depth] = sub.id;
                uiMenuState[MenuStItemAt + depth] = first.id;
                uiMenuState[MenuStDepth] = depth + 1u;
            }
        } else if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter)) {
            Entity rootE = entityOf(uiMenuState[MenuStOpen]);
            uint chosenValue = 0u;
            if (has<UiMenuItem>(cur)) chosenValue = get<UiMenuItem>(cur).value;
            emit MenuChosen(menu: rootE, item: cur, value: chosenValue);
            ui2dMenuClose();
        }
    }
}

// ── Showing and painting ────────────────────────────────────────────────────
public system ui2d_menu_lists
    after ui2d_menu_keys
    each entity e (inout UiMenuList m, in UiMenuOwner o)
{
    bool shown = false;
    if (uiMenuState[MenuStHasOpen] != 0u && o.target.id == uiMenuState[MenuStOpen]) {
        uint level = m.level;
        if (level == 0u) shown = true;
        else if (uiMenuState[MenuStDepth] > level) {
            Entity parent = parentOf(e);
            shown = parent.id != 0xFFFFFFFFu && uiMenuState[MenuStItemAt + level - 1u] == parent.id;
        }
    }
    m.shown = shown ? 1u : 0u;
}

system ui2d_menu_visibility
    after ui2d_menu_lists
    each entity e (inout UiNode n) with UiMenuOwner
{
    bool hidden = has<UiMenuList>(e) && get<UiMenuList>(e).shown == 0u;
    Entity p = parentOf(e);
    for (uint d = 0u; d < 8u && !hidden && p.id != 0xFFFFFFFFu; d++) {
        if (has<UiMenuList>(p) && get<UiMenuList>(p).shown == 0u) hidden = true;
        p = parentOf(p);
    }
    if (hidden) n.flags = n.flags | UiFlagHidden;
    else n.flags = n.flags & ~UiFlagHidden;
    if (has<RichText>(e) && has<UiMenuLabel>(e)) {
        uint want = hidden ? 0u : get<UiMenuLabel>(e).full;
        if (get<RichText>(e).count != want) at<RichText>(e)->count = want;
    }
}

system ui2d_menu_lists_skin
    after ui2d_menu_visibility, ui2d_theme_take
    each entity e (inout UiFill f, in UiMenuList m)
{
    f.colour = uiColour(m.level == 0u ? UiThemeSurface : UiThemeInset);
}

system ui2d_menu_items_skin
    after ui2d_menu_visibility, ui2d_theme_take
    each entity e (inout UiFill f, in UiMenuItem m, in UiMenuOwner o)
{
    bool lit = false;
    if (uiMenuState[MenuStHasOpen] != 0u && o.target.id == uiMenuState[MenuStOpen]) {
        uint depth = uiMenuState[MenuStDepth];
        for (uint k = 0u; k < depth && k < UiMenuDepth; k++)
            if (uiMenuState[MenuStItemAt + k] == e.id) lit = true;
    }
    if (lit) f.colour = uiColour(UiThemeLit);
    else if (has<UiHovered>(e)) f.colour = uiColour(UiThemeHover);
    else f.colour = uiColour(UiThemeButton);
}

system ui2d_menu_button_skin
    after ui2d_menu_visibility, ui2d_theme_take
    each entity e (inout UiFill f) with UiMenuButton
{
    bool open = false;
    if (has<UiMenuOwner>(e) && uiMenuState[MenuStHasOpen] != 0u)
        open = uiMenuState[MenuStOpen] == get<UiMenuOwner>(e).target.id;
    if (has<UiPressed>(e)) f.colour = uiColour(UiThemePressed);
    else if (open) f.colour = uiColour(UiThemePrimary);
    else if (has<UiHovered>(e)) f.colour = uiColour(UiThemeHover);
    else f.colour = uiColour(UiThemeButton);
}
