module ui.ui2d_tree;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.text;

// A virtualised tree view on ui2d (a solution explorer, an outline, a world's entities). The app places a node wearing
// `TreeRoot` (a vertical container that stretches its children across), says which of the world's TreeMostTrees trees
// it is (`which`, each its own), fills its part of the `uiTreeItems` pool (from ui2dTreeItemAt(which, 0)) with its
// items in pre-order, each naming its parent's place, then sets TreeRoot.count and bumps TreeRoot.revision. Everything
// else is the GPU's: which branches are open (kept by each item's key across revisions, so a list sent again keeps its
// folds), which rows show (an item shows when every branch above it is open; while a filter is typed, when its name
// holds the filter or it is above one that does), the scroll, the selection, and the keys. Only TreeShownRows row
// entities exist a tree: they bind to the window of shown items each frame, so a 4,096-item tree costs its visible rows.
//
// A click on a row selects it and raises TreeChosen (buttons: 1 left, 2 right, 4 middle); a left click on a branch
// that isn't TreePickable folds or opens it, and its arrow always does. The wheel over the tree scrolls it. A click
// gives the tree the keys (a press anywhere else takes them away): Up and Down move the selection, Right opens a
// branch, Left folds it or goes to the item above, Enter raises TreeChosen, typed characters filter (speed search:
// Backspace takes one off, Escape clears it, then lets go of the keys). ui2dTreeRename(tree, key) puts an item's name
// in its row to edit, the whole name chosen (the first key typed, or Backspace, replaces it): typing changes it, Enter
// raises TreeRenamed with the new name, Escape cancels.
//
// An item sent with TreeReveal opens itself when it arrives (the branches holding what the app has open); one sent
// with TreeCurrent becomes the selection and is scrolled into view when it arrives, unless it was the current one
// already (a list sent again for another reason leaves the selection where the user put it). One sent with TreeRename
// (a row the app just made) is selected, followed and its name edited, as ui2dTreeRename would, when it arrives.
//
// A list too long to send whole is paged (TreeRoot.paged): the app works out itself what shows, and fills in only a page
// of it: `count` rows from place `first` among the `total` that show, each naming its parent by place, its depth from
// TreeDepthShift up. It reads what the page has to follow
// back from the tree: the row at the top (ui2dTreeTop, ui2dTreeFits), the folds (ui2dTreeFolds counts their changes,
// ui2dTreeOpenKey gives them), the filter (ui2dTreeFilterWord) and the selection. Until a page comes that holds the
// top, the rows stay at the page's edge; a key that moves the selection off the page selects there when it comes, and
// `seekKey`'s place (`seekPlace`, + 1) says where a selection off the page is.

public const uint TreeMostItems = 4096u;
public const uint TreeMostTrees = 6u;
// Every tree's together (pool rows want plain numbers): items, open-set slots, state words (and the one past them), name words.
const uint TreeAllItems = 24576u;
const uint TreeAllOpen = 49152u;
const uint TreeAllSt = 145u;
const uint TreeAllNames = 72u;
public const uint TreeShownRows = 64u;
public const uint TreeOpenSlots = 8192u;       // a tree's open set: a hash of keys, twice the items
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
/// without folding it (a stack that opens, a file); select it and edit its name when it arrives.
public const uint TreeBranch = 1u, TreeReveal = 2u, TreeCurrent = 4u, TreePickable = 8u, TreeRename = 32u;
/// Its name is dimmed (a parent shown for what is under it).
public const uint TreeDimmed = 16u;
/// A paged tree's item says how deep it sits from this bit of its flags up.
public const uint TreeDepthShift = 16u;

/// Every tree's items, in pre-order: tree `which`'s TreeRoot.count of them from ui2dTreeItemAt(which, 0).
public pool Buffer uiTreeItems[1] { type: TreeItem, rows: TreeAllItems };

/// A tree's node: which of the world's trees it is (below TreeMostTrees, each its own), how tall a row is, how far a
/// level indents, the text's em, how many items it holds, a revision the app bumps whenever it changes them, and the
/// draw order of its rows. A paged one (1; 2 while the app keeps the tree
/// to some of its items, as the filter does: every branch is open and none folds) holds a page: its first row's place, how many rows there are in all, and
/// where the item with seekKey sits (its place + 1; 0: it doesn't show).
public component TreeRoot {
    uint which = 0u;
    float rowHeight = 22.0;
    float indent = 14.0;
    float em = 13.0;
    uint count = 0u;
    uint revision = 0u;
    uint order = 10u;
    uint paged = 0u;
    uint first = 0u;
    uint total = 0u;
    uint seekKey = 0u;
    uint seekPlace = 0u;
}

/// A row picked: the tree, the item's place in it, its key, and the buttons (1 left, 2 right, 4 middle; Enter is left).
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

/// A row: which of its tree's TreeShownRows it is, and the item it shows this frame (TreeNone: none). A row is its
/// tree node's child; its indent, arrow and words are the row's.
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

// A tree's uiTreeSt slots (TreeStWords of them a tree; the last word past every tree's says one is dirty).
const uint TreeStBuilt = 0u, TreeStRevision = 1u, TreeStCount = 2u, TreeStShown = 3u, TreeStSelected = 4u,
    TreeStFocus = 5u, TreeStFilter = 6u, TreeStRenaming = 7u, TreeStRenameLength = 8u, TreeStFits = 9u,
    TreeStDirty = 10u, TreeStArrive = 11u, TreeStFollow = 12u, TreeStHovered = 13u, TreeStSelectedShown = 14u, TreeStRoot = 15u,
    TreeStCurrent = 16u, TreeStPaged = 17u, TreeStFirst = 18u, TreeStSeekKey = 19u, TreeStSeekPlace = 20u, TreeStWant = 21u,
    TreeStFolds = 22u, TreeStRenameWhole = 23u, TreeStWords = 24u;
