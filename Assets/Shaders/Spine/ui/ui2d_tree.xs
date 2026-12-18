module ui.ui2d_tree;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.text;

// A virtualised tree view on ui2d (a solution explorer, an outline). The app places a node wearing `TreeRoot` (a
// vertical container that stretches its children across) and fills the `uiTreeItems` pool with its items in
// pre-order, each naming its parent's place, then sets TreeRoot.count and bumps TreeRoot.revision. Everything else is
// the GPU's: which branches are open (kept by each item's key across revisions, so a list sent again keeps its folds),
// which rows show (an item shows when every branch above it is open; while a filter is typed, when its name holds the
// filter or it is above one that does), the scroll, the selection, and the keys. Only TreeShownRows row entities exist:
// they bind to the window of shown items each frame, so a 4,096-item tree costs its visible rows.
//
// A click on a row selects it and raises TreeChosen (buttons: 1 left, 2 right, 4 middle); a left click on a branch
// that isn't TreePickable folds or opens it, and its arrow always does. The wheel over the tree scrolls it. A click
// gives the tree the keys (a press anywhere else takes them away): Up and Down move the selection, Right opens a
// branch, Left folds it or goes to the item above, Enter raises TreeChosen, typed characters filter (speed search:
// Backspace takes one off, Escape clears it, then lets go of the keys). ui2dTreeRename(key) puts an item's name in
// its row to edit: typing changes it, Enter raises TreeRenamed with the new name, Escape cancels.
//
// An item sent with TreeReveal opens itself when it arrives (the branches holding what the app has open); one sent
// with TreeCurrent becomes the selection and is scrolled into view when it arrives, unless it was the current one
// already (a list sent again for another reason leaves the selection where the user put it).

public const uint TreeMostItems = 4096u;
public const uint TreeShownRows = 64u;
const uint TreeOpenSlots = 8192u;       // the open set: a hash of keys, twice the items
const uint TreeNone = 0xFFFFFFFFu;
const uint TreeNameChars = 48u;

/// An item: its name (48 characters at most, four a uint, low byte first, to the first 0), its parent's place in the
/// list (TreeNone at the top), a key that stays the same across revisions (never 0), TreeBranch… flags, and its
/// label's colour (RGBA8, red in the low byte; 0 the theme's text).
public struct TreeItem {
    uint4 name0;
    uint4 name1;
    uint4 name2;
    uint parent;
    uint key;
    uint flags;
    uint colour;
};

/// It has items under it; open it when it arrives; select it when it arrives; a left click on it raises TreeChosen
/// without folding it (a stack that opens, a file).
public const uint TreeBranch = 1u, TreeReveal = 2u, TreeCurrent = 4u, TreePickable = 8u;

/// The items, in pre-order: TreeRoot.count of them.
public pool Buffer uiTreeItems[1] { type: TreeItem, rows: TreeMostItems };

/// The tree's node (one per world): how tall a row is, how far a level indents, the text's em, how many items
/// uiTreeItems holds, a revision the app bumps whenever it changes them, and the draw order of its rows.
public component TreeRoot {
    float rowHeight = 22.0;
    float indent = 14.0;
    float em = 13.0;
    uint count = 0u;
    uint revision = 0u;
    uint order = 10u;
}

/// A row picked: the tree, the item's place, its key, and the buttons (1 left, 2 right, 4 middle; Enter is left).
public event TreeChosen {
    Entity tree;
    uint item;
    uint key;
    uint buttons;
}

/// An item renamed in its row: the tree, its place, its key, and the name typed (48 characters, as TreeItem's).
public event TreeRenamed {
    Entity tree;
    uint item;
    uint key;
    uint4 name0;
    uint4 name1;
    uint4 name2;
}

/// A row: which of the TreeShownRows it is, and the item it shows this frame (TreeNone: none).
component TreeRow {
    uint slot;
    uint item;
}
/// A row's arrow (a press folds or opens its item) and its words.
component TreeArrow { uint slot; }
component TreeWords { uint slot; }
component TreeIndent { uint slot; }
/// The line above the rows saying what is typed into the filter.
tag TreeSearch;

