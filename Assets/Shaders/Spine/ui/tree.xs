module ui.tree;
using engine.input;
using engine.typing;
using engine.text as text;
using ui.ui2d as ui;
using ui.field as fields;
using ui.theme;

// Trees: a solution explorer, an outline, a world's entities. Up to MaxItems items a tree.
//
//     void Start() { Built.files = tree.addTree(Panel, 0); }
//     // fill tree 0's items in pre-order with tree.setItem, then tree.itemsChanged(Built.files, count)
//     void Frame() { ui.HandleInput(); fields.HandleInput(); tree.HandleInput(); Open(); tree.Update(); ui.Layout(); }
//     void Open(tree.TreeChosen c) { … }
//
// Each item names its parent by place and has a key that stays the same when the items are sent again, so what is open and
// what is selected stays where it was. An item shows when every branch above it is open. Only the rows in view have
// widgets: Rows of them, bound to the items in view each frame, between two spacers as tall as the rows above and below, so
// the List scrolls the tree by the wheel and its bar.
//
// A click selects a row and emits TreeChosen (buttons: 1 left, 2 right, 4 middle). A left click on a branch that isn't
// Pickable opens or folds it, and a click on its arrow only does that. The tree takes the keys when pressed: Up, Down, Page
// Up, Page Down, Home and End move the selection, Right opens a branch, Left folds it or goes to the item above it, Enter
// emits TreeChosen and F2 renames. Typed characters filter the tree: it keeps the items whose name holds them, and the
// branches above those, dimmed. Backspace takes one off; Escape clears them, then lets the keys go. A rename edits the name
// in a text field over the row; Enter emits TreeRenamed, Escape cancels.

/// Trees a world can have, and items a tree.
public const uint MaxTrees = 7, MaxItems = 4096;
const uint AllItems = 28672;        // MaxTrees * MaxItems
public const uint OpenSlots = 8192;
const uint AllOpen = 57344;
/// Row widgets a tree has: more than fit the target.
const uint Rows = 56;
public const uint NoItem = 0xFFFFFFFF;
/// Characters in an item's name.
public const uint NameChars = 48;

/// An item: its name (four characters a uint, low byte first, as Text holds them), its parent's place (NoItem at the top; for a
/// paged tree, its parent's place among all shown items), a key that is never 0, Branch… flags, and its text colour (RGBA8, red
/// in the low byte; 0 for the theme's).
public struct TreeItem { uint4 name[3]; uint parent; uint key; uint flags; uint colour; };

/// It has items under it; it opens when it arrives; it is selected and scrolled to when it arrives, unless it already was the
/// one sent with Current; a left click emits TreeChosen without folding it; its name is dimmed (a parent shown for what is under
/// it); it is selected and renamed when it arrives.
public const uint Branch = 1, Reveal = 2, Current = 4, Pickable = 8, Dimmed = 16, Rename = 32;
/// A paged tree's item stores its depth from this bit of its flags up.
public const uint DepthShift = 16;

/// A tree's state. Set `count` and bump `revision` with itemsChanged after changing its items.
public component TreeView {
    uint which;             // below MaxTrees, each its own
    uint count;
    uint revision;
    float rowHeight = 22;
    float indent = 14;
    uint seen;              // the revision last taken
    uint arrived;           // 1 from a new revision until its items are taken
    uint shown;
    uint first;             // the place shown by the first row
    uint selectedKey;
    uint selectedPlace = 0xFFFFFFFF;    // NoItem when it doesn't show
    uint currentKey;        // the key last sent with Current
    uint arrivedCurrent;
    uint arrivedRename;
    uint follow;            // 1: scroll the selection into view; 2: wait for the next page, then scroll it into view
    uint renameKey;         // the item whose name is being edited; 0 for none
    uint renameStage;       // 1 while the field waits to be laid out, 2 while it has the focus
    uint focusAsk;          // LetGo or TakeBack, for MoveFocus
    uint paged;             // 0: local items; 1: paged; 2: paged and kept to a subset (branches open, none folds)
    uint pageFirst;         // place among all shown items of the page's first item
    uint total;             // total shown items across the whole paged tree
    uint seekKey;           // key whose place the app reports in seekPlace
    uint seekPlace;         // seekKey's place + 1, or 0 if it doesn't show
    uint want;              // 1-based place a key moved to while off the current page
    uint folds;             // number of open/fold changes
    Entity search;          // the label that shows the filter, in its Text
    Entity field;
    Entity before;
    Entity after;
}

