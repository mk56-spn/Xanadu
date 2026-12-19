module ide.world;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_click;
use ui.ui2d_theme;
use ui.ui2d_tree;
use ide.requests;
use ide.words;
use ide.layout;

// The WORLD panel (Docs/engine.md step 7): the running game's entities as their entity tree, on ui.ui2d_tree, in the
// WORLD tab of the IDE's dock. The game's world and this one are separate worlds, and the game's may hold hundreds of
// thousands of entities, so only a page of its tree comes over: this panel says what it wants (`ideWorldQuery`: where
// the page starts, what is typed into the filter, which archetype; the open branches in ide_world_opens.keys), the host
// has the game's world work the tree out (Slang's SpineWorldList) and sends back the rows (`ideEntities`, numbered by
// `ideEntitiesAt`): each entity named by its id and, in short, its components and tags; one that only shows for what is
// under it dimmed; the entity INSPECT has picked sent as the current one, with its parents' keys to open. While the tab
// is behind another nothing is listed. The folds, the selection, the scroll and the filter are the tree's, on the GPU.
// A left click (or Enter) on an entity asks to pick it for the inspector (IdeRequestPickEntity, with the row's key: the
// entity's id + 1).
//
// The head says how many entities the game's world has, and how many rows a filter leaves. Its ARCHETYPES button opens
// a table over the tree (`ideArchetypes`, a tree of its own without branches): every set of components and tags that
// entities wear and how many wear it, the fullest first. Picking one keeps the tree to its entities (and their
// parents); the row of every entity, or closing the table, shows them all again.

const uint IdeWorldRank = 3u;
/// The WORLD panel's trees among the IDE world's (ui.ui2d_tree's TreeRoot.which; the explorer's is 0).
const uint IdeWorldTree = 1u, IdeWorldTable = 2u;

/// A page of the game's entities: its rows, and the keys of the branches a new pick opened.
inbox TreeItem ideEntities[128];
inbox uint ideEntitiesOpen[64];
/// The page: (its number, its rows, how many entities the game's world has, IdeWorldListed*), (the place of its first
/// row, how many rows show in all, the key asked about, its place + 1 or 0), (the archetypes' number, how many rows
/// they are, how many archetypes hold entities, the keys in ideEntitiesOpen).
inbox uint4 ideEntitiesAt[3];
/// The archetypes holding entities as rows: every entity (key IdeWorldAll), then each, its key a hash of its kinds.
inbox TreeItem ideArchetypes[257];
const uint IdeWorldAll = 1u;

/// The list is of a Spine world (else the game isn't one, or none runs); it is kept to an archetype.
const uint IdeWorldListed = 1u, IdeWorldKept = 2u;

/// Rows a page holds, and how near its end the rows shown may come before another is wanted.
const uint IdeWorldPage = 128u, IdeWorldMargin = 8u;

/// What the panel wants: (the number of the page last taken + 1, that of the archetypes + 1, 1 while the panel shows,
/// 1 while the table does), (the page's first place, the selected key, the archetype's key or 0, the filter's length),
/// the filter's characters, then (how often the folds changed: ide_world_opens.keys holds them as of then, 0, 0, 0).
outbox uint4 ideWorldQuery[6];

/// The head's button and subtle divider line.
public tag IdeWorldButton;
public tag IdeWorldRule;

const uint4 IdeTextNoWorld = uint4(0x53206F6Eu, 0x656E6970u, 0x726F7720u, 0x0000646Cu);   // "no Spine world"
const uint4 IdeTextEntities = uint4(0x746E6520u, 0x65697469u, 0x00000073u, 0x00000000u);   // " entities"
const uint4 IdeTextShown = uint4(0x6873202Cu, 0x206E776Fu, 0x00000000u, 0x00000000u);   // ", shown "
const uint4 IdeTextArchetypes = uint4(0x48435241u, 0x50595445u, 0x00005345u, 0x00000000u);   // "ARCHETYPES"