// st[] slots
const uint TreeStBuilt = 0u, TreeStRevision = 1u, TreeStCount = 2u, TreeStShown = 3u, TreeStSelected = 4u,
    TreeStFocus = 5u, TreeStFilter = 6u, TreeStRenaming = 7u, TreeStRenameLength = 8u, TreeStFits = 9u,
    TreeStDirty = 10u, TreeStArrive = 11u, TreeStFollow = 12u, TreeStHovered = 13u, TreeStSelectedShown = 14u, TreeStRoot = 15u,
    TreeStCurrent = 16u;

// The tree's state, in pools so the helpers (plain functions) read it as the systems do. uiTreeSt holds TreeSt*.
pool Buffer uiTreeSt[1] { type: uint, rows: 24 };
pool Buffer uiTreeScroll[1] { type: float, rows: 1 };
pool Buffer uiTreePointer[1] { type: float2, rows: 1 };       // the pointer in the tree's space, this frame
pool Buffer uiTreeOpenKey[1] { type: uint, rows: 8192 };     // the open set: keys, 0 an empty slot
pool Buffer uiTreeOpenValue[1] { type: uint, rows: 8192 };   // 1 open, 2 folded
pool Buffer uiTreeKeep[1] { type: uint, rows: 4096 };        // 1 while a filter keeps the item
pool Buffer uiTreeFlag[1] { type: uint, rows: 4096 };        // 1 when it shows
pool Buffer uiTreeDepth[1] { type: uint, rows: 4096 };
pool Buffer uiTreeShown[1] { type: uint, rows: 4096 };       // the items that show, in order
pool Buffer uiTreeFilter[1] { type: uint, rows: 12 };        // what is typed, lower case, TreeStFilter characters
pool Buffer uiTreeRename[1] { type: uint, rows: 12 };        // the name being typed, TreeStRenameLength characters

/// The tree's node.
Entity treeRoot() { return entityOf(uiTreeSt[TreeStRoot]); }

/// Whether the tree's node is hidden (a dock tab behind, say): its rows are then too.
bool treeOff() { return !has<UiNode>(treeRoot()) || (get<UiNode>(treeRoot()).flags & UiFlagHidden) != 0u; }