const uint TreeAnyDirty = 144u;  // TreeStWords * TreeMostTrees

// The trees' state, in pools so the helpers (plain functions) read it as the systems do, each tree's part at its
// `which`. uiTreeSt holds TreeSt*.
pool Buffer uiTreeSt[1] { type: uint, rows: TreeAllSt };
pool Buffer uiTreeScroll[1] { type: float, rows: TreeMostTrees };
pool Buffer uiTreePointer[1] { type: float2, rows: TreeMostTrees };   // the pointer in each tree's space, this frame
pool Buffer uiTreeOpenKey[1] { type: uint, rows: TreeAllOpen };     // the open sets: keys, 0 an empty slot
pool Buffer uiTreeOpenValue[1] { type: uint, rows: TreeAllOpen };   // 1 open, 2 folded
pool Buffer uiTreeKeep[1] { type: uint, rows: TreeAllItems };        // 1 while a filter keeps the item
pool Buffer uiTreeFlag[1] { type: uint, rows: TreeAllItems };        // 1 when it shows
pool Buffer uiTreeDepth[1] { type: uint, rows: TreeAllItems };
pool Buffer uiTreeShown[1] { type: uint, rows: TreeAllItems };       // the items that show, in order
pool Buffer uiTreeFilter[1] { type: uint, rows: TreeAllNames };   // what is typed, lower case, TreeStFilter characters
pool Buffer uiTreeRename[1] { type: uint, rows: TreeAllNames };   // the name being typed, TreeStRenameLength characters

/// Where tree `which`'s item `i` sits in uiTreeItems.
public uint ui2dTreeItemAt(uint which, uint i) { return which * TreeMostItems + i; }

/// Tree `w`'s state word `s`.
uint treeSt(uint w, uint s) { return uiTreeSt[w * TreeStWords + s]; }
void treeSetSt(uint w, uint s, uint v) { uiTreeSt[w * TreeStWords + s] = v; }
/// Tree `w`'s item `i`.
TreeItem treeItem(uint w, uint i) { return uiTreeItems[w * TreeMostItems + i]; }
/// The tree a tree's node is (TreeMostTrees for a node that isn't one).
uint treeWhichOf(Entity root) { return has<TreeRoot>(root) ? min(get<TreeRoot>(root).which, TreeMostTrees) : TreeMostTrees; }

/// Tree `w`'s node.
Entity treeRoot(uint w) { return entityOf(treeSt(w, TreeStRoot)); }

/// Whether tree `w`'s node is hidden (a dock tab behind, say): its rows are then too.
bool treeOff(uint w) { return !has<UiNode>(treeRoot(w)) || (get<UiNode>(treeRoot(w)).flags & UiFlagHidden) != 0u; }

/// What shows of tree `w` has to be worked out again: by the app when it is paged.
void treeDirty(uint w)
{
    if (treeSt(w, TreeStPaged) != 0u) return;
    treeSetSt(w, TreeStDirty, 1u);
    uiTreeSt[TreeAnyDirty] = 1u;
}

