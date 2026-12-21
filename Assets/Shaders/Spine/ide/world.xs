module ide.world;
using engine.text as text;
using ui.ui2d as ui;
using ui.tree as tree;
using ui.theme;
using ide.events;

// The WORLD panel (Docs/engine.md §1.4): the running game's entities as a paged tree (ui.tree), the WORLD tab's content.
// Because the game's world may hold far more entities than fit in one list, only a page comes over: this panel writes what
// it wants to `ideWorldQuery` (page start, open branches in `ideWorldOpens`, filter, archetype, selected entity, and whether
// the archetype table shows). The host works the tree out (Slang's SpineWorldList) and sends back a page in `ideEntities`
// (numbered by `ideEntitiesAt`), along with any parent keys opened for a new pick (`ideEntitiesOpen`). While the tab is
// behind another, nothing is listed.
//
// A left click (or Enter) on an entity asks to pick it for INSPECT (PickEntity, with key = entity id + 1).
// The head shows how many entities the game's world has (and how many show when filtered). Its ARCHETYPES button opens a
// table over the tree (`ideArchetypes`, a non-paged tree with no branches): picking one keeps the tree to its entities and
// their parents; picking the first row (AllArchetypes) or closing the table shows all entities again.

/// The WORLD panel's trees among the world's (ui.tree's TreeView.which; the explorer's is 0).
const uint WorldTree = 1, ArchetypeTable = 2;
/// Key of the archetypes table's first row (every entity).
const uint AllArchetypes = 1;
/// Flags in ideEntitiesAt[0].w: a Spine world is listed; it is kept to an archetype.
const uint Listed = 1, Kept = 2;
/// Rows per page, and how near either edge the viewport may come before asking for another page.
const uint PageRows = 128, PageMargin = 8;

/// A page of the game's entities, and the keys of branches opened for a new pick.
inbox tree.TreeItem ideEntities[128];
inbox uint ideEntitiesOpen[64];
/// (page number, page rows, world entity count, Listed|Kept), (first row place, shown rows, asked key, its place + 1 or 0),
/// (archetypes number, archetype rows, archetype count, open key count in ideEntitiesOpen).
inbox uint4 ideEntitiesAt[3];
/// The archetypes holding entities: every entity (key AllArchetypes), then each archetype keyed by a hash of its kinds.
inbox tree.TreeItem ideArchetypes[257];

/// What the panel wants: (page ack, archetypes ack, 1 while visible, 1 while table shows), (first row, selected key,
/// archetype key or 0, filter length), the filter's 12 packed words, then (folds count, 0, 0, 0).
outbox uint4 ideWorldQuery[6];
/// Open branches of WorldTree, gathered when folds changes: (folds count, key count, then up to 2,048 open keys).
pool Buffer ideWorldOpens { type: uint, rows: 2050 };

public singleton World : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : ui.Row { ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 6, 0.5); }
singleton ArchButton : ui.Button { ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); ui.buttonText("ARCHETYPES", 13); }
singleton CountLabel : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }
singleton Rule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton TableBox : ui.Column { ui.Hidden; ui.Grow(0.6); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeInset, ThemeText, 0); }

singleton WorldState {
    Entity entities;        // the paged entity tree
    Entity archetypes;      // the archetype table tree
    uint sentPage;          // last page number taken + 1
    uint sentArch;          // last archetypes number taken + 1
    uint copyPage;          // 1 in the frame a new page is copied
    uint copyArch;          // 1 in the frame new archetypes are copied
    uint first;             // first row place of the page wanted
    uint arch;              // selected archetype key, or 0 for all
    uint table;             // 1 while the archetype table shows
    uint gathers;           // 1 in the frame open branch keys are gathered
}

void Start() { Build(); }

void Build()
{
    cmd.AddChild(World, Head);
    cmd.AddChild(World, Rule);
    cmd.AddChild(World, TableBox);
    cmd.AddChild(Head, ArchButton);
    cmd.AddChild(Head, CountLabel);
    WorldState.archetypes = tree.addTree(TableBox, ArchetypeTable);
    WorldState.entities = tree.addTree(World, WorldTree);
}

/// Copies a new page or archetype list from the host into the trees. Call it before tree.HandleInput.
public void TakeData()
{
    TakeHeaders();
    if (WorldState.copyPage != 0 || WorldState.copyArch != 0) { CopyItems(); BumpTrees(); }
}

/// Turns tree picks and the ARCHETYPES button into requests and state. Call it after tree.HandleInput and before ide.requests' Send.
public void HandleInput() { HearChosen(); HearArchButton(); }

/// Updates the head label and button highlight. Call it before ui.Layout.
public void Update() { UpdateHead(); }

/// Writes what the panel wants to ideWorldQuery and gathers open branches when folds changed. Call it after ui.Layout.
public void Query()
{
    BuildQuery();
    if (WorldState.gathers != 0) GatherOpens();
}