// The panel, once, in the WORLD tab: the head (its line and the ARCHETYPES button) over the table over the tree.
system ide_world_build
    after ide_layout_build
    once
{
    list Entity panel[1];
    list Entity trees[2];    // the tree, the table
    list Entity head[3];     // its line, the ARCHETYPES button, the button's words
    list uint sent[2];       // the numbers of the page and the archetypes last taken, + 1
    list uint copy[2];       // 1 the frame a new one is copied in
    list uint built[1];
    list uint focus[1];      // who had the keys last frame (IdeFocus*)
    list uint first[1];      // the place the page wanted starts at
    list uint arch[1];       // the archetype kept to, 0 every one
    list uint table[1];      // 1 while the table shows
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;

    Entity tab = ide_layout_build.tabs[IdeSlotWorld];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    panel[0] = root;

    let bar = spawn;
    add child bar to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: 0u) to bar;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 6.0, spacing: UiPanelPad, rowSpacing: 0.0, skew: 0.0) to bar;
    let button = spawn;
    add child button to bar;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank + 1u, flags: UiFlagTakesInput) to button;
    add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter,
        cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
    add UiTakesInput to button;
    add IdeWorldButton to button;
    add DrawOrder(22u) to button;
    let words = spawn;
    add child words to button;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
    add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
    add DrawOrder(23u) to words;
    let label = spawn;
    add child label to bar;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: 0u) to label;
    add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextDim)) to label;
    add DrawOrder(23u) to label;
    head[0] = label;
    head[1] = button;
    head[2] = words;

    let rule = spawn;
    add child rule to root;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add IdeWorldRule to rule;
    add DrawOrder(22u) to rule;

    for (uint k = 0u; k < 2u; k++) {
        bool table = k == 0u;
        let tree = spawn;
        add child tree to root;
        add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: table ? UiFlagTakesInput | UiFlagClips | UiFlagHidden : UiFlagTakesInput | UiFlagClips) to tree;
        add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
            padding: 6.0, spacing: 1.0, rowSpacing: 0.0, skew: 0.0) to tree;
        add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: table ? 0.6 : 1.0, flags: 0u) to tree;
        add UiTakesInput to tree;
        add TreeRoot(which: table ? IdeWorldTable : IdeWorldTree, rowHeight: UiRowHeight, indent: 16.0, em: UiEmLabel, count: 0u, revision: 0u, order: 22u,
            paged: table ? 0u : 1u, first: 0u, total: 0u, seekKey: 0u, seekPlace: 0u) to tree;
        if (table) { add UiFill(colour: uiColour(UiThemeInset), radius: 0.0, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to tree; add DrawOrder(21u) to tree; }
        trees[1u - k] = tree;
    }
}

// The host's page and archetypes, when new ones come: copied into the trees' parts of the pool, then the trees told
// (after the copy, so they never show what they hold of the list before).
system ide_world_take
    after ide_world_build
    once
{
    ide_world_build.copy[0] = 0u;
    ide_world_build.copy[1] = 0u;
    if (ide_world_build.built[0] == 0u || ideEntitiesAt.count < 3u) return;
    uint4 page = ideEntitiesAt[0], archetypes = ideEntitiesAt[2];
    if (page.x + 1u != ide_world_build.sent[0] && ideEntities.count >= page.y && ideEntitiesOpen.count >= archetypes.w) {
        ide_world_build.sent[0] = page.x + 1u;
        ide_world_build.copy[0] = 1u;
    }
    if (archetypes.x + 1u != ide_world_build.sent[1] && ideArchetypes.count >= archetypes.y) {
        ide_world_build.sent[1] = archetypes.x + 1u;
        ide_world_build.copy[1] = 1u;
    }
}

system ide_world_copy
    after ide_world_take
    when ide_world_build.copy[0] + ide_world_build.copy[1] != 0u
    each slot < 257
{
    if (ide_world_build.copy[0] != 0u && slot < ideEntities.count) uiTreeItems[ui2dTreeItemAt(IdeWorldTree, slot)] = ideEntities[slot];
    if (ide_world_build.copy[1] != 0u && slot < ideArchetypes.count) uiTreeItems[ui2dTreeItemAt(IdeWorldTable, slot)] = ideArchetypes[slot];
}