// ── Helpers ─────────────────────────────────────────────────────────────────
uint treeCharOf(uint4 a, uint4 b, uint4 c, uint i)
{
    uint4 w = i < 16u ? a : i < 32u ? b : c;
    return (w[(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu;
}
uint treeItemChar(TreeItem t, uint i) { return treeCharOf(t.name0, t.name1, t.name2, i); }
uint treeLower(uint c) { return c >= 65u && c <= 90u ? c + 32u : c; }
uint treeListChar(uint w, uint which, uint i)
{
    uint at = w * 12u + (i >> 2u);
    uint word = which == 0u ? uiTreeFilter[at] : uiTreeRename[at];
    return (word >> ((i & 3u) * 8u)) & 0xFFu;
}
void treeListPut(uint w, uint which, uint i, uint c)
{
    uint at = w * 12u + (i >> 2u);
    uint shift = (i & 3u) * 8u;
    uint mask = ~(0xFFu << shift);
    if (which == 0u) uiTreeFilter[at] = (uiTreeFilter[at] & mask) | (c << shift);
    else uiTreeRename[at] = (uiTreeRename[at] & mask) | (c << shift);
}

/// Where key `key` sits in tree `w`'s open set, or the empty slot it would take (TreeNone: full).
uint treeSlotOf(uint w, uint key)
{
    uint h = (key * 2654435761u) & (TreeOpenSlots - 1u);
    uint base = w * TreeOpenSlots;
    for (uint probe = 0u; probe < TreeOpenSlots; probe++) {
        uint at = base + ((h + probe) & (TreeOpenSlots - 1u));
        uint k = uiTreeOpenKey[at];
        if (k == key || k == 0u) return at;
    }
    return TreeNone;
}
bool treeIsOpen(uint w, uint key)
{
    uint at = treeSlotOf(w, key);
    return at != TreeNone && uiTreeOpenKey[at] == key && uiTreeOpenValue[at] == 1u;
}
/// Whether the item with `key` is open in `tree`.
public bool ui2dTreeIsOpen(Entity tree, uint key) { uint w = treeWhichOf(tree); return w < TreeMostTrees && treeIsOpen(w, key); }
/// Opens (1) or folds (2) the item with `key` in tree `w`, by one thread at a time.
void treeSetOpen(uint w, uint key, uint value)
{
    uint at = treeSlotOf(w, key);
    if (at == TreeNone) return;
    if (uiTreeOpenKey[at] != key || uiTreeOpenValue[at] != value) treeSetSt(w, TreeStFolds, treeSt(w, TreeStFolds) + 1u);
    uiTreeOpenKey[at] = key;
    uiTreeOpenValue[at] = value;
    treeDirty(w);
}

/// A paged tree's row chosen here: when its app sends it back as the current one, some frames on, the selection stays
/// wherever it was moved meanwhile.
void treeChose(uint w, uint key) { if (treeSt(w, TreeStPaged) != 0u) treeSetSt(w, TreeStCurrent, key); }

/// Whether tree `w` is kept to some of its items (its filter, or the app's own): its branches are all open.
bool treeKept(uint w) { return treeSt(w, TreeStFilter) != 0u || treeSt(w, TreeStPaged) == 2u; }

// What the app of a paged tree reads to make its page.
/// Opens the item with `key` in `tree`, by one thread.
public void ui2dTreeOpen(Entity tree, uint key) { uint w = treeWhichOf(tree); if (w < TreeMostTrees && key != 0u) treeSetOpen(w, key, 1u); }
/// How many times a branch of `tree` opened or folded.
public uint ui2dTreeFolds(Entity tree) { uint w = treeWhichOf(tree); return w < TreeMostTrees ? treeSt(w, TreeStFolds) : 0u; }
/// The key in slot `slot` (below TreeOpenSlots) of `tree`'s open set when it is open, else 0.
public uint ui2dTreeOpenKey(Entity tree, uint slot)
{
    uint at = min(treeWhichOf(tree), TreeMostTrees - 1u) * TreeOpenSlots + slot;
    return uiTreeOpenValue[at] == 1u ? uiTreeOpenKey[at] : 0u;
}
/// The place of `tree`'s top row, as scrolled (a page may not hold it yet), and how many rows fit it.
public uint ui2dTreeTop(Entity tree) { return uint(uiTreeScroll[min(treeWhichOf(tree), TreeMostTrees - 1u)]); }
public uint ui2dTreeFits(Entity tree) { uint w = treeWhichOf(tree); return w < TreeMostTrees ? treeSt(w, TreeStFits) : 0u; }
/// How many characters are typed into `tree`'s filter, and its words (12, four characters each, low byte first).
public uint ui2dTreeFilterLength(Entity tree) { uint w = treeWhichOf(tree); return w < TreeMostTrees ? treeSt(w, TreeStFilter) : 0u; }
public uint ui2dTreeFilterWord(Entity tree, uint k) { return uiTreeFilter[min(treeWhichOf(tree), TreeMostTrees - 1u) * 12u + min(k, 11u)]; }

/// Item `item` of `tree` (its place, as TreeChosen and TreeRenamed give it).
public TreeItem ui2dTreeItemOf(Entity tree, uint item)
{
    uint w = treeWhichOf(tree);
    return uiTreeItems[min(w, TreeMostTrees - 1u) * TreeMostItems + min(item, TreeMostItems - 1u)];
}

/// Starts editing the name of `tree`'s item with `key` in its row (its name to start from); Enter raises TreeRenamed.
public void ui2dTreeRename(Entity tree, uint key)
{
    uint w = treeWhichOf(tree);
    if (w >= TreeMostTrees) return;
    uint count = treeSt(w, TreeStCount);
    for (uint i = 0u; i < count; i++) {
        TreeItem t = treeItem(w, i);
        if (t.key != key) continue;
        treeRenameItem(w, t);
        return;
    }
}
/// Tree `w`'s item `t` selected, its name in its row to edit, the whole of it chosen.
void treeRenameItem(uint w, TreeItem t)
{
    uint n = 0u;
    for (uint k = 0u; k < 12u; k++) uiTreeRename[w * 12u + k] = 0u;
    while (n < TreeNameChars && treeItemChar(t, n) != 0u) { treeListPut(w, 1u, n, treeItemChar(t, n)); n++; }
    treeSetSt(w, TreeStRenaming, t.key);
    treeSetSt(w, TreeStRenameLength, n);
    treeSetSt(w, TreeStRenameWhole, 1u);
    treeSetSt(w, TreeStFocus, 1u);
    treeSetSt(w, TreeStSelected, t.key);
}
/// Whether `tree` has the keys (it was clicked last, or a rename is under way).
public bool ui2dTreeTyping(Entity tree) { uint w = treeWhichOf(tree); return w < TreeMostTrees && treeSt(w, TreeStFocus) != 0u; }
/// Whether any tree of the world has the keys.
public bool ui2dTreeAnyTyping()
{
    bool any = false;
    for (uint w = 0u; w < TreeMostTrees; w++) any = any || treeSt(w, TreeStFocus) != 0u;
    return any;
}
/// Takes the keys from `tree` (something else has them now), and a rename under way with them, unsaid.
public void ui2dTreeLetGo(Entity tree)
{
    uint w = treeWhichOf(tree);
    if (w >= TreeMostTrees) return;
    treeSetSt(w, TreeStFocus, 0u);
    treeSetSt(w, TreeStRenaming, 0u);
}
/// Gives `tree` the keys, as a click on it would (a picker opened from a button, typed into at once to filter).
public void ui2dTreeTakeKeys(Entity tree) { uint w = treeWhichOf(tree); if (w < TreeMostTrees) treeSetSt(w, TreeStFocus, 1u); }
/// Where the pointer is this frame, in the space of the tree `tree`'s node is on (where its laid places are).
public float2 ui2dTreePointerAt(Entity tree) { return uiTreePointer[min(treeWhichOf(tree), TreeMostTrees - 1u)]; }
/// The key of `tree`'s item selected (0: none).
public uint ui2dTreeSelected(Entity tree) { uint w = treeWhichOf(tree); return w < TreeMostTrees ? treeSt(w, TreeStSelected) : 0u; }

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

/// Where tree `w`'s item shown at place `i` is in its items, or TreeNone (past the end, or off a paged tree's page).
uint treeShownAt(uint w, uint i)
{
    if (i >= treeSt(w, TreeStShown)) return TreeNone;
    if (treeSt(w, TreeStPaged) == 0u) return uiTreeShown[w * TreeMostItems + i];
    uint first = treeSt(w, TreeStFirst);
    return i >= first && i - first < treeSt(w, TreeStCount) ? i - first : TreeNone;
}

/// The place of tree `w`'s top row: where it is scrolled, held within the page while a paged tree waits for another.
uint treeTop(uint w)
{
    uint top = uint(uiTreeScroll[w]);
    if (treeSt(w, TreeStPaged) == 0u) return top;
    uint first = treeSt(w, TreeStFirst), count = treeSt(w, TreeStCount), fits = treeSt(w, TreeStFits);
    return clamp(top, first, first + (count > fits ? count - fits : 0u));
}

/// How deep tree `w`'s item `i` sits.
uint treeDepthOf(uint w, uint i) { return treeSt(w, TreeStPaged) != 0u ? treeItem(w, i).flags >> TreeDepthShift : uiTreeDepth[w * TreeMostItems + i]; }

/// The place among tree `w`'s shown items of the item with `key`, or TreeNone.
uint treeShownIndexOf(uint w, uint key)
{
    if (treeSt(w, TreeStPaged) != 0u) {
        // A place a key moved to off the page stands for the selection until its page comes.
        if (treeSt(w, TreeStWant) != 0u) return treeSt(w, TreeStWant) - 1u;
        uint count = treeSt(w, TreeStCount);
        for (uint i = 0u; i < count; i++) if (treeItem(w, i).key == key) return treeSt(w, TreeStFirst) + i;
        return key != 0u && key == treeSt(w, TreeStSeekKey) ? treeSt(w, TreeStSeekPlace) - 1u : TreeNone;
    }
    uint n = treeSt(w, TreeStShown);
    for (uint i = 0u; i < n; i++) if (treeItem(w, uiTreeShown[w * TreeMostItems + i]).key == key) return i;
    return TreeNone;
}

float4 treeUnpack(uint c)
{
    return float4(float(c & 0xFFu), float((c >> 8u) & 0xFFu), float((c >> 16u) & 0xFFu), float(c >> 24u)) / 255.0;
}

// ── Building ────────────────────────────────────────────────────────────────
// Once for each tree's node: the filter's line and the rows (each its indent, arrow and words).
system ui2d_tree_build
    each entity e (in TreeRoot t)
{
    uint w = t.which;
    if (w >= TreeMostTrees || treeSt(w, TreeStBuilt) != 0u) return;
    treeSetSt(w, TreeStBuilt, 1u);
    treeSetSt(w, TreeStRevision, 0xFFFFFFFFu);
    treeSetSt(w, TreeStRoot, e.id);
    uint rank = get<UiNode>(e).paintRank;
    uint order = t.order;

    let search = spawn;
    add child search to e;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to search;
    add UiFill(colour: uiColour(UiThemeInset), radius: 4.0, border: uiColour(UiThemeAccent), borderWidth: 1.0) to search;
    add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: UiControlPad, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to search;
    add TreeSearch to search;
    add DrawOrder(order + 1u) to search;
    let typed = spawn;
    add child typed to search;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to typed;
    add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeAccent)) to typed;
    add DrawOrder(order + 2u) to typed;

    for (uint i = 0u; i < TreeShownRows; i++) {
        let row = spawn;
        add child row to e;
        add UiNode(box: uiCentred(float2(16.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: rank + 1u, flags: UiFlagTakesInput | UiFlagHidden) to row;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 3.0, rowSpacing: 0.0, skew: 0.0) to row;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 4.0) to row;
        add UiTakesInput to row;
        add TreeRow(slot: i, item: TreeNone) to row;
        add DrawOrder(order + 1u) to row;

        let indent = spawn;
        add child indent to row;
        add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to indent;
        add TreeIndent(slot: i) to indent;

        let arrow = spawn;
        add child arrow to row;
        add UiNode(box: uiCentred(float2(t.em + 2.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: rank + 2u, flags: UiFlagTakesInput | UiFlagHidden) to arrow;
        add UiGlyph(kind: UiGlyphNone, colour: uiColour(UiThemeTextDim)) to arrow;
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
// Whether the pointer is over a tree this frame (its node or a row: they take input, so ui2d hovers the topmost).
system ui2d_tree_hover
    after ui2d_widget_win
    each entity e (in UiNode n) with UiHovered
{
    Entity root = has<TreeRoot>(e) ? e : has<TreeRow>(e) ? parentOf(e) : has<TreeArrow>(e) ? parentOf(parentOf(e)) : e;
    uint w = treeWhichOf(root);
    if (w < TreeMostTrees) treeSetSt(w, TreeStHovered, 1u);
}

// A click on a row or its arrow.
system ui2d_tree_click
    after ui2d_widget_apply, ui2d_tree_hover
    each event c of UiClick
{
    bool arrow = has<TreeArrow>(c.target);
    if (!arrow && !has<TreeRow>(c.target)) return;
    Entity row = arrow ? parentOf(c.target) : c.target;
    Entity root = parentOf(row);
    uint w = treeWhichOf(root);
    uint item = get<TreeRow>(row).item;
    if (w >= TreeMostTrees || item == TreeNone || item >= treeSt(w, TreeStCount)) return;
    TreeItem t = treeItem(w, item);
    treeSetSt(w, TreeStFocus, 1u);
    if (treeSt(w, TreeStRenaming) != t.key) treeSetSt(w, TreeStRenaming, 0u);
    treeSetSt(w, TreeStSelected, t.key);
    treeSetSt(w, TreeStWant, 0u);
    bool folds = (t.flags & TreeBranch) != 0u && !treeKept(w)
        && (arrow || (t.flags & TreePickable) == 0u) && (c.button & 1u) != 0u;
    if (folds) treeSetOpen(w, t.key, treeIsOpen(w, t.key) ? 2u : 1u);
    if (!arrow) treeChose(w, t.key);
    if (!arrow) emit TreeChosen(tree: root, item: item, key: t.key, buttons: c.button);
}

// ── Keys and the wheel ──────────────────────────────────────────────────────
// For each tree: the wheel over it scrolls it; a press off it lets go of the keys; the one with the keys hears them.
public system ui2d_tree_keys
    after ui2d_tree_click, input_ingest
    once
{
    uint input = input_ingest.state[0];
    bool live = input != 0u && has<Pointer>(input - 1u) && has<KeyBits>(input - 1u);
    for (uint w = 0u; w < TreeMostTrees; w++) {
        if (treeSt(w, TreeStBuilt) == 0u) continue;
        bool hovered = treeSt(w, TreeStHovered) != 0u;
        treeSetSt(w, TreeStHovered, 0u);
        if (!live) continue;
        Pointer p = get<Pointer>(input - 1u);
        uint owner = get<UiNode>(treeRoot(w)).owner;
        uiTreePointer[w] = owner < UiMostTrees && owner < uiTrees.count ? uiTrees[owner].origin.zw : p.at;
        if (hovered && p.wheel != 0) uiTreeScroll[w] -= float(p.wheel) * 3.0;
        // A press off the tree lets go of the keys (and of a rename, unsaid).
        if (p.pressed != 0u && !hovered) {
            treeSetSt(w, TreeStFocus, 0u);
            treeSetSt(w, TreeStRenaming, 0u);
        }
        if (treeSt(w, TreeStFocus) == 0u) continue;
        KeyBits k = get<KeyBits>(input - 1u);
        bool shift = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift);
        bool ctrl = keyHeld(k, KeyLeftCtrl) || keyHeld(k, KeyRightCtrl) || keyHeld(k, KeyLeftAlt) || keyHeld(k, KeyRightAlt);
        uint renaming = treeSt(w, TreeStRenaming);
        uint which = renaming != 0u ? 1u : 0u;
        uint length = renaming != 0u ? treeSt(w, TreeStRenameLength) : treeSt(w, TreeStFilter);

        if (keyPressed(k, KeyEscape)) {
            if (renaming != 0u) treeSetSt(w, TreeStRenaming, 0u);
            else if (length > 0u) { treeSetSt(w, TreeStFilter, 0u); treeDirty(w); treeSetSt(w, TreeStFollow, treeSt(w, TreeStPaged) != 0u ? 2u : 1u); }
            else treeSetSt(w, TreeStFocus, 0u);
            continue;
        }
        // A name chosen whole: the first key typed, or Backspace, replaces it.
        if (renaming != 0u && treeSt(w, TreeStRenameWhole) != 0u) {
            bool typed = keyTyped(k, KeyBackspace);
            for (uint code = KeyA; code <= 56u && !typed && !ctrl; code++) typed = keyTyped(k, code) && treeChar(code, shift) != 0u;
            if (typed) {
                for (uint i = 0u; i < length; i++) treeListPut(w, 1u, i, 0u);
                length = 0u;
                treeSetSt(w, TreeStRenameWhole, 0u);
            }
        }
        if (keyTyped(k, KeyBackspace) && length > 0u) {
            length--;
            treeListPut(w, which, length, 0u);
        }
        if (!ctrl) {
            for (uint code = KeyA; code <= 56u && length < TreeNameChars; code++) {
                if (!keyTyped(k, code)) continue;
                uint c = treeChar(code, shift);
                if (c == 0u || (which == 0u && length >= 40u)) continue;
                treeListPut(w, which, length, which == 0u ? treeLower(c) : c);
                length++;
            }
        }
        if (renaming != 0u) {
            treeSetSt(w, TreeStRenameLength, length);
            if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter)) {
                treeSetSt(w, TreeStRenaming, 0u);
                uint count = treeSt(w, TreeStCount);
                for (uint i = 0u; i < count; i++) {
                    if (treeItem(w, i).key != renaming) continue;
                    uint r = w * 12u;
                    uint4 w0 = uint4(uiTreeRename[r], uiTreeRename[r + 1u], uiTreeRename[r + 2u], uiTreeRename[r + 3u]);
                    uint4 w1 = uint4(uiTreeRename[r + 4u], uiTreeRename[r + 5u], uiTreeRename[r + 6u], uiTreeRename[r + 7u]);
                    uint4 w2 = uint4(uiTreeRename[r + 8u], uiTreeRename[r + 9u], uiTreeRename[r + 10u], uiTreeRename[r + 11u]);
                    emit TreeRenamed(tree: treeRoot(w), item: i, key: renaming, name0: w0, name1: w1, name2: w2);
                    break;
                }
            }
            continue;
        }
        if (length != treeSt(w, TreeStFilter)) {
            treeSetSt(w, TreeStFilter, length);
            treeDirty(w);
            treeSetSt(w, TreeStFollow, treeSt(w, TreeStPaged) != 0u ? 2u : 1u);
        }

        // Moving through what shows.
        uint at = treeSt(w, TreeStSelectedShown);
        uint shownCount = treeSt(w, TreeStShown);
        if (shownCount == 0u) continue;
        uint item = at != TreeNone ? treeShownAt(w, at) : TreeNone;
        uint to = TreeNone;
        uint fits = treeSt(w, TreeStFits);
        if (keyTyped(k, KeyDown)) to = at == TreeNone ? 0u : min(at + 1u, shownCount - 1u);
        if (keyTyped(k, KeyUp)) to = at == TreeNone ? 0u : (at > 0u ? at - 1u : 0u);
        if (keyTyped(k, KeyPageDown)) to = at == TreeNone ? 0u : min(at + fits, shownCount - 1u);
        if (keyTyped(k, KeyPageUp)) to = at == TreeNone ? 0u : at - min(at, fits);
        if (keyPressed(k, KeyHome)) to = 0u;
        if (keyPressed(k, KeyEnd)) to = shownCount - 1u;
        if (item != TreeNone) {
            TreeItem t = treeItem(w, item);
            bool branch = (t.flags & TreeBranch) != 0u && !treeKept(w);
            if (keyTyped(k, KeyRight) && branch) {
                if (!treeIsOpen(w, t.key)) treeSetOpen(w, t.key, 1u);
                else to = min(at + 1u, shownCount - 1u);
            }
            if (keyTyped(k, KeyLeft)) {
                if (branch && treeIsOpen(w, t.key)) treeSetOpen(w, t.key, 2u);
                else if (treeSt(w, TreeStPaged) != 0u) to = t.parent;
                else if (t.parent != TreeNone && t.parent < treeSt(w, TreeStCount)) {
                    treeSetSt(w, TreeStSelected, treeItem(w, t.parent).key);
                    treeSetSt(w, TreeStFollow, 1u);
                }
            }
            if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter)) treeChose(w, t.key);
            if (keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter))
                emit TreeChosen(tree: treeRoot(w), item: item, key: t.key, buttons: 1u);
        }
        if (to != TreeNone) {
            uint there = treeShownAt(w, to);
            if (there != TreeNone) treeSetSt(w, TreeStSelected, treeItem(w, there).key);
            treeSetSt(w, TreeStWant, there != TreeNone ? 0u : to + 1u);
            treeSetSt(w, TreeStFollow, 1u);
        }
    }
}

