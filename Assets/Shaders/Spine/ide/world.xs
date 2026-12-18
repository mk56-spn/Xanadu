module ide.world;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_theme;
use ui.ui2d_tree;
use ide.asks;
use ide.words;
use ide.layout;

// The WORLD panel (Docs/engine.md step 7): the running game's entities as their entity tree, on ui.ui2d_tree, in the
// WORLD tab of the IDE's dock. The game's world and this one are separate worlds: while the panel shows (ideEntitiesHeard
// says so), the host has the game's world list its entities (Slang's SpineWorldList, read back as INSPECT's pick is) and
// sends them here as tree items (`ideEntities`, numbered by `ideEntitiesAt`): each entity named by its id and, in short,
// its components and tags, under its tree parent; the entity INSPECT has picked sent as the current one, its parents
// opened. What shows, the folds, the selection, the scroll and the filter are the tree's, on the GPU. A left click (or
// Enter) on an entity asks to pick it for the inspector (IdeAskPickEntity, with the row's key: the entity's id + 1).
// The head says how many entities the game's world has, and how many of them the list holds when it can't hold all.

const uint IdeWorldRank = 3u;
/// The WORLD panel's tree among the IDE world's (ui.ui2d_tree's TreeRoot.which; the explorer's is 0).
const uint IdeWorldTree = 1u;

/// The game's entities as tree items, sent when they change; ideEntitiesAt: (number of the list, how many items, how
/// many entities the game's world has, IdeWorldListed*).
inbox TreeItem ideEntities[4096];
inbox uint4 ideEntitiesAt[1];

/// The list is of a Spine world (else the game isn't one, or none runs).
const uint IdeWorldListed = 1u;

/// (the number of the list last taken + 1, 1 while the panel shows, 0, 0): the host lists the game's world only while it
/// shows, and sends a list until it hears it.
outbox uint4 ideEntitiesHeard[1];

/// The head's line: how many entities.
public tag IdeWorldHead;

const uint4 IdeSayNoWorld = uint4(0x53206F6Eu, 0x656E6970u, 0x726F7720u, 0x0000646Cu);   // "no Spine world"
const uint4 IdeSayEntities = uint4(0x746E6520u, 0x65697469u, 0x00000073u, 0u);         // " entities"
const uint4 IdeSayListed = uint4(0x7369202Cu, 0x20646574u, 0u, 0u);                    // ", listed "

// The panel, once, in the WORLD tab: the head's line over the tree.
system ide_world_build
    after ide_layout_build
    once
{
    list Entity panel[1];
    list Entity trees[1];
    list uint sent[1];       // the number of the list last taken, + 1
    list uint copy[1];       // 1 the frame a new list is copied in
    list uint built[1];
    list uint focus[1];      // who had the keys last frame (IdeFocus*)
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;

    Entity tab = ide_layout_build.tabs[IdeSlotWorld];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: UiPanelPad, spacing: UiPanelPad, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    panel[0] = root;

    let head = spawn;
    add child head to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: 0u) to head;
    add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeTextDim)) to head;
    add IdeWorldHead to head;
    add DrawOrder(23u) to head;

    let tree = spawn;
    add child tree to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeWorldRank, flags: UiFlagTakesInput) to tree;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 2.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to tree;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to tree;
    add UiTakesInput to tree;
    add TreeRoot(which: IdeWorldTree, rowHeight: UiRowHeight, indent: 16.0, em: UiEmLabel, count: 0u, revision: 0u, order: 22u) to tree;
    trees[0] = tree;
}

// The host's list, when a new one comes: copied into the tree's part of the pool, then the tree told (after the copy, so
// it never works out what shows from the list before).
system ide_world_take
    after ide_world_build
    once
{
    ide_world_build.copy[0] = 0u;
    if (ide_world_build.built[0] == 0u || ideEntitiesAt.count == 0u) return;
    uint4 at = ideEntitiesAt[0];
    if (at.x + 1u == ide_world_build.sent[0] || ideEntities.count < at.y) return;
    ide_world_build.sent[0] = at.x + 1u;
    ide_world_build.copy[0] = 1u;
}

system ide_world_copy
    after ide_world_take
    when ide_world_build.copy[0] != 0u
    each slot < 4096
{
    if (slot < ideEntities.count) uiTreeItems[ui2dTreeItemAt(IdeWorldTree, slot)] = ideEntities[slot];
}

system ide_world_bump
    after ide_world_copy
    once
{
    if (ide_world_build.copy[0] == 0u) return;
    Entity tree = ide_world_build.trees[0];
    if (!has<TreeRoot>(tree)) return;
    TreeRoot* t = at<TreeRoot>(tree);
    t->count = min(ideEntitiesAt[0].y, TreeMostItems);
    t->revision = t->revision + 1u;
}

// An entity picked with a left click (or Enter): asked to be INSPECT's pick, the row's key (its id + 1) with it.
system ide_world_chosen
    after ui2d_tree_keys, ide_asks
    each event c of TreeChosen
{
    if (c.tree.id != ide_world_build.trees[0].id || (c.buttons & 1u) == 0u) return;
    uint n;
    InterlockedAdd(ide_asks.count[0], 1u, n);
    ide_asks.asked[n % IdeMostAsks] = uint4(n + 1u, IdeAskPickEntity, 1u, c.key);
}

// When the code takes the keys, the tree lets go of them; the host hears what was taken and whether the panel shows.
system ide_world_focus
    after ide_world_chosen
    once
{
    uint focus = ideState(ideGame[0], ideGame.count).focus;
    if (ide_world_build.built[0] == 0u) return;
    Entity tree = ide_world_build.trees[0];
    if (focus == IdeFocusText && ide_world_build.focus[0] != IdeFocusText) ui2dTreeLetGo(tree);
    ide_world_build.focus[0] = focus;
    bool shows = has<UiNode>(tree) && (get<UiNode>(tree).flags & UiFlagHidden) == 0u;
    ideEntitiesHeard[0] = uint4(ide_world_build.sent[0], shows ? 1u : 0u, 0u, 0u);
}

// The head: how many entities the game's world has (and how many are listed when not all of them are).
system ide_world_head
    after ui2d_theme_take
    each entity e (inout TextLine t) with IdeWorldHead
{
    textClear(t);
    uint4 at = ideEntitiesAt.count > 0u ? ideEntitiesAt[0] : uint4(0u, 0u, 0u, 0u);
    if ((at.w & IdeWorldListed) == 0u) ideSay(t, IdeSayNoWorld);
    else {
        textUint(t, at.z);
        ideSay(t, IdeSayEntities);
        if (at.y < at.z) { ideSay(t, IdeSayListed); textUint(t, at.y); }
    }
    t.colour = uiColour(UiThemeTextDim);
    at<UiNode>(e)->box = uiTextBox(t);
}

system ide_world_ground
    after ui2d_theme_take
    once
{
    if (ide_world_build.built[0] == 0u) return;
    at<UiFill>(ide_world_build.panel[0])->colour = uiColour(UiThemeSurface);
}
