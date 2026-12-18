module ui.ui2d_menu;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use engine.input;
use engine.rich.rich;

// Dropdown menus on ui2d. A menu is an entity tree the app builds: a root UiNode (UiMenuRoot) holding a button
// (UiMenuButton), its popup list (UiMenuList, level 0) of item nodes (UiMenuItem), and under a parent item its submenu
// list (UiMenuList, level 1) of items (level 1), as deep as UiMenuDepth. Every menu node links its root with
// UiMenuOwner; labels are RichText+UiNode nodes with UiMenuLabel(full) so hiding a list hides its text too.
// Pressing the button opens/closes the menu; clicking an item with a submenu opens it, a leaf item raises MenuChosen
// and closes the menu; an outside press closes it. The keyboard moves the highlight (Up/Down), opens a submenu
// (Right/Enter), steps back (Left) and closes (Escape). Hovering an item highlights it and opens its submenu.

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
system ui2d_menu_state once
{
    list uint hasOpen[1];
    list Entity openMenu[1];
    list Entity activeList[UiMenuDepth];   // the list open at each level
    list Entity highlight[UiMenuDepth];    // the highlighted item at each level
    list uint depth[1];                    // open levels: 0 closed, 1 top list, 2 with a submenu, ...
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
    if (ui2d_menu_state.hasOpen[0] == 0u) return;
    Entity open = ui2d_menu_state.openMenu[0];
    bool inside = has<UiMenuOwner>(p.target) && get<UiMenuOwner>(p.target).target.id == open.id;
    if (!inside) {
        ui2d_menu_state.hasOpen[0] = 0u;
        ui2d_menu_state.depth[0] = 0u;
    }
}

system ui2d_menu_click
    after ui2d_menu_press
    each event c of UiClick
{
    if ((c.button & 1u) == 0u) return;
    Entity t = c.target;
    if (!has<UiMenuOwner>(t)) return;
    Entity root = get<UiMenuOwner>(t).target;
    if (has<UiMenuButton>(t)) {
        bool open = ui2d_menu_state.hasOpen[0] != 0u && ui2d_menu_state.openMenu[0].id == root.id;
        if (open) {
            ui2d_menu_state.hasOpen[0] = 0u;
            ui2d_menu_state.depth[0] = 0u;
        } else {
            Entity list = uiMenuTopList(root);
            if (list.id == 0xFFFFFFFFu) return;
            ui2d_menu_state.hasOpen[0] = 1u;
            ui2d_menu_state.openMenu[0] = root;
            ui2d_menu_state.depth[0] = 1u;
            ui2d_menu_state.activeList[0] = list;
            ui2d_menu_state.highlight[0] = uiMenuFirstItem(list);
            for (uint k = 1u; k < UiMenuDepth; k++) {
                ui2d_menu_state.activeList[k] = uiMenuNone();
                ui2d_menu_state.highlight[k] = uiMenuNone();
            }
        }
        return;
    }
    if (!has<UiMenuItem>(t)) return;
    if (ui2d_menu_state.hasOpen[0] == 0u || ui2d_menu_state.openMenu[0].id != root.id) return;
    UiMenuItem m = get<UiMenuItem>(t);
    uint level = m.level;
    if (level >= UiMenuDepth) return;
    ui2d_menu_state.highlight[level] = t;
    ui2d_menu_state.activeList[level] = parentOf(t);
    Entity sub = uiMenuSubList(t);
    if (sub.id != 0xFFFFFFFFu && level + 1u < UiMenuDepth) {
        Entity first = uiMenuFirstItem(sub);
        if (first.id != 0xFFFFFFFFu) {
            ui2d_menu_state.activeList[level + 1u] = sub;
            ui2d_menu_state.highlight[level + 1u] = first;
            ui2d_menu_state.depth[0] = level + 2u;
        } else {
            ui2d_menu_state.depth[0] = level + 1u;
        }
    } else {
        emit MenuChosen(menu: root, item: t, value: m.value);
        ui2d_menu_state.hasOpen[0] = 0u;
        ui2d_menu_state.depth[0] = 0u;
    }
}

// Pointer hovering an item (when it moves): highlight it and open its submenu.
system ui2d_menu_hover
    after ui2d_menu_click, ui2d_settle
    each entity e (in UiMenuItem m, in UiMenuOwner o)
{
    if (!has<UiHovered>(e)) return;
    if (ui2d_menu_state.hasOpen[0] == 0u || ui2d_menu_state.openMenu[0].id != o.target.id) return;
    uint level = m.level;
    if (level >= UiMenuDepth) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer ptr = get<Pointer>(input - 1u);
    if (ptr.moved.x == 0.0 && ptr.moved.y == 0.0 && ptr.pressed == 0u) return;
    ui2d_menu_state.highlight[level] = e;
    ui2d_menu_state.activeList[level] = parentOf(e);
    ui2d_menu_state.depth[0] = level + 1u;
    Entity sub = uiMenuSubList(e);
    if (sub.id != 0xFFFFFFFFu && level + 1u < UiMenuDepth) {
        Entity first = uiMenuFirstItem(sub);
        if (first.id != 0xFFFFFFFFu) {
            ui2d_menu_state.activeList[level + 1u] = sub;
            ui2d_menu_state.highlight[level + 1u] = first;
            ui2d_menu_state.depth[0] = level + 2u;
        }
    }
}