// ── A new list ──────────────────────────────────────────────────────────────
// When an app's revision moves on: the new count, what shows to be worked out again, and the arrivals to take.
system ui2d_tree_take
    after ui2d_tree_keys
    once
{
    for (uint w = 0u; w < TreeMostTrees; w++) {
        Entity r = treeRoot(w);
        treeSetSt(w, TreeStArrive, 0u);
        if (treeSt(w, TreeStBuilt) == 0u || !has<TreeRoot>(r)) continue;
        TreeRoot t = get<TreeRoot>(r);
        if (t.revision == treeSt(w, TreeStRevision)) continue;
        treeSetSt(w, TreeStRevision, t.revision);
        treeSetSt(w, TreeStCount, min(t.count, TreeMostItems));
        treeSetSt(w, TreeStArrive, 1u);
        treeSetSt(w, TreeStPaged, t.paged);
        if (t.paged != 0u) {
            treeSetSt(w, TreeStFirst, t.first);
            treeSetSt(w, TreeStShown, t.total);
            treeSetSt(w, TreeStSeekKey, t.seekKey);
            treeSetSt(w, TreeStSeekPlace, t.seekPlace);
            // A key moved the selection off the page before this one: it is whatever is there now.
            uint want = treeSt(w, TreeStWant);
            uint there = want != 0u ? treeShownAt(w, min(want, max(t.total, 1u)) - 1u) : TreeNone;
            if (there != TreeNone) { treeSetSt(w, TreeStSelected, treeItem(w, there).key); treeSetSt(w, TreeStWant, 0u); }
            // Typing or clearing the filter follows the selection once its page is in.
            if (treeSt(w, TreeStFollow) == 2u) treeSetSt(w, TreeStFollow, 1u);
        }
        treeDirty(w);
    }
}