// ── Helpers ─────────────────────────────────────────────────────────────────
uint treeCharOf(uint4 a, uint4 b, uint4 c, uint i)
{
    uint4 w = i < 16u ? a : i < 32u ? b : c;
    return (w[(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu;
}
uint treeItemChar(TreeItem t, uint i) { return treeCharOf(t.name0, t.name1, t.name2, i); }
uint treeLower(uint c) { return c >= 65u && c <= 90u ? c + 32u : c; }
uint treeListChar(uint which, uint i)
{
    uint w = which == 0u ? uiTreeFilter[i >> 2u] : uiTreeRename[i >> 2u];
    return (w >> ((i & 3u) * 8u)) & 0xFFu;
}
void treeListPut(uint which, uint i, uint c)
{
    uint shift = (i & 3u) * 8u;
    uint mask = ~(0xFFu << shift);
    if (which == 0u) uiTreeFilter[i >> 2u] = (uiTreeFilter[i >> 2u] & mask) | (c << shift);
    else uiTreeRename[i >> 2u] = (uiTreeRename[i >> 2u] & mask) | (c << shift);
}

/// Where key `key` sits in the open set, or the empty slot it would take.
uint treeSlotOf(uint key)
{
    uint h = (key * 2654435761u) & (TreeOpenSlots - 1u);
    for (uint probe = 0u; probe < TreeOpenSlots; probe++) {
        uint at = (h + probe) & (TreeOpenSlots - 1u);
        uint k = uiTreeOpenKey[at];
        if (k == key || k == 0u) return at;
    }
    return TreeNone;
}
public bool ui2dTreeIsOpen(uint key)
{
    uint at = treeSlotOf(key);
    return at != TreeNone && uiTreeOpenKey[at] == key && uiTreeOpenValue[at] == 1u;
}
/// Opens (1) or folds (2) the item with `key`, by one thread at a time.
void treeSetOpen(uint key, uint value)
{
    uint at = treeSlotOf(key);
    if (at == TreeNone) return;
    uiTreeOpenKey[at] = key;
    uiTreeOpenValue[at] = value;
    uiTreeSt[TreeStDirty] = 1u;
}

/// Starts editing the name of the item with `key` in its row (its name to start from); Enter raises TreeRenamed.
public void ui2dTreeRename(uint key)
{
    uint count = uiTreeSt[TreeStCount];
    for (uint i = 0u; i < count; i++) {
        TreeItem t = uiTreeItems[i];
        if (t.key != key) continue;
        uint n = 0u;
        for (uint w = 0u; w < 12u; w++) uiTreeRename[w] = 0u;
        while (n < TreeNameChars && treeItemChar(t, n) != 0u) { treeListPut(1u, n, treeItemChar(t, n)); n++; }
        uiTreeSt[TreeStRenaming] = key;
        uiTreeSt[TreeStRenameLength] = n;
        uiTreeSt[TreeStFocus] = 1u;
        uiTreeSt[TreeStSelected] = key;
        return;
    }
}
/// Whether the tree has the keys (it was clicked last, or a rename is under way).
public bool ui2dTreeTyping() { return uiTreeSt[TreeStFocus] != 0u; }
/// Takes the keys from the tree (something else has them now), and a rename under way with them, unsaid.
public void ui2dTreeLetGo()
{
    uiTreeSt[TreeStFocus] = 0u;
    uiTreeSt[TreeStRenaming] = 0u;
}
/// Where the pointer is this frame, in the space of the tree the tree's node is on (where its laid places are).
public float2 ui2dTreePointerAt() { return uiTreePointer[0]; }
/// The key of the item selected (0: none).
public uint ui2dTreeSelected() { return uiTreeSt[TreeStSelected]; }

/// What a key types (US layout), 0 for none.
uint treeChar(uint code, bool shift)
{
    if (code >= KeyA && code <= KeyZ) return (shift ? 65u : 97u) + code - KeyA;
    if (code >= Key1 && code <= Key1 + 9u) {
        uint digit = code == Key1 + 9u ? 48u : 49u + code - Key1;
        if (!shift) return digit;
        uint symbols[10] = { 33u, 64u, 35u, 36u, 37u, 94u, 38u, 42u, 40u, 41u };
        return symbols[code - Key1];
    }
    if (code == KeySpace) return 32u;
    if (code == 45u) return shift ? 95u : 45u;   // - _
    if (code == 46u) return shift ? 43u : 61u;   // = +
    if (code == 47u) return shift ? 123u : 91u;  // [ {
    if (code == 48u) return shift ? 125u : 93u;  // ] }
    if (code == 51u) return shift ? 58u : 59u;   // ; :
    if (code == 54u) return shift ? 60u : 44u;   // , <
    if (code == 55u) return shift ? 62u : 46u;   // . >
    if (code == 56u) return shift ? 63u : 47u;   // / ?
    return 0u;
}

/// The item's place shown at `i` in the window, or TreeNone.
uint treeShownAt(uint i) { return i < uiTreeSt[TreeStShown] ? uiTreeShown[i] : TreeNone; }

/// The place among the shown items of the item with `key`, or TreeNone.
uint treeShownIndexOf(uint key)
{
    uint n = uiTreeSt[TreeStShown];
    for (uint i = 0u; i < n; i++) if (uiTreeItems[uiTreeShown[i]].key == key) return i;
    return TreeNone;
}

float4 treeUnpack(uint c)
{
    return float4(float(c & 0xFFu), float((c >> 8u) & 0xFFu), float((c >> 16u) & 0xFFu), float(c >> 24u)) / 255.0;
}

// ── Building ────────────────────────────────────────────────────────────────
// Once, for the tree's node: the filter's line and the rows (each its indent, arrow and words).
system ui2d_tree_build
    each entity e (in TreeRoot t)
{
    if (uiTreeSt[TreeStBuilt] != 0u) return;
    uiTreeSt[TreeStBuilt] = 1u;
    uiTreeSt[TreeStRevision] = 0xFFFFFFFFu;
    uiTreeSt[TreeStRoot] = e.id;
    uint rank = get<UiNode>(e).paintRank;
    uint order = t.order;

    let search = spawn;
    add child search to e;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to search;
    add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeAccent)) to search;
    add TreeSearch to search;
    add DrawOrder(order + 2u) to search;

    for (uint i = 0u; i < TreeShownRows; i++) {
        let row = spawn;
        add child row to e;
        add UiNode(box: uiCentred(float2(16.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: rank + 1u, flags: UiFlagTakesInput | UiFlagHidden) to row;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 2.0, rowSpacing: 0.0, skew: 0.0) to row;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 3.0) to row;
        add UiTakesInput to row;
        add TreeRow(slot: i, item: TreeNone) to row;
        add DrawOrder(order + 1u) to row;

        let indent = spawn;
        add child indent to row;
        add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to indent;
        add TreeIndent(slot: i) to indent;

        let arrow = spawn;
        add child arrow to row;
        add UiNode(box: uiCentred(float2(t.em, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: rank + 2u, flags: UiFlagTakesInput | UiFlagHidden) to arrow;
        add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeTextDim)) to arrow;
        add UiTakesInput to arrow;
        add TreeArrow(slot: i) to arrow;
        add DrawOrder(order + 2u) to arrow;

        let words = spawn;
        add child words to row;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to words;
        add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeText)) to words;
        add TreeWords(slot: i) to words;
        add DrawOrder(order + 2u) to words;
    }
}