system ide_world_bump
    after ide_world_copy
    when ide_world_build.copy[0] + ide_world_build.copy[1] != 0u
    once
{
    Entity tree = ide_world_build.trees[0], table = ide_world_build.trees[1];
    if (!has<TreeRoot>(tree) || !has<TreeRoot>(table)) return;
    uint4 page = ideEntitiesAt[0], at = ideEntitiesAt[1], archetypes = ideEntitiesAt[2];
    if (ide_world_build.copy[0] != 0u) {
        TreeRoot* t = at<TreeRoot>(tree);
        t->paged = (page.w & IdeWorldKept) != 0u ? 2u : 1u;
        t->count = min(page.y, IdeWorldPage);
        t->first = at.x;
        t->total = at.y;
        t->seekKey = at.z;
        t->seekPlace = at.w;
        t->revision = t->revision + 1u;
        // The host may have turned to another page than was wanted: a pick's, or the last when there are fewer rows now.
        ide_world_build.first[0] = at.x;
        for (uint i = 0u; i < min(archetypes.w, 64u); i++) ui2dTreeOpen(tree, ideEntitiesOpen[i]);
    }
    if (ide_world_build.copy[1] != 0u) {
        TreeRoot* t = at<TreeRoot>(table);
        t->count = archetypes.y;
        t->revision = t->revision + 1u;
    }
}

// An entity picked with a left click (or Enter): asked to be INSPECT's pick, the row's key (its id + 1) with it. An
// archetype picked: the tree keeps to it.
system ide_world_chosen
    after ui2d_tree_keys, ide_requests
    each event c of TreeChosen
{
    if ((c.buttons & 1u) == 0u) return;
    if (c.tree.id == ide_world_build.trees[1].id) { ide_world_build.arch[0] = c.key == IdeWorldAll ? 0u : c.key; return; }
    if (c.tree.id != ide_world_build.trees[0].id) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestPickEntity, 1u, c.key);
}

// ARCHETYPES opens the table, or closes it and shows every entity again.
system ide_world_button
    after ide_world_chosen
    each event c of UiClicked
{
    if (!has<IdeWorldButton>(c.entity) || (c.buttons & 1u) == 0u) return;
    uint shows = ide_world_build.table[0] != 0u ? 0u : 1u;
    ide_world_build.table[0] = shows;
    ide_world_build.arch[0] = 0u;
    UiNode* n = at<UiNode>(ide_world_build.trees[1]);
    n->flags = shows != 0u ? n->flags & ~UiFlagHidden : n->flags | UiFlagHidden;
}

// What the panel wants of the host: another page once the rows shown come near the end of this one. When the code takes
// the keys, the trees let go of them.
system ide_world_query
    after ide_world_bump, ide_world_button, ui2d_tree_window
    once
{
    list uint gathers[1];    // 1 the frame the open branches are gathered
    gathers[0] = 0u;
    uint focus = ideState(ideGame[0], ideGame.count).focus;
    if (ide_world_build.built[0] == 0u) return;
    Entity tree = ide_world_build.trees[0];
    if (focus == IdeFocusText && ide_world_build.focus[0] != IdeFocusText) { ui2dTreeLetGo(tree); ui2dTreeLetGo(ide_world_build.trees[1]); }
    ide_world_build.focus[0] = focus;
    bool shows = has<UiNode>(tree) && (get<UiNode>(tree).flags & UiFlagHidden) == 0u;
    uint top = ui2dTreeTop(tree), fits = ui2dTreeFits(tree), first = ide_world_build.first[0];
    uint total = has<TreeRoot>(tree) ? get<TreeRoot>(tree).total : 0u;
    if ((first > 0u && top < first + IdeWorldMargin)
        || (first + IdeWorldPage < total && top + fits + IdeWorldMargin > first + IdeWorldPage)) {
        uint before = (IdeWorldPage - fits) / 2u;
        first = min(top - min(top, before), total > IdeWorldPage ? total - IdeWorldPage : 0u);
        ide_world_build.first[0] = first;
    }
    ideWorldQuery[0] = uint4(ide_world_build.sent[0], ide_world_build.sent[1], shows ? 1u : 0u, ide_world_build.table[0]);
    ideWorldQuery[1] = uint4(first, ui2dTreeSelected(tree), ide_world_build.arch[0], ui2dTreeFilterLength(tree));
    for (uint k = 0u; k < 3u; k++)
        ideWorldQuery[2u + k] = uint4(ui2dTreeFilterWord(tree, 4u * k), ui2dTreeFilterWord(tree, 4u * k + 1u),
            ui2dTreeFilterWord(tree, 4u * k + 2u), ui2dTreeFilterWord(tree, 4u * k + 3u));
    uint folds = ui2dTreeFolds(tree);
    if (folds != ide_world_opens.keys[0]) {
        gathers[0] = 1u;
        ide_world_opens.keys[0] = folds;
        ide_world_opens.keys[1] = 0u;
    }
    ideWorldQuery[5] = uint4(folds, 0u, 0u, 0u);
}