// Keyboard: Up/Down move the highlight at the deepest open level, Right/Enter open a submenu or choose, Left steps
// back, Escape closes.
system ui2d_menu_keys
    after ui2d_menu_hover, input_ingest
    once
{
    if (ui2d_menu_state.hasOpen[0] == 0u) return;
    uint depth = ui2d_menu_state.depth[0];
    if (depth == 0u) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<KeyBits>(input - 1u)) return;
    KeyBits k = get<KeyBits>(input - 1u);
    if (keyPressed(k, KeyEscape)) {
        ui2d_menu_state.hasOpen[0] = 0u;
        ui2d_menu_state.depth[0] = 0u;
        return;
    }
    if (depth > 1u && keyPressed(k, KeyLeft)) {
        ui2d_menu_state.depth[0] = depth - 1u;
        return;
    }
    Entity cur = ui2d_menu_state.highlight[depth - 1u];
    if (cur.id == 0xFFFFFFFFu) return;
    if (keyPressed(k, KeyDown) || keyPressed(k, KeyUp)) {
        Entity list = ui2d_menu_state.activeList[depth - 1u];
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
                if (seen == next) { ui2d_menu_state.highlight[depth - 1u] = c; break; }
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
                ui2d_menu_state.activeList[depth] = sub;
                ui2d_menu_state.highlight[depth] = first;
                ui2d_menu_state.depth[0] = depth + 1u;
            }
        } else if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter)) {
            Entity rootE = ui2d_menu_state.openMenu[0];
            uint chosenValue = 0u;
            if (has<UiMenuItem>(cur)) chosenValue = get<UiMenuItem>(cur).value;
            emit MenuChosen(menu: rootE, item: cur, value: chosenValue);
            ui2d_menu_state.hasOpen[0] = 0u;
            ui2d_menu_state.depth[0] = 0u;
        }
    }
}

// ── Showing and painting ────────────────────────────────────────────────────
system ui2d_menu_lists
    after ui2d_menu_keys
    each entity e (inout UiMenuList m, in UiMenuOwner o)
{
    bool shown = false;
    if (ui2d_menu_state.hasOpen[0] != 0u && o.target.id == ui2d_menu_state.openMenu[0].id) {
        uint level = m.level;
        if (level == 0u) shown = true;
        else if (ui2d_menu_state.depth[0] > level) {
            Entity parent = parentOf(e);
            shown = parent.id != 0xFFFFFFFFu && ui2d_menu_state.highlight[level - 1u].id == parent.id;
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

system ui2d_menu_items_skin
    after ui2d_menu_visibility
    each entity e (inout UiFill f, in UiMenuItem m, in UiMenuOwner o)
{
    bool lit = false;
    if (ui2d_menu_state.hasOpen[0] != 0u && o.target.id == ui2d_menu_state.openMenu[0].id) {
        uint depth = ui2d_menu_state.depth[0];
        for (uint k = 0u; k < depth && k < UiMenuDepth; k++)
            if (ui2d_menu_state.highlight[k].id == e.id) lit = true;
    }
    float4 base = m.level == 0u ? float4(0.13, 0.145, 0.20, 1.0) : float4(0.105, 0.115, 0.165, 1.0);
    if (lit) f.colour = float4(0.24, 0.38, 0.66, 1.0);
    else if (has<UiHovered>(e)) f.colour = float4(0.18, 0.24, 0.36, 1.0);
    else f.colour = base;
}

system ui2d_menu_button_skin
    after ui2d_menu_visibility
    each entity e (inout UiFill f) with UiMenuButton
{
    bool open = false;
    if (has<UiMenuOwner>(e) && ui2d_menu_state.hasOpen[0] != 0u)
        open = ui2d_menu_state.openMenu[0].id == get<UiMenuOwner>(e).target.id;
    if (has<UiPressed>(e)) f.colour = float4(0.26, 0.42, 0.72, 1.0);
    else if (open) f.colour = float4(0.22, 0.34, 0.58, 1.0);
    else if (has<UiHovered>(e)) f.colour = float4(0.18, 0.25, 0.40, 1.0);
    else f.colour = float4(0.13, 0.15, 0.21, 1.0);
}