// ── Pointer ─────────────────────────────────────────────────────────────────
// Whether the pointer is over the tree this frame (its node or a row: they take input, so ui2d hovers the topmost).
system ui2d_tree_hover
    after ui2d_widget_win
    each entity e (in UiNode n) with UiHovered
{
    if (has<TreeRoot>(e) || has<TreeRow>(e) || has<TreeArrow>(e)) uiTreeSt[TreeStHovered] = 1u;
}

// A click on a row or its arrow.
system ui2d_tree_click
    after ui2d_widget_apply, ui2d_tree_hover
    each event c of UiClick
{
    bool arrow = has<TreeArrow>(c.target);
    if (!arrow && !has<TreeRow>(c.target)) return;
    Entity row = arrow ? parentOf(c.target) : c.target;
    uint item = get<TreeRow>(row).item;
    if (item == TreeNone || item >= uiTreeSt[TreeStCount]) return;
    TreeItem t = uiTreeItems[item];
    uiTreeSt[TreeStFocus] = 1u;
    if (uiTreeSt[TreeStRenaming] != t.key) uiTreeSt[TreeStRenaming] = 0u;
    uiTreeSt[TreeStSelected] = t.key;
    bool folds = (t.flags & TreeBranch) != 0u && uiTreeSt[TreeStFilter] == 0u
        && (arrow || (t.flags & TreePickable) == 0u) && (c.button & 1u) != 0u;
    if (folds) treeSetOpen(t.key, ui2dTreeIsOpen(t.key) ? 2u : 1u);
    if (!arrow) emit TreeChosen(tree: treeRoot(), item: item, key: t.key, buttons: c.button);
}