// The open branches, gathered when one opened or folded: how often they changed, how many there are, then their keys.
// The host reads them back only then.
system ide_world_opens
    after ide_world_query
    when ide_world_query.gathers[0] != 0u
    each slot < TreeOpenSlots
{
    list uint keys[2050];
    uint key = ui2dTreeOpenKey(ide_world_build.trees[0], slot);
    if (key == 0u) return;
    uint n;
    InterlockedAdd(keys[1], 1u, n);
    if (n < 2048u) keys[2u + n] = key;
}

// The panel in the theme's colours, and its head: how many entities the game's world has, and how many rows there are
// while the tree is kept to some.
system ide_world_paint
    after ui2d_theme_take
    once
{
    if (ide_world_build.built[0] == 0u) return;
    at<UiFill>(ide_world_build.panel[0])->colour = uiColour(UiThemeSurface);
    UiFill* tbl = at<UiFill>(ide_world_build.trees[1]);
    tbl->colour = uiColour(UiThemeInset);
    tbl->border = uiColour(UiThemeEdgeSubtle);
    tbl->borderWidth = 1.0;

    Entity label = ide_world_build.head[0], button = ide_world_build.head[1], words = ide_world_build.head[2];
    TextLine t = get<TextLine>(label);
    textClear(t);
    uint4 page = ideEntitiesAt.count > 0u ? ideEntitiesAt[0] : uint4(0u, 0u, 0u, 0u);
    if ((page.w & IdeWorldListed) == 0u) ideSetText(t, IdeTextNoWorld);
    else {
        textUint(t, page.z);
        ideSetText(t, IdeTextEntities);
        if (ui2dTreeFilterLength(ide_world_build.trees[0]) != 0u || ide_world_build.arch[0] != 0u) { ideSetText(t, IdeTextShown); textUint(t, ideEntitiesAt[1].y); }
    }
    t.colour = uiColour(UiThemeTextDim);
    *at<TextLine>(label) = t;
    at<UiNode>(label)->box = uiTextBox(t);

    bool lit = ide_world_build.table[0] != 0u;
    bool hov = has<UiHovered>(button), prs = has<UiPressed>(button);
    TextLine b = get<TextLine>(words);
    textClear(b);
    ideSetText(b, IdeTextArchetypes);
    b.colour = uiControlTextColour(lit, true);
    *at<TextLine>(words) = b;
    at<UiNode>(words)->box = uiTextBox(b);
    at<UiNode>(button)->box = uiControlBox(b);
    UiFill* bf = at<UiFill>(button);
    bf->colour = uiQuietColour(prs, hov, lit, true);
    bf->border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
    bf->borderWidth = lit ? 0.0 : 1.0;
}

system ide_world_rules
    after ui2d_theme_take
    each entity e (inout UiFill f) with IdeWorldRule
{
    f.colour = uiColour(UiThemeEdgeSubtle);
}