/// A row picked: the tree, the item's place, its key, the buttons (1 left, 2 right, 4 middle; Enter is 1).
public event TreeChosen { Entity tree; uint item; uint key; uint buttons; }
/// An item renamed: the tree, its place, its key and the new name.
public event TreeRenamed { Entity tree; uint item; uint key; uint4 name0; uint4 name1; uint4 name2; }

/// A row widget: which of the tree's rows it is, and what it shows this frame, so that its look reads only the row.
component TreeRow {
    uint slot;
    uint place;
    uint item = 0xFFFFFFFF;
    uint revision;          // the tree's revision its name was taken from
    float left;             // the indent, in pixels
    uint flags;
    uint open;
    uint background;        // a Theme… colour, or ThemeNone
}

prefab TreeBox : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 2, ui.Stretch); }
prefab Search : ui.Label { ui.Hidden; ui.Box(float2(0, 24), 8); ui.Style(ThemeInset, ThemeAccent, 4); text.Text(size: 14); }
prefab TreeList : ui.List { TreeView; ui.Control; ui.Focusable; ui.HandlesKeys; ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Box(float2(0, 0), 4); ui.Style(ThemeClear, ThemeText, 0); }
prefab Spacer : ui.Widget { ui.Box(float2(0, 0)); }
prefab RowWidget : ui.Widget { TreeRow; ui.Hidden; ui.CustomDraw; ui.ClipText; ui.Box(float2(0, 22)); ui.Style(ThemeNone, ThemeNone, 0); text.Text(size: 14); }
prefab RenameField : fields.TextField { ui.Hidden; ui.Position; fields.FieldSettings(maxLength: 48); ui.Box(float2(40, 22), 4); }

/// Every tree's items, from tree `which`'s at which * MaxItems.
pool Buffer items { type: TreeItem, rows: AllItems };
/// The places of the items that show, in order.
pool Buffer shownItems { type: uint, rows: AllItems };
pool Buffer itemDepth { type: uint, rows: AllItems };
/// While a filter is typed: 2 for an item whose name holds it, 1 for one above such an item.
pool Buffer itemKept { type: uint, rows: AllItems };
/// 1 if the item shows, + 2 if it shows only for what is under it.
pool Buffer itemState { type: uint, rows: AllItems };
/// Each tree's open set: (key, 1 open or 2 folded), 0 an empty slot.
pool Buffer openKeys { type: uint2, rows: AllOpen };

singleton TreeWork {
    uint dirty;             // a bit a tree whose shown items must be worked out again
    uint typing;            // 1 while a tree has the focus
    Entity trees[7];        // MaxTrees
}

/// Makes a tree in `parent`, which fills it. `count` items of tree `which` are there already.
public Entity addTree(Entity parent, uint which, uint count = 0)
{
    Entity box = cmd.SpawnChild(parent, TreeBox);
    Entity search = cmd.SpawnChild(box, Search);
    Entity list = cmd.SpawnChild(box, TreeList);
    Entity before = cmd.SpawnChild(list, Spacer);
    for (uint r = 0; r < Rows; r++) cmd.SpawnChild(list, RowWidget, TreeRow(slot: r));
    Entity after = cmd.SpawnChild(list, Spacer);
    Entity field = cmd.SpawnChild(list, RenameField);
    cmd.Add(list, TreeView(which: min(which, MaxTrees - 1), count: min(count, MaxItems), revision: 1, search: search, field: field, before: before, after: after));
    return list;
}