// Arrivals, by one thread (only the frame a new list comes): an item sent with TreeReveal opens; one sent with
// TreeCurrent, when it is another than the last list's, is selected and followed into view.
system ui2d_tree_arrive
    after ui2d_tree_take
    once
{
    for (uint w = 0u; w < TreeMostTrees; w++) {
        if (treeSt(w, TreeStArrive) == 0u) continue;
        uint count = treeSt(w, TreeStCount);
        uint named = TreeNone;
        for (uint i = 0u; i < count; i++) {
            TreeItem t = treeItem(w, i);
            if ((t.flags & TreeReveal) != 0u) treeSetOpen(w, t.key, 1u);
            if ((t.flags & TreeRename) != 0u) named = i;
            if ((t.flags & TreeCurrent) != 0u && t.key != treeSt(w, TreeStCurrent)) {
                treeSetSt(w, TreeStCurrent, t.key);
                treeSetSt(w, TreeStSelected, t.key);
                treeSetSt(w, TreeStWant, 0u);
                treeSetSt(w, TreeStFollow, 1u);
            }
        }
        if (named != TreeNone) {
            treeRenameItem(w, treeItem(w, named));
            treeSetSt(w, TreeStFollow, 1u);
        }
    }
}

// ── What shows ──────────────────────────────────────────────────────────────
// Each item's depth, and while a filter is typed whether it is kept: an item whose name holds the filter keeps itself
// and every item above it. A thread an item of every tree; a tree with nothing new is passed over.
system ui2d_tree_match
    after ui2d_tree_arrive
    when uiTreeSt[TreeAnyDirty] != 0u
    groups TreeMostTrees * TreeMostItems / 256u of 256
{
    uint g = _wg.x * 256u + _gid.x;
    uint w = g / TreeMostItems, i = g % TreeMostItems;
    uint count = treeSt(w, TreeStCount);
    if (treeSt(w, TreeStDirty) == 0u || i >= count) return;
    uint base = w * TreeMostItems;
    TreeItem t = uiTreeItems[base + i];
    uint d = 0u;
    for (uint p = t.parent; p != TreeNone && p < count && d < 64u; p = uiTreeItems[base + p].parent) d++;
    uiTreeDepth[base + i] = d;
    uint n = treeSt(w, TreeStFilter);
    if (n == 0u) return;
    uint length = 0u;
    while (length < TreeNameChars && treeItemChar(t, length) != 0u) length++;
    bool holds = false;
    for (uint s = 0u; s + n <= length && !holds; s++) {
        bool same = true;
        for (uint j = 0u; j < n && same; j++) same = treeLower(treeItemChar(t, s + j)) == treeListChar(w, 0u, j);
        holds = same;
    }
    if (!holds) return;
    // Every thread writes the same 1, so the races don't matter; one that finds an item above already kept stops.
    for (uint p = i; p != TreeNone && p < count; p = uiTreeItems[base + p].parent) {
        if (p != i && uiTreeKeep[base + p] == 1u) break;
        uiTreeKeep[base + p] = 1u;
    }
}