// ── Keys and the wheel ──────────────────────────────────────────────────────
public system ui2d_tree_keys
    after ui2d_tree_click, input_ingest
    once
{
    if (uiTreeSt[TreeStBuilt] == 0u) return;
    uint input = input_ingest.state[0];
    bool hovered = uiTreeSt[TreeStHovered] != 0u;
    uiTreeSt[TreeStHovered] = 0u;
    if (input == 0u || !has<Pointer>(input - 1u) || !has<KeyBits>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    uint owner = get<UiNode>(treeRoot()).owner;
    uiTreePointer[0] = owner < UiMostTrees && owner < uiTrees.count ? uiTrees[owner].origin.zw : p.at;
    if (hovered && p.wheel != 0) uiTreeScroll[0] -= float(p.wheel) * 3.0;
    // A press off the tree lets go of the keys (and of a rename, unsaid).
    if (p.pressed != 0u && !hovered) {
        uiTreeSt[TreeStFocus] = 0u;
        uiTreeSt[TreeStRenaming] = 0u;
    }
    if (uiTreeSt[TreeStFocus] == 0u) return;
    KeyBits k = get<KeyBits>(input - 1u);
    bool shift = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift);
    bool ctrl = keyHeld(k, KeyLeftCtrl) || keyHeld(k, KeyRightCtrl) || keyHeld(k, KeyLeftAlt) || keyHeld(k, KeyRightAlt);
    uint renaming = uiTreeSt[TreeStRenaming];
    uint which = renaming != 0u ? 1u : 0u;
    uint length = renaming != 0u ? uiTreeSt[TreeStRenameLength] : uiTreeSt[TreeStFilter];

    if (keyPressed(k, KeyEscape)) {
        if (renaming != 0u) uiTreeSt[TreeStRenaming] = 0u;
        else if (length > 0u) { uiTreeSt[TreeStFilter] = 0u; uiTreeSt[TreeStDirty] = 1u; uiTreeSt[TreeStFollow] = 1u; }
        else uiTreeSt[TreeStFocus] = 0u;
        return;
    }
    if (keyPressed(k, KeyBackspace) && length > 0u) {
        length--;
        treeListPut(which, length, 0u);
    }
    if (!ctrl) {
        for (uint code = KeyA; code <= 56u && length < TreeNameChars; code++) {
            if (!keyPressed(k, code)) continue;
            uint c = treeChar(code, shift);
            if (c == 0u || (which == 0u && length >= 40u)) continue;
            treeListPut(which, length, which == 0u ? treeLower(c) : c);
            length++;
        }
    }
    if (renaming != 0u) {
        uiTreeSt[TreeStRenameLength] = length;
        if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter)) {
            uiTreeSt[TreeStRenaming] = 0u;
            uint count = uiTreeSt[TreeStCount];
            for (uint i = 0u; i < count; i++) {
                if (uiTreeItems[i].key != renaming) continue;
                uint4 w0 = uint4(uiTreeRename[0], uiTreeRename[1], uiTreeRename[2], uiTreeRename[3]);
                uint4 w1 = uint4(uiTreeRename[4], uiTreeRename[5], uiTreeRename[6], uiTreeRename[7]);
                uint4 w2 = uint4(uiTreeRename[8], uiTreeRename[9], uiTreeRename[10], uiTreeRename[11]);
                emit TreeRenamed(tree: treeRoot(), item: i, key: renaming, name0: w0, name1: w1, name2: w2);
                break;
            }
        }
        return;
    }
    if (length != uiTreeSt[TreeStFilter]) {
        uiTreeSt[TreeStFilter] = length;
        uiTreeSt[TreeStDirty] = 1u;
        uiTreeSt[TreeStFollow] = 1u;
    }

    // Moving through what shows.
    uint at = uiTreeSt[TreeStSelectedShown];
    uint shownCount = uiTreeSt[TreeStShown];
    if (shownCount == 0u) return;
    uint item = at != TreeNone ? uiTreeShown[at] : TreeNone;
    uint to = TreeNone;
    if (keyPressed(k, KeyDown)) to = at == TreeNone ? 0u : min(at + 1u, shownCount - 1u);
    if (keyPressed(k, KeyUp)) to = at == TreeNone ? 0u : (at > 0u ? at - 1u : 0u);
    if (keyPressed(k, KeyPageDown)) to = at == TreeNone ? 0u : min(at + uiTreeSt[TreeStFits], shownCount - 1u);
    if (keyPressed(k, KeyPageUp)) to = at == TreeNone ? 0u : at - min(at, uiTreeSt[TreeStFits]);
    if (keyPressed(k, KeyHome)) to = 0u;
    if (keyPressed(k, KeyEnd)) to = shownCount - 1u;
    if (item != TreeNone) {
        TreeItem t = uiTreeItems[item];
        bool branch = (t.flags & TreeBranch) != 0u && uiTreeSt[TreeStFilter] == 0u;
        if (keyPressed(k, KeyRight) && branch) {
            if (!ui2dTreeIsOpen(t.key)) treeSetOpen(t.key, 1u);
            else to = min(at + 1u, shownCount - 1u);
        }
        if (keyPressed(k, KeyLeft)) {
            if (branch && ui2dTreeIsOpen(t.key)) treeSetOpen(t.key, 2u);
            else if (t.parent != TreeNone && t.parent < uiTreeSt[TreeStCount]) {
                uiTreeSt[TreeStSelected] = uiTreeItems[t.parent].key;
                uiTreeSt[TreeStFollow] = 1u;
            }
        }
        if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter))
            emit TreeChosen(tree: treeRoot(), item: item, key: t.key, buttons: 1u);
    }
    if (to != TreeNone) {
        uiTreeSt[TreeStSelected] = uiTreeItems[uiTreeShown[to]].key;
        uiTreeSt[TreeStFollow] = 1u;
    }
}