public void setItem(uint which, uint i, TreeItem item) { if (which < MaxTrees && i < MaxItems) items[which * MaxItems + i] = item; }
/// Item `item` of a tree, by place as TreeChosen gives it.
public TreeItem itemOf(Entity tree, uint item) { return items[get<TreeView>(tree).which * MaxItems + min(item, MaxItems - 1)]; }
/// Tells the tree that its items changed and how many there are now.
public void itemsChanged(Entity tree, uint count) { TreeView* t = at<TreeView>(tree); t->count = min(count, MaxItems); t->paged = 0; t->revision++; }
/// Tells a paged tree that a new page arrived: `count` items from place `first` of `total` shown items. `seekPlace` is
/// `seekKey`'s place + 1 (or 0). Pass `paged = 2` while the app keeps the tree to a subset (branches open, none folds).
public void setPage(Entity tree, uint count, uint first, uint total, uint seekKey, uint seekPlace, uint paged = 1)
{
    TreeView* t = at<TreeView>(tree);
    t->paged = paged;
    t->count = min(count, MaxItems);
    t->pageFirst = first;
    t->total = total;
    t->seekKey = seekKey;
    t->seekPlace = seekPlace;
    t->revision++;
}
/// The selected item's key, or 0.
public uint selectedKey(Entity tree) { return get<TreeView>(tree).selectedKey; }
/// Gives the keyboard focus to `tree`, or lets it go if `tree` has it.
public void takeKeys(Entity tree) { if (has<TreeView>(tree)) at<TreeView>(tree)->focusAsk = TakeForce; }
public void letGo(Entity tree) { if (has<TreeView>(tree)) at<TreeView>(tree)->focusAsk = LetGo; }
/// Opens the branch with `key` in `tree` (one thread).
public void openKey(Entity tree, uint key) { if (key != 0 && has<TreeView>(tree)) setOpen(*at<TreeView>(tree), key, true); }
/// How many times a branch of `tree` opened or folded.
public uint folds(Entity tree) { return get<TreeView>(tree).folds; }
/// The key in slot `slot` (below OpenSlots) of tree `which`'s open set when open, else 0.
public uint openKeyAt(uint which, uint slot)
{
    uint at = min(which, MaxTrees - 1) * OpenSlots + slot;
    return openKeys[at].y == 1 ? openKeys[at].x : 0;
}
/// The place of the tree's top row as scrolled, how many rows fit its viewport, and total shown rows.
public uint topRow(Entity tree) { return uint(get<ui.Scroll>(tree).offset / max(get<TreeView>(tree).rowHeight, 1)); }
public uint visibleRows(Entity tree)
{
    TreeView t = get<TreeView>(tree);
    ui.Box b = get<ui.Box>(tree);
    return min(uint(max(b.rect.w - 2 * b.padding.y, 0) / max(t.rowHeight, 1)), Rows);
}
public uint totalRows(Entity tree) { return get<TreeView>(tree).shown; }
/// Characters typed into the tree's filter, and its `k`-th word (0..11, four characters a uint, low byte first).
public uint filterLength(Entity tree) { return min(get<text.Text>(get<TreeView>(tree).search).count, NameChars); }
public uint filterWord(Entity tree, uint k)
{
    uint i = min(k, 11);
    return get<text.Text>(get<TreeView>(tree).search).chars[i >> 2][i & 3];
}

/// An item from its name, which is cut to NameChars characters.
public TreeItem makeItem(text.Text name, uint parent, uint key, uint flags)
{
    TreeItem item = {};
    for (uint k = 0; k < 3; k++) item.name[k] = namePart(name, k);
    item.parent = parent;
    item.key = key;
    item.flags = flags;
    return item;
}
public TreeItem makeItem(Characters name, uint parent, uint key, uint flags) { return makeItem(text.makeText(name, 14), parent, key, flags); }

/// Selects the item with `key` and edits its name in its row.
public void rename(Entity tree, uint key)
{
    TreeView* t = at<TreeView>(tree);
    t->selectedKey = key;
    t->renameKey = key;
    t->renameStage = 0;
    t->follow = 1;
    TreeWork.dirty |= 1u << t->which;
}