// Whether each item shows: kept by the filter, or every branch above it open.
system ui2d_tree_visible
    after ui2d_tree_match
    when uiTreeSt[TreeAnyDirty] != 0u
    groups TreeMostTrees * TreeMostItems / 256u of 256
{
    uint g = _wg.x * 256u + _gid.x;
    uint w = g / TreeMostItems, i = g % TreeMostItems;
    uint count = treeSt(w, TreeStCount);
    if (treeSt(w, TreeStDirty) == 0u || i >= count) return;
    uint base = w * TreeMostItems;
    bool shows = true;
    if (treeSt(w, TreeStFilter) != 0u) {
        shows = uiTreeKeep[base + i] != 0u;
    } else {
        for (uint p = uiTreeItems[base + i].parent; p != TreeNone && p < count && shows; p = uiTreeItems[base + p].parent)
            shows = treeIsOpen(w, uiTreeItems[base + p].key);
    }
    uiTreeFlag[base + i] = shows ? 1u : 0u;
}

// The shown items packed in order, a group a tree: each of 256 threads counts its run of items, a scan places the runs.
system ui2d_tree_pack
    after ui2d_tree_visible
    when uiTreeSt[TreeAnyDirty] != 0u
    groups TreeMostTrees of 256
{
    groupshared uint runs[256];
    uint w = _wg.x;
    if (treeSt(w, TreeStDirty) == 0u) return;
    uint lane = _gid.x;
    uint base = w * TreeMostItems;
    uint count = treeSt(w, TreeStCount);
    uint per = (count + 255u) / 256u;
    uint from = lane * per, to = min(from + per, count);
    uint mine = 0u;
    for (uint i = from; i < to; i++) mine += uiTreeFlag[base + i];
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
        if (uiTreeFlag[base + i] != 0u) uiTreeShown[base + at++] = i;
        uiTreeKeep[base + i] = 0u;
    }
    if (lane == 255u) treeSetSt(w, TreeStShown, runs[255]);
}