// ── A new list ──────────────────────────────────────────────────────────────
// When the app's revision moves on: the new count, what shows to be worked out again, and the arrivals to take.
system ui2d_tree_take
    after ui2d_tree_keys
    once
{
    Entity r = treeRoot();
    if (uiTreeSt[TreeStBuilt] == 0u || !has<TreeRoot>(r)) return;
    TreeRoot t = get<TreeRoot>(r);
    uiTreeSt[TreeStArrive] = 0u;
    if (t.revision == uiTreeSt[TreeStRevision]) return;
    uiTreeSt[TreeStRevision] = t.revision;
    uiTreeSt[TreeStCount] = min(t.count, TreeMostItems);
    uiTreeSt[TreeStArrive] = 1u;
    uiTreeSt[TreeStDirty] = 1u;
}

// Arrivals, by one thread (only the frame a new list comes): an item sent with TreeReveal opens; one sent with
// TreeCurrent, when it is another than the last list's, is selected and followed into view.
system ui2d_tree_arrive
    after ui2d_tree_take
    when uiTreeSt[TreeStArrive] != 0u
    once
{
    uint count = uiTreeSt[TreeStCount];
    for (uint i = 0u; i < count; i++) {
        TreeItem t = uiTreeItems[i];
        if ((t.flags & TreeReveal) != 0u) treeSetOpen(t.key, 1u);
        if ((t.flags & TreeCurrent) != 0u && t.key != uiTreeSt[TreeStCurrent]) {
            uiTreeSt[TreeStCurrent] = t.key;
            uiTreeSt[TreeStSelected] = t.key;
            uiTreeSt[TreeStFollow] = 1u;
        }
    }
}

// ── What shows ──────────────────────────────────────────────────────────────
// Each item's depth, and while a filter is typed whether it is kept: an item whose name holds the filter keeps itself
// and every item above it.
system ui2d_tree_match
    after ui2d_tree_arrive
    when uiTreeSt[TreeStDirty] != 0u
    groups (uiTreeSt[TreeStCount] + 255u) / 256u of 256
{
    uint i = _wg.x * 256u + _gid.x;
    uint count = uiTreeSt[TreeStCount];
    if (i >= count) return;
    TreeItem t = uiTreeItems[i];
    uint d = 0u;
    for (uint p = t.parent; p != TreeNone && p < count && d < 64u; p = uiTreeItems[p].parent) d++;
    uiTreeDepth[i] = d;
    uint n = uiTreeSt[TreeStFilter];
    if (n == 0u) return;
    uint length = 0u;
    while (length < TreeNameChars && treeItemChar(t, length) != 0u) length++;
    bool holds = false;
    for (uint s = 0u; s + n <= length && !holds; s++) {
        bool same = true;
        for (uint j = 0u; j < n && same; j++) same = treeLower(treeItemChar(t, s + j)) == treeListChar(0u, j);
        holds = same;
    }
    if (!holds) return;
    // Every thread writes the same 1, so the races don't matter; one that finds an item above already kept stops.
    for (uint p = i; p != TreeNone && p < count; p = uiTreeItems[p].parent) {
        if (p != i && uiTreeKeep[p] == 1u) break;
        uiTreeKeep[p] = 1u;
    }
}

// Whether each item shows: kept by the filter, or every branch above it open.
system ui2d_tree_visible
    after ui2d_tree_match
    when uiTreeSt[TreeStDirty] != 0u
    groups (uiTreeSt[TreeStCount] + 255u) / 256u of 256
{
    uint i = _wg.x * 256u + _gid.x;
    uint count = uiTreeSt[TreeStCount];
    if (i >= count) return;
    bool shows = true;
    if (uiTreeSt[TreeStFilter] != 0u) {
        shows = uiTreeKeep[i] != 0u;
    } else {
        for (uint p = uiTreeItems[i].parent; p != TreeNone && p < count && shows; p = uiTreeItems[p].parent)
            shows = ui2dTreeIsOpen(uiTreeItems[p].key);
    }
    uiTreeFlag[i] = shows ? 1u : 0u;
}