/// Characters 16 * part to 16 * part + 15 of a text, as TreeItem's name holds them.
public uint4 namePart(text.Text t, uint part)
{
    uint4 words = uint4(0);
    for (uint j = 0; j < 16; j++) {
        uint i = part * 16 + j;
        if (i < min(t.count, NameChars)) words[j >> 2] |= ((t.chars[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF) << ((j & 3) * 8);
    }
    return words;
}

uint nameChar(TreeItem item, uint i) { return (item.name[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF; }

/// Puts an item's name in a text.
void setName(inout text.Text t, TreeItem item)
{
    text.textClear(t);
    for (uint k = 0; k < 3; k++) t.chars[k] = item.name[k];
    while (t.count < NameChars && nameChar(item, t.count) != 0) t.count++;
    for (uint i = t.count; i < NameChars; i++) t.chars[i >> 4][(i >> 2) & 3] &= ~(0xFFu << ((i & 3) * 8));
}

/// Calls: after ui.HandleInput and fields.HandleInput.
public void HandleInput()
{
    TakeRevisions();
    UpdateTyping();
    HandleClicks();
    HandleKeys();
    FinishRename();
    MoveFocus();
    if (TreeWork.dirty != 0) { MatchItems(); MarkShown(); PackShown(); ClearDirty(); }
}

/// Binds the rows to the items in view. Call it before ui.Layout.
public void Update() { Follow(); BindRows(); PlaceRenameField(); }

void TakeRevisions(Entity e, ref TreeView t)
{
    TreeWork.trees[t.which] = e;
    if (t.revision == t.seen) return;
    t.seen = t.revision;
    t.count = min(t.count, MaxItems);
    if (t.paged == 0) {
        t.arrived = 1;
        TreeWork.dirty |= 1u << t.which;
        return;
    }
    uint base = t.which * MaxItems;
    t.shown = t.total;
    if (t.want != 0) {
        uint place = min(t.want, max(t.total, 1)) - 1;
        uint i = shownItemAt(t, place);
        if (i != NoItem) { t.selectedKey = items[base + i].key; t.want = 0; }
    }
    uint arrivedCurrent = 0, arrivedRename = 0, foundPlace = NoItem;
    for (uint i = 0; i < t.count; i++) {
        TreeItem item = items[base + i];
        if ((item.flags & Reveal) != 0) setOpen(t, item.key, true);
        if ((item.flags & Current) != 0) arrivedCurrent = item.key;
        if ((item.flags & Rename) != 0) arrivedRename = item.key;
        if (item.key == t.selectedKey) foundPlace = t.pageFirst + i;
    }
    if (arrivedCurrent != 0 && arrivedCurrent != t.currentKey) {
        t.currentKey = arrivedCurrent;
        t.selectedKey = arrivedCurrent;
        t.want = 0;
        t.follow = 1;
        foundPlace = NoItem;
        for (uint i = 0; i < t.count; i++) if (items[base + i].key == arrivedCurrent) { foundPlace = t.pageFirst + i; break; }
    }
    if (arrivedRename != 0) { t.selectedKey = arrivedRename; t.renameKey = arrivedRename; t.renameStage = 0; t.want = 0; t.follow = 1; }
    if (t.follow == 2) t.follow = 1;
    if (t.want != 0) t.selectedPlace = min(t.want, max(t.total, 1)) - 1;
    else if (foundPlace != NoItem) t.selectedPlace = foundPlace;
    else t.selectedPlace = (t.selectedKey != 0 && t.selectedKey == t.seekKey && t.seekPlace != 0) ? t.seekPlace - 1 : NoItem;
    if (t.selectedPlace >= t.total) t.selectedPlace = NoItem;
}

/// The host sends typed characters while a tree or a text field has the focus.
void UpdateTyping()
{
    uint want = has<TreeView>(ui.Focus.widget) ? 1 : 0;
    if (want == TreeWork.typing) return;
    TreeWork.typing = want;
    setTyping(want != 0 || has<fields.FieldSettings>(ui.Focus.widget));
}

/// Where key `key` is in tree `w`'s open set, or the empty slot it would take; NoItem if the probe finds neither.
uint openSlot(uint w, uint key)
{
    uint h = (key * 2654435761u) & (OpenSlots - 1);
    for (uint k = 0; k < 64; k++) {
        uint slot = w * OpenSlots + h;
        uint found = openKeys[slot].x;
        if (found == key || found == 0) return slot;
        h = (h + 1) & (OpenSlots - 1);
    }
    return NoItem;
}

bool isOpen(uint w, TreeItem item)
{
    uint slot = openSlot(w, item.key), value = slot != NoItem ? openKeys[slot].y : 0;
    return value == 0 ? (item.flags & Reveal) != 0 : value == 1;
}

void setOpen(inout TreeView t, uint key, bool open)
{
    uint slot = openSlot(t.which, key);
    if (slot == NoItem) return;
    uint value = open ? 1 : 2;
    if (openKeys[slot].x != key || openKeys[slot].y != value) t.folds++;
    openKeys[slot] = uint2(key, value);
    if (t.paged == 0) TreeWork.dirty |= 1u << t.which;
}

uint filterCount(TreeView t) { return has<text.Text>(t.search) ? at<text.Text>(t.search)->count : 0; }
bool isKept(TreeView t) { return filterCount(t) != 0 || t.paged == 2; }

/// The item slot (0..count-1) for shown place `place`, or NoItem if past the end or off a paged tree's page.
uint shownItemAt(TreeView t, uint place)
{
    if (place >= t.shown) return NoItem;
    if (t.paged == 0) return shownItems[t.which * MaxItems + place];
    return place >= t.pageFirst && place - t.pageFirst < t.count ? place - t.pageFirst : NoItem;
}

uint itemDepthOf(TreeView t, uint i) { return t.paged != 0 ? (items[t.which * MaxItems + i].flags >> DepthShift) : itemDepth[t.which * MaxItems + i]; }

void selectPlace(inout TreeView t, uint place)
{
    if (place >= t.shown) return;
    t.selectedPlace = place;
    uint i = shownItemAt(t, place);
    if (i != NoItem) {
        t.selectedKey = items[t.which * MaxItems + i].key;
        t.want = 0;
    } else {
        t.want = place + 1;
    }
    t.follow = 1;
}

/// Width of a row's arrow, in pixels.
const float ArrowWidth = 14;

void HandleClicks(Entity e, ref TreeView t, in ui.Box b, in ui.Scroll s, ui.Clicked[] clicks)
{
    uint base = t.which * MaxItems;
    for (uint c = 0; c < clicks.count; c++) {
        float2 p = ui.PointerState.pressedAt - b.rect.xy - b.padding;
        float y = p.y + s.offset;
        if (y < 0 || y >= t.shown * t.rowHeight) continue;
        uint place = uint(y / t.rowHeight), i = shownItemAt(t, place);
        if (i == NoItem) continue;
        TreeItem item = items[base + i];
        float x = p.x - itemDepthOf(t, i) * t.indent;
        bool branch = (item.flags & Branch) != 0, onArrow = branch && x >= 0 && x < ArrowWidth;
        selectPlace(t, place);
        t.follow = 0;
        bool folds = clicks[c].buttons == 1 && (onArrow || branch && (item.flags & Pickable) == 0);
        if (folds && !isKept(t)) setOpen(t, item.key, !isOpen(t.which, item));
        if (!onArrow && t.paged != 0) t.currentKey = item.key;
        if (!onArrow) cmd.Emit(TreeChosen(e, i, item.key, clicks[c].buttons));
    }
}

void HandleKeys(Entity e, ref TreeView t, in ui.Box b)
{
    if (ui.Focus.widget != e || !ui.focusHasKeys()) return;
    text.Text* filter = at<text.Text>(t.search);
    bool filtered = false;
    for (uint i = 0; i < typedText.count; i++) {
        uint point = typedText[i];
        if (point < ' ' || point == 127 || point == ' ' && filter->count == 0) continue;
        if (filter->count < NameChars) { text.textAddChar(*filter, point); filtered = true; }
    }
    if (keyTyped(KeyBackspace) && filter->count != 0) { text.textRemove(*filter, filter->count - 1, 1); filtered = true; }
    if (keyPressed(KeyEscape)) {
        if (filter->count != 0) { text.textClear(*filter); filtered = true; }
        else t.focusAsk = LetGo;
    }
    if (filtered) {
        text.layoutText(*filter);
        if (has<ui.Hidden>(t.search) != (filter->count == 0)) cmd.Set(t.search, ui.Hidden, filter->count == 0);
        // The selection moves to the first item whose name holds what is typed.
        if (filter->count != 0) { t.selectedKey = 0; t.want = 0; t.selectedPlace = NoItem; }
        t.follow = t.paged != 0 ? 2 : 1;
        if (t.paged == 0) TreeWork.dirty |= 1u << t.which;
        return;
    }

    uint n = t.shown, place = t.selectedPlace, base = t.which * MaxItems;
    if (n == 0) return;
    bool none = place >= n;
    uint page = max(uint(max(b.rect.w - 2 * b.padding.y, 0) / t.rowHeight), 2) - 1;
    if (keyTyped(KeyDown)) selectPlace(t, none ? 0 : min(place + 1, n - 1));
    if (keyTyped(KeyUp)) selectPlace(t, none ? 0 : max(place, 1) - 1);
    if (keyTyped(KeyPageDown)) selectPlace(t, none ? 0 : min(place + page, n - 1));
    if (keyTyped(KeyPageUp)) selectPlace(t, none ? 0 : place - min(place, page));
    if (keyPressed(KeyHome)) selectPlace(t, 0);
    if (keyPressed(KeyEnd)) selectPlace(t, n - 1);
    if (none) return;
    uint i = shownItemAt(t, place);
    if (i == NoItem) return;
    TreeItem item = items[base + i];
    bool branch = (item.flags & Branch) != 0, open = isOpen(t.which, item), folding = !isKept(t);
    if (keyTyped(KeyRight) && branch) {
        if (!open && folding) setOpen(t, item.key, true);
        else if (place + 1 < n) selectPlace(t, place + 1);
    }
    if (keyTyped(KeyLeft)) {
        if (branch && open && folding) setOpen(t, item.key, false);
        else if (t.paged != 0 && item.parent != NoItem) selectPlace(t, item.parent);
        else for (uint k = place; k > 0 && item.parent != NoItem; k--) if (shownItems[base + k - 1] == item.parent) { selectPlace(t, k - 1); break; }
    }
    if (keyPressed(KeyReturn) || keyPressed(KeyPadEnter)) {
        if (t.paged != 0) t.currentKey = item.key;
        cmd.Emit(TreeChosen(e, i, item.key, 1));
    }
    if (keyPressed(KeyF2)) { t.renameKey = item.key; t.renameStage = 0; t.follow = 1; }
}

/// Moves the focus as the trees asked, gives the rename field the focus once it is laid out, and ends a rename when the field
/// loses the focus.
void MoveFocus()
{
    for (uint w = 0; w < MaxTrees; w++) {
        Entity e = TreeWork.trees[w];
        if (!has<TreeView>(e)) continue;
        TreeView* t = at<TreeView>(e);
        uint ask = t->focusAsk;
        t->focusAsk = 0;
        if (ask == LetGo && ui.Focus.widget == e) ui.clearFocus();
        if (ask == TakeBack && (ui.Focus.widget == t->field || ui.Focus.widget == ENTITY_NONE)) ui.setFocus(e);
        if (ask == TakeForce) ui.setFocus(e);
        if (t->renameStage == 1 && get<ui.Box>(t->field).order != 0) { ui.setFocus(t->field); t->renameStage = 2; }
        else if (t->renameStage == 2 && ui.Focus.widget != t->field) {
            t->renameKey = 0;
            t->renameStage = 0;
            if (ui.Focus.widget == ENTITY_NONE) ui.setFocus(e);
        }
    }
}

/// Values of TreeView.focusAsk.
const uint LetGo = 1, TakeBack = 2, TakeForce = 3;

/// Enter, or leaving the field after a change, renames; Escape restores the name, so nothing is emitted.
void FinishRename(Entity e, RenameField, in text.Text name, fields.Edited[] edits)
{
    if (edits[edits.count - 1].done == 0) return;
    Entity tree = parentOf(e);
    TreeView* t = at<TreeView>(tree);
    if (t->renameKey == 0 || t->selectedPlace >= t->shown) return;
    uint base = t->which * MaxItems, i = shownItemAt(*t, t->selectedPlace);
    if (i == NoItem) return;
    TreeItem item = items[base + i];
    uint4 n0 = namePart(name, 0), n1 = namePart(name, 1), n2 = namePart(name, 2);
    bool same = all(n0 == item.name[0]) && all(n1 == item.name[1]) && all(n2 == item.name[2]);
    if (!same && name.count != 0) cmd.Emit(TreeRenamed(tree, i, t->renameKey, n0, n1, n2));
    t->renameKey = 0;
    t->renameStage = 0;
    t->focusAsk = TakeBack;
}

/// Each item's depth, and while a filter is typed whether its name holds it, which keeps it and every item above it.
/// Picks up the items sent with Current and Rename.
[Threads(28672)]
void MatchItems(uint g)
{
    uint w = g / MaxItems, i = g % MaxItems, base = w * MaxItems;
    Entity tree = TreeWork.trees[w];
    if ((TreeWork.dirty & (1u << w)) == 0 || !has<TreeView>(tree)) return;
    TreeView t = get<TreeView>(tree);
    if (i >= t.count) return;
    TreeItem item = items[base + i];
    uint d = 0;
    for (uint p = item.parent; p < t.count && d < 64; p = items[base + p].parent) d++;
    itemDepth[base + i] = d;
    if (t.arrived != 0 && (item.flags & Current) != 0) at<TreeView>(tree)->arrivedCurrent = item.key;
    if (t.arrived != 0 && (item.flags & Rename) != 0) at<TreeView>(tree)->arrivedRename = item.key;

    text.Text* filter = at<text.Text>(t.search);
    uint n = min(filter->count, NameChars);
    if (n == 0) return;
    uint length = 0;
    while (length < NameChars && nameChar(item, length) != 0) length++;
    bool holds = false;
    for (uint s = 0; s + n <= length && !holds; s++) {
        bool same = true;
        for (uint j = 0; j < n && same; j++) same = lower(nameChar(item, s + j)) == lower((filter->chars[j >> 4][(j >> 2) & 3] >> ((j & 3) * 8)) & 0xFF);
        holds = same;
    }
    if (!holds) return;
    itemKept[base + i] = 2;
    // Threads write the same 1, so the races don't matter. One that finds an item above already kept stops, as the thread
    // that kept it goes on up.
    for (uint p = item.parent; p < t.count; p = items[base + p].parent) {
        if (itemKept[base + p] != 0) break;
        itemKept[base + p] = 1;
    }
}

uint lower(uint c) { return c >= 'A' && c <= 'Z' ? c + 32 : c; }

/// Whether each item shows: kept by the filter, or every branch above it open.
[Threads(28672)]
void MarkShown(uint g)
{
    uint w = g / MaxItems, i = g % MaxItems, base = w * MaxItems;
    Entity tree = TreeWork.trees[w];
    if ((TreeWork.dirty & (1u << w)) == 0 || !has<TreeView>(tree)) return;
    TreeView t = get<TreeView>(tree);
    if (i >= t.count) return;
    bool shows = true, filtering = filterCount(t) != 0;
    uint kept = itemKept[base + i];
    if (filtering) shows = kept != 0;
    else for (uint p = items[base + i].parent; p < t.count && shows; p = items[base + p].parent) shows = isOpen(w, items[base + p]);
    itemState[base + i] = (shows ? 1 : 0) | (filtering && kept == 1 ? 2 : 0);
}

/// Packs the places of the items that show, in order: a group a tree, each thread counting a run of items and a scan placing
/// the runs. Finds the selection's place and takes the items sent with Current and Rename.
[Groups(7, 256)]
void PackShown(uint group, uint thread)
{
    groupshared uint runs[256];
    uint w = group, base = w * MaxItems;
    Entity tree = TreeWork.trees[w];
    if ((TreeWork.dirty & (1u << w)) == 0 || !has<TreeView>(tree)) return;
    TreeView* t = at<TreeView>(tree);
    if (thread == 0) {
        if (t->arrived != 0) {
            if (t->arrivedCurrent != 0 && t->arrivedCurrent != t->currentKey) { t->selectedKey = t->arrivedCurrent; t->follow = 1; }
            t->currentKey = t->arrivedCurrent;
            if (t->arrivedRename != 0) { t->selectedKey = t->arrivedRename; t->renameKey = t->arrivedRename; t->renameStage = 0; t->follow = 1; }
            t->arrivedCurrent = 0;
            t->arrivedRename = 0;
            t->arrived = 0;
        }
        t->selectedPlace = NoItem;
    }
    AllMemoryBarrierWithGroupSync();
    uint count = t->count, per = (count + 255) / 256, from = min(thread * per, count), to = min(from + per, count), mine = 0;
    for (uint i = from; i < to; i++) mine += itemState[base + i] & 1;
    runs[thread] = mine;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1; step < 256; step <<= 1) {
        uint add = thread >= step ? runs[thread - step] : 0;
        GroupMemoryBarrierWithGroupSync();
        runs[thread] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint slot = runs[thread] - mine, key = t->selectedKey;
    for (uint i = from; i < to; i++) {
        if ((itemState[base + i] & 1) != 0) {
            if (items[base + i].key == key) t->selectedPlace = slot;
            shownItems[base + slot++] = i;
        }
        itemKept[base + i] = 0;
    }
    if (thread == 255) t->shown = runs[255];
}

void ClearDirty() { TreeWork.dirty = 0; }

/// Scrolls the selection into view when asked, and sizes the spacers around the rows in view. While a filter is typed and
/// nothing shown is selected, selects the first item whose name holds it.
void Follow(Entity e, ref TreeView t, ref ui.Scroll s, in ui.Box b)
{
    uint base = t.which * MaxItems;
    float room = max(b.rect.w - 2 * b.padding.y, 0);
    if (t.paged == 0 && filterCount(t) != 0 && t.selectedPlace >= t.shown)
        for (uint k = 0; k < t.shown; k++) if ((itemState[base + shownItems[base + k]] & 2) == 0) { selectPlace(t, k); break; }
    if (t.follow == 1 && room > 0) {
        if (t.selectedPlace < t.shown) {
            float top = t.selectedPlace * t.rowHeight;
            s.offset = max(min(s.offset, top), top + t.rowHeight - room);
        }
        t.follow = 0;
    }
    s.offset = clamp(s.offset, 0, max(t.shown * t.rowHeight - room, 0));
    t.first = min(uint(s.offset / t.rowHeight), t.shown);
    uint rows = min(Rows, t.shown - t.first);
    at<ui.Box>(t.before)->minSize.y = t.first * t.rowHeight;
    at<ui.Box>(t.after)->minSize.y = (t.shown - t.first - rows) * t.rowHeight;
}

void BindRows(Entity e, ref TreeRow r, ref text.Text name)
{
    Entity tree = parentOf(e);
    if (!has<TreeView>(tree)) return;
    TreeView t = get<TreeView>(tree);
    uint base = t.which * MaxItems;
    r.place = t.first + r.slot;
    uint i = shownItemAt(t, r.place);
    bool hide = i == NoItem;
    if (has<ui.Hidden>(e) != hide) cmd.Set(e, ui.Hidden, hide);
    if (hide) { r.item = NoItem; return; }
    TreeItem item = items[base + i];
    if (r.item != i || r.revision != t.seen) { setName(name, item); r.item = i; r.revision = t.seen; }
    ui.Box b = get<ui.Box>(e);
    bool hovered = ui.PointerState.hovered == tree && ui.pointerFor(e).y >= b.rect.y && ui.pointerFor(e).y < b.rect.y + b.rect.w;
    r.left = itemDepthOf(t, i) * t.indent;
    r.flags = item.flags;
    r.open = isOpen(t.which, item) || isKept(t) ? 1 : 0;
    r.background = r.place == t.selectedPlace ? (ui.Focus.widget == tree ? ThemeSelected : ThemeSelectedRow) : hovered ? ThemeHover : ThemeNone;
    float4 own = float4((item.colour >> uint4(0, 8, 16, 24)) & 0xFF) / 255.0;
    bool dimmed = (item.flags & Dimmed) != 0 || (t.paged == 0 && (itemState[base + i] & 2) != 0);
    name.colour = item.colour != 0 ? own : Theme.colours[dimmed ? ThemeTextMuted : ThemeText];
    at<ui.Box>(e)->minSize.y = t.rowHeight;
}

/// Shows the rename field over the selected row, with the item's name to start from.
void PlaceRenameField(Entity e, ref TreeView t, in ui.Box b)
{
    Entity f = t.field;
    if (t.renameKey != 0 && t.selectedPlace >= t.shown) { t.renameKey = 0; t.renameStage = 0; }
    if (t.renameKey == 0) { if (!has<ui.Hidden>(f)) cmd.Add(f, ui.Hidden); return; }
    uint base = t.which * MaxItems, i = shownItemAt(t, t.selectedPlace);
    if (i == NoItem) return;
    if (t.renameStage == 0) {
        text.Text* words = at<text.Text>(f);
        setName(*words, items[base + i]);
        text.layoutText(*words);
        cmd.Remove(f, ui.Hidden);
        t.renameStage = 1;
    }
    float x = itemDepthOf(t, i) * t.indent + ArrowWidth;
    at<ui.Position>(f)->offset = float2(b.padding.x + x, b.padding.y + t.selectedPlace * t.rowHeight);
    // A placed child counts towards the list's size: leave its padding twice and the scroll bar, or the list would grow.
    at<ui.Box>(f)->minSize = float2(max(b.rect.z - 3 * b.padding.x - x - 10, 40), t.rowHeight);
}

/// A row: its background when selected or under the pointer, its arrow, and its name.
colour TreeRowLook(in ui.Box b, in TreeRow r, in text.Text t, RowWidget, Pixel px)
{
    float2 pixel = 0.5 * b.rect.zw + px.local;
    float4 c = r.background < ThemeColours ? Theme.colours[r.background] : float4(0, 0, 0, 0);
    c.a *= ui.boxCoverage(px.local, b.rect.zw, 4);
    if ((r.flags & Branch) != 0) {
        float2 q = pixel - float2(r.left + 0.5 * ArrowWidth, 0.5 * b.rect.w);
        if (r.open == 0) q = q.yx;
        // A triangle pointing down: a flat top 3 px above the middle, the point 3 px below it, 8 px wide.
        float d = max(-3 - q.y, (6 * (abs(q.x) - 4) + 4 * (q.y + 3)) / 7.21);
        float arrow = 0.8 * saturate(0.5 - d);
        c = lerp(c, Theme.colours[ThemeTextDim], arrow);
        c.a = max(c.a, arrow);
    }
    float4 textRect = float4(b.rect.x + r.left + ArrowWidth + 2, b.rect.y, b.rect.z - r.left - ArrowWidth - 2, b.rect.w);
    float coverage = t.colour.a * text.textCoverage(t, textRect, b.rect.xy + pixel);
    float a = coverage + c.a * (1 - coverage);
    return float4((t.colour.rgb * coverage + c.rgb * c.a * (1 - coverage)) / max(a, 1e-4), a);
}