// ── The window ──────────────────────────────────────────────────────────────
// For each tree: how many rows fit its node, the scroll kept in reach, the selection followed into view when asked.
public system ui2d_tree_window
    after ui2d_tree_pack
    once
{
    for (uint w = 0u; w < TreeMostTrees; w++) {
        Entity r = treeRoot(w);
        if (treeSt(w, TreeStBuilt) == 0u || !has<TreeRoot>(r) || !has<UiLaid>(r)) continue;
        treeSetSt(w, TreeStDirty, 0u);
        TreeRoot t = get<TreeRoot>(r);
        UiLaid l = get<UiLaid>(r);
        UiContainer c = get<UiContainer>(r);
        float searchH = treeSt(w, TreeStFilter) != 0u ? max(UiControlHeight, textHeight(t.em)) + c.spacing : 0.0;
        float room = (l.box.w - l.box.y) - 2.0 * c.padding - searchH;
        uint fits = min(uint(max(room, 0.0) / max(t.rowHeight + c.spacing, 1.0)), TreeShownRows);
        treeSetSt(w, TreeStFits, fits);
        uint shownCount = treeSt(w, TreeStShown);
        uint at = treeShownIndexOf(w, treeSt(w, TreeStSelected));
        treeSetSt(w, TreeStSelectedShown, at);
        float top = uiTreeScroll[w];
        if (treeSt(w, TreeStFollow) == 1u && at != TreeNone) {
            if (float(at) < top) top = float(at);
            if (float(at) >= top + float(fits)) top = float(at + 1u) - float(fits);
        }
        if (treeSt(w, TreeStFollow) == 1u) treeSetSt(w, TreeStFollow, 0u);
        uiTreeScroll[w] = clamp(floor(top), 0.0, float(shownCount > fits ? shownCount - fits : 0u));
    }
    // A tree not laid out yet keeps what it has to work out.
    uint any = 0u;
    for (uint w = 0u; w < TreeMostTrees; w++) any |= treeSt(w, TreeStDirty);
    uiTreeSt[TreeAnyDirty] = any;
}

// Each row bound to the item it shows: hidden past the end, its fill by selection and hover.
system ui2d_tree_rows
    after ui2d_tree_window, ui2d_theme_take
    each entity e (inout TreeRow r, inout UiFill f, inout UiNode n)
{
    Entity root = parentOf(e);
    uint w = treeWhichOf(root);
    if (w >= TreeMostTrees) return;
    uint i = treeTop(w) + r.slot;
    bool shows = r.slot < treeSt(w, TreeStFits) && !treeOff(w);
    r.item = shows ? treeShownAt(w, i) : TreeNone;
    shows = r.item != TreeNone;
    n.flags = shows ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    TreeRoot t = get<TreeRoot>(root);
    n.box = uiCentred(float2(16.0, t.rowHeight));
    if (!shows) return;
    uint key = treeItem(w, r.item).key;
    bool picked = key == treeSt(w, TreeStSelected);
    float4 c = float4(0.0, 0.0, 0.0, 0.0);
    float4 b = float4(0.0, 0.0, 0.0, 0.0);
    float bw = 0.0;
    if (picked) {
        bool focused = treeSt(w, TreeStFocus) != 0u;
        c = focused ? uiColour(UiThemeSelected) : float4(uiColour(UiThemeButton).rgb, 0.72);
        b = focused ? float4(uiColour(UiThemeAccent).rgb, 0.55) : uiColour(UiThemeEdgeSubtle);
        bw = 1.0;
    } else if (has<UiHovered>(e) || has<UiHovered>(childAt(e, 1u))) {
        c = float4(uiColour(UiThemeHover).rgb, 0.35);
    }
    if (picked && treeSt(w, TreeStRenaming) == key) {
        c = uiColour(treeSt(w, TreeStRenameWhole) != 0u ? UiThemeSelected : UiThemeInset);
        b = uiColour(UiThemeAccent);
        bw = 1.0;
    }
    f.colour = c;
    f.border = b;
    f.borderWidth = bw;
}