void TakeHeaders()
{
    WorldState.copyPage = 0;
    WorldState.copyArch = 0;
    if (ideEntitiesAt.count < 3) return;
    uint4 page = ideEntitiesAt[0], archetypes = ideEntitiesAt[2];
    if (page.x + 1 != WorldState.sentPage && ideEntities.count >= page.y && ideEntitiesOpen.count >= archetypes.w) {
        WorldState.sentPage = page.x + 1;
        WorldState.copyPage = 1;
    }
    if (archetypes.x + 1 != WorldState.sentArch && ideArchetypes.count >= archetypes.y) {
        WorldState.sentArch = archetypes.x + 1;
        WorldState.copyArch = 1;
    }
}

[Threads(257)]
void CopyItems(uint slot)
{
    if (WorldState.copyPage != 0 && slot < ideEntities.count) tree.setItem(WorldTree, slot, ideEntities[slot]);
    if (WorldState.copyArch != 0 && slot < ideArchetypes.count) tree.setItem(ArchetypeTable, slot, ideArchetypes[slot]);
}

void BumpTrees()
{
    uint4 page = ideEntitiesAt[0], at = ideEntitiesAt[1], archetypes = ideEntitiesAt[2];
    if (WorldState.copyPage != 0) {
        uint mode = (page.w & Kept) != 0 ? 2 : 1;
        tree.setPage(WorldState.entities, min(page.y, PageRows), at.x, at.y, at.z, at.w, mode);
        // The host may have turned to another page than wanted: a pick's, or the last when fewer rows show now.
        WorldState.first = at.x;
        for (uint i = 0; i < min(archetypes.w, 64); i++) tree.openKey(WorldState.entities, ideEntitiesOpen[i]);
    }
    if (WorldState.copyArch != 0) tree.itemsChanged(WorldState.archetypes, archetypes.y);
}

void HearChosen(tree.TreeChosen c)
{
    if ((c.buttons & 1) == 0) return;
    if (c.tree == WorldState.archetypes) { WorldState.arch = c.key == AllArchetypes ? 0 : c.key; return; }
    if (c.tree != WorldState.entities) return;
    cmd.Emit(Request(PickEntity, 1, c.key));
}

void HearArchButton()
{
    if (ui.PointerState.clicked != ArchButton || (ui.PointerState.buttons & 1) == 0) return;
    WorldState.table = WorldState.table != 0 ? 0 : 1;
    WorldState.arch = 0;
    cmd.Set(TableBox, ui.Hidden, WorldState.table == 0);
}

void UpdateHead()
{
    cmd.Set(ArchButton, ui.Selected, WorldState.table != 0);
    text.Text* t = at<text.Text>(CountLabel);
    text.textClear(*t);
    uint4 page = ideEntitiesAt.count > 0 ? ideEntitiesAt[0] : uint4(0);
    if ((page.w & Listed) == 0) text.textAdd(*t, "no Spine world");
    else {
        text.textAdd(*t, page.z);
        text.textAdd(*t, " entities");
        if (tree.filterLength(WorldState.entities) != 0 || WorldState.arch != 0) {
            text.textAdd(*t, ", shown ");
            text.textAdd(*t, ideEntitiesAt[1].y);
        }
    }
}

void BuildQuery()
{
    WorldState.gathers = 0;
    bool shows = get<ui.Box>(WorldState.entities).order != 0;
    uint top = tree.topRow(WorldState.entities), fits = tree.visibleRows(WorldState.entities), first = WorldState.first;
    uint total = tree.totalRows(WorldState.entities);
    if ((first > 0 && top < first + PageMargin)
        || (first + PageRows < total && top + fits + PageMargin > first + PageRows)) {
        uint before = (PageRows - min(fits, PageRows)) / 2;
        first = min(top - min(top, before), total > PageRows ? total - PageRows : 0);
        WorldState.first = first;
    }
    ideWorldQuery[0] = uint4(WorldState.sentPage, WorldState.sentArch, shows ? 1 : 0, WorldState.table);
    ideWorldQuery[1] = uint4(first, tree.selectedKey(WorldState.entities), WorldState.arch, tree.filterLength(WorldState.entities));
    for (uint k = 0; k < 3; k++)
        ideWorldQuery[2 + k] = uint4(tree.filterWord(WorldState.entities, 4 * k), tree.filterWord(WorldState.entities, 4 * k + 1),
            tree.filterWord(WorldState.entities, 4 * k + 2), tree.filterWord(WorldState.entities, 4 * k + 3));
    uint folds = tree.folds(WorldState.entities);
    if (folds != ideWorldOpens[0]) {
        WorldState.gathers = 1;
        ideWorldOpens[0] = folds;
        ideWorldOpens[1] = 0;
    }
    ideWorldQuery[5] = uint4(folds, 0, 0, 0);
}

[Threads(8192)]
void GatherOpens(uint slot)
{
    uint key = tree.openKeyAt(WorldTree, slot);
    if (key == 0) return;
    uint n;
    InterlockedAdd(ideWorldOpens[1], 1, n);
    if (n < 2048) ideWorldOpens[2 + n] = key;
}