// The shown items packed in order: each of 256 threads counts its run of items, a scan places the runs.
system ui2d_tree_pack
    after ui2d_tree_visible
    when uiTreeSt[TreeStDirty] != 0u
    groups 1 of 256
{
    groupshared uint runs[256];
    uint lane = _gid.x;
    uint count = uiTreeSt[TreeStCount];
    uint per = (count + 255u) / 256u;
    uint from = lane * per, to = min(from + per, count);
    uint mine = 0u;
    for (uint i = from; i < to; i++) mine += uiTreeFlag[i];
    runs[lane] = mine;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = lane >= step ? runs[lane - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        runs[lane] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint at = runs[lane] - mine;
    for (uint i = from; i < to; i++) {
        if (uiTreeFlag[i] != 0u) uiTreeShown[at++] = i;
        uiTreeKeep[i] = 0u;
    }
    if (lane == 255u) uiTreeSt[TreeStShown] = runs[255];
}

// ── The window ──────────────────────────────────────────────────────────────
// How many rows fit the tree's node, the scroll kept in reach, the selection followed into view when asked.
system ui2d_tree_window
    after ui2d_tree_pack
    once
{
    Entity r = treeRoot();
    if (uiTreeSt[TreeStBuilt] == 0u || !has<TreeRoot>(r) || !has<UiLaid>(r)) return;
    uiTreeSt[TreeStDirty] = 0u;
    TreeRoot t = get<TreeRoot>(r);
    UiLaid l = get<UiLaid>(r);
    UiContainer c = get<UiContainer>(r);
    float searchH = uiTreeSt[TreeStFilter] != 0u ? textHeight(t.em) + c.spacing : 0.0;
    float room = (l.box.w - l.box.y) - 2.0 * c.padding - searchH;
    uint fits = min(uint(max(room, 0.0) / max(t.rowHeight + c.spacing, 1.0)), TreeShownRows);
    uiTreeSt[TreeStFits] = fits;
    uint shownCount = uiTreeSt[TreeStShown];
    uint at = treeShownIndexOf(uiTreeSt[TreeStSelected]);
    uiTreeSt[TreeStSelectedShown] = at;
    float top = uiTreeScroll[0];
    if (uiTreeSt[TreeStFollow] != 0u && at != TreeNone) {
        if (float(at) < top) top = float(at);
        if (float(at) >= top + float(fits)) top = float(at + 1u) - float(fits);
    }
    uiTreeSt[TreeStFollow] = 0u;
    uiTreeScroll[0] = clamp(floor(top), 0.0, float(shownCount > fits ? shownCount - fits : 0u));
}

// Each row bound to the item it shows: hidden past the end, its fill by selection and hover.
system ui2d_tree_rows
    after ui2d_tree_window, ui2d_theme_take
    each entity e (inout TreeRow r, inout UiFill f, inout UiNode n)
{
    uint i = uint(uiTreeScroll[0]) + r.slot;
    bool shows = r.slot < uiTreeSt[TreeStFits] && !treeOff();
    r.item = shows ? treeShownAt(i) : TreeNone;
    shows = r.item != TreeNone;
    n.flags = shows ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    TreeRoot t = get<TreeRoot>(treeRoot());
    n.box = uiCentred(float2(16.0, t.rowHeight));
    if (!shows) return;
    uint key = uiTreeItems[r.item].key;
    bool picked = key == uiTreeSt[TreeStSelected];
    float4 c = float4(0.0, 0.0, 0.0, 0.0);
    if (picked) c = uiColour(uiTreeSt[TreeStFocus] != 0u ? UiThemeLit : UiThemeButton);
    else if (has<UiHovered>(e) || has<UiHovered>(childAt(e, 1u))) c = uiColour(UiThemeHover) * float4(1.0, 1.0, 1.0, 0.6);
    if (picked && uiTreeSt[TreeStRenaming] == key) c = uiColour(UiThemeInset);
    f.colour = c;
}

system ui2d_tree_indents
    after ui2d_tree_rows
    each entity e (in TreeIndent d, inout UiNode n)
{
    Entity row = parentOf(e);
    uint item = get<TreeRow>(row).item;
    n.flags = UiFlagHidden;
    if (item == TreeNone) return;
    TreeRoot t = get<TreeRoot>(treeRoot());
    float w = float(uiTreeDepth[item]) * t.indent + 2.0;
    n.box = uiCentred(float2(w, 1.0));
    n.flags = 0u;
}

system ui2d_tree_arrows
    after ui2d_tree_rows
    each entity e (in TreeArrow a, inout TextLine line, inout UiNode n)
{
    Entity row = parentOf(e);
    uint item = get<TreeRow>(row).item;
    textClear(line);
    n.flags = UiFlagTakesInput | UiFlagHidden;
    if (item == TreeNone) return;
    TreeRoot t = get<TreeRoot>(treeRoot());
    TreeItem it = uiTreeItems[item];
    if ((it.flags & TreeBranch) != 0u) {
        bool open = uiTreeSt[TreeStFilter] != 0u || ui2dTreeIsOpen(it.key);
        textPut(line, open ? 118u : 62u);   // v >
    }
    line.size = t.em;
    line.colour = has<UiHovered>(e) ? uiColour(UiThemeText) : uiColour(UiThemeTextDim);
    n.box = uiCentred(float2(t.em, t.rowHeight));
    n.flags = UiFlagTakesInput;
}

// A row's words: the item's name (or the name being typed, with a caret), cut to the row's room.
system ui2d_tree_words
    after ui2d_tree_rows
    each entity e (in TreeWords w, inout TextLine line, inout UiNode n)
{
    Entity row = parentOf(e);
    uint item = get<TreeRow>(row).item;
    textClear(line);
    n.flags = UiFlagHidden;
    if (item == TreeNone) return;
    TreeRoot t = get<TreeRoot>(treeRoot());
    TreeItem it = uiTreeItems[item];
    line.size = t.em;
    UiLaid rl = get<UiLaid>(treeRoot());
    float room = (rl.box.z - rl.box.x) - float(uiTreeDepth[item]) * t.indent - t.em - 16.0;
    float scale = t.em / TextEm;
    float pen = 0.0;
    bool renaming = uiTreeSt[TreeStRenaming] == it.key;
    uint length = renaming ? uiTreeSt[TreeStRenameLength] : TreeNameChars;
    for (uint i = 0u; i < length; i++) {
        uint c = renaming ? treeListChar(1u, i) : treeItemChar(it, i);
        if (c == 0u) break;
        float step = textAdvanceOf(c, 0u) * scale;
        if (pen + step > room - 8.0 && !renaming) { textPut(line, 46u); textPut(line, 46u); break; }
        pen += step;
        textPut(line, c);
    }
    if (renaming) textPut(line, 95u);   // the caret
    bool picked = it.key == uiTreeSt[TreeStSelected] && uiTreeSt[TreeStFocus] != 0u && !renaming;
    line.colour = picked ? uiColour(UiThemeTextLit) : it.colour != 0u ? treeUnpack(it.colour) : uiColour(UiThemeText);
    n.box = uiTextBox(line);
    n.flags = 0u;
}

// The filter's line: what is typed, shown while there is any.
system ui2d_tree_search
    after ui2d_tree_window
    each entity e (inout TextLine line, inout UiNode n) with TreeSearch
{
    textClear(line);
    uint length = uiTreeSt[TreeStFilter];
    n.flags = UiFlagHidden;
    if (length == 0u || treeOff()) return;
    uint4 label = uint4(0x646E6946u, 0x0000203Au, 0u, 0u);   // "Find: "
    for (uint i = 0u; i < 6u; i++) textPut(line, (label[i >> 2u] >> ((i & 3u) * 8u)) & 0xFFu);
    for (uint i = 0u; i < length; i++) textPut(line, treeListChar(0u, i));
    line.size = get<TreeRoot>(treeRoot()).em;
    line.colour = uiColour(uiTreeSt[TreeStShown] == 0u ? UiThemeBad : UiThemeAccent);
    n.box = uiTextBox(line);
    n.flags = 0u;
}