system ui2d_tree_indents
    after ui2d_tree_rows
    each entity e (in TreeIndent d, inout UiNode n)
{
    Entity row = parentOf(e);
    Entity root = parentOf(row);
    uint w = treeWhichOf(root);
    uint item = get<TreeRow>(row).item;
    n.flags = UiFlagHidden;
    if (item == TreeNone || w >= TreeMostTrees) return;
    TreeRoot t = get<TreeRoot>(root);
    float x = float(treeDepthOf(w, item)) * t.indent + 4.0;
    n.box = uiCentred(float2(x, 1.0));
    n.flags = 0u;
}

system ui2d_tree_arrows
    after ui2d_tree_rows
    each entity e (in TreeArrow a, inout UiGlyph g, inout UiNode n)
{
    Entity row = parentOf(e);
    Entity root = parentOf(row);
    uint w = treeWhichOf(root);
    uint item = get<TreeRow>(row).item;
    g.kind = UiGlyphNone;
    n.flags = UiFlagTakesInput | UiFlagHidden;
    if (item == TreeNone || w >= TreeMostTrees) return;
    TreeRoot t = get<TreeRoot>(root);
    TreeItem it = treeItem(w, item);
    if ((it.flags & TreeBranch) != 0u) {
        bool open = treeKept(w) || treeIsOpen(w, it.key);
        g.kind = open ? UiGlyphChevronDown : UiGlyphChevronRight;
    }
    g.colour = has<UiHovered>(e) ? uiColour(UiThemeTextBright) : uiColour(UiThemeTextDim);
    n.box = uiCentred(float2(t.em + 2.0, t.rowHeight));
    n.flags = UiFlagTakesInput;
}

// A row's words: the item's name (or the name being typed, with a caret), cut to the row's room.
system ui2d_tree_words
    after ui2d_tree_rows
    each entity e (in TreeWords tw, inout TextLine line, inout UiNode n)
{
    Entity row = parentOf(e);
    Entity root = parentOf(row);
    uint w = treeWhichOf(root);
    uint item = get<TreeRow>(row).item;
    textClear(line);
    n.flags = UiFlagHidden;
    if (item == TreeNone || w >= TreeMostTrees) return;
    TreeRoot t = get<TreeRoot>(root);
    TreeItem it = treeItem(w, item);
    line.size = t.em;
    UiLaid rl = get<UiLaid>(root);
    float room = (rl.box.z - rl.box.x) - float(treeDepthOf(w, item)) * t.indent - t.em - 16.0;
    float scale = t.em / TextEm;
    float pen = 0.0;
    bool renaming = treeSt(w, TreeStRenaming) == it.key;
    uint length = renaming ? treeSt(w, TreeStRenameLength) : TreeNameChars;
    for (uint i = 0u; i < length; i++) {
        uint c = renaming ? treeListChar(w, 1u, i) : treeItemChar(it, i);
        if (c == 0u) break;
        float step = textAdvanceOf(c, 0u) * scale;
        if (pen + step > room - 8.0 && !renaming) { textPut(line, 46u); textPut(line, 46u); break; }
        pen += step;
        textPut(line, c);
    }
    if (renaming) textPut(line, 95u);   // the caret
    bool picked = it.key == treeSt(w, TreeStSelected) && treeSt(w, TreeStFocus) != 0u && !renaming;
    bool whole = renaming && treeSt(w, TreeStRenameWhole) != 0u;
    line.colour = picked || whole ? uiColour(UiThemeTextLit) : it.colour != 0u ? treeUnpack(it.colour)
        : uiColour((it.flags & TreeDimmed) != 0u ? UiThemeTextDim : UiThemeText);
    n.box = uiTextBox(line);
    n.flags = 0u;
}

// A tree's filter line: what is typed, shown while there is any, in a recessed input frame across the tree. What is too
// long for it loses its start, so the end being typed always shows.
system ui2d_tree_search
    after ui2d_tree_window, ui2d_theme_take
    each entity e (inout UiNode n, inout UiFill f, in UiLaid laid) with TreeSearch
{
    Entity root = parentOf(e);
    uint w = treeWhichOf(root);
    n.flags = UiFlagHidden;
    if (w >= TreeMostTrees) return;
    uint length = treeSt(w, TreeStFilter);
    Entity words = childAt(e, 0u);
    if (length == 0u || treeOff(w) || !has<TextLine>(words)) return;
    bool none = treeSt(w, TreeStShown) == 0u;
    TextLine line = get<TextLine>(words);
    line.size = get<TreeRoot>(root).em;
    line.colour = uiColour(none ? UiThemeBad : UiThemeTextBright);
    uint4 label = uint4(0x646E6946u, 0x0000203Au, 0u, 0u);   // "Find: "
    // The frame as it was laid last frame: not yet, on the frame it first shows.
    float room = laid.box.z - laid.box.x - 2.0 * UiControlPad;
    for (uint from = 0u; from < length; from++) {
        textClear(line);
        for (uint i = 0u; i < 6u; i++) textPut(line, (label[i >> 2u] >> ((i & 3u) * 8u)) & 0xFFu);
        for (uint i = from; i < length; i++) textPut(line, treeListChar(w, 0u, i));
        if (room <= 0.0 || textLineWidth(line) <= room) break;
    }
    *at<TextLine>(words) = line;
    at<UiNode>(words)->box = uiTextBox(line);
    f.colour = uiColour(UiThemeInset);
    f.border = uiColour(none ? UiThemeBad : UiThemeAccent);
    f.borderWidth = 1.0;
    n.box = uiCentred(float2(16.0, max(UiControlHeight, textHeight(line.size))));
    n.flags = 0u;
}
