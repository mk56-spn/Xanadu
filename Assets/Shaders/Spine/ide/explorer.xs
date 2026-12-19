module ide.explorer;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_click;
use ui.ui2d_theme;
use ui.ui2d_menu;
use ui.ui2d_tree;
use ide.requests;
use ide.words;
use ide.layout;

// The EXPLORER panel (Docs/engine.md step 7): the open project as a solution tree on ui.ui2d_tree, in the EXPLORER tab
// of the IDE's dock. The host sends the project's places as tree items (`ideFiles`, only when they change, numbered by
// `ideFilesAt`): its own packages' folders and stacks, then DEPENDENCIES with the packages it uses, the open stack
// opened out to its files. What shows, the folds, the selection, the scroll and the keys are the tree's, on the GPU.
// A left click (or Enter) on a stack or a file asks to open it (IdeRequestExplore); a right click opens the row's menu
// (NEW STACK, NEW FOLDER, RENAME and DELETE on a folder or stack; NEW FILE, RENAME and REMOVE on a file), whose DELETE
// and REMOVE ask again in a submenu before they go. RENAME edits the name in its row; Enter asks IdeRequestRename with the
// name typed in `ideNamed`. The head's + STACK, + FOLDER and + FILE ask with the row selected. Every ask carries the
// row's key, which the host turns back into its place.

const uint IdeExplorerRank = 3u;
const uint IdeExplorerMenuRank = 200u;
/// The explorer's tree among the IDE world's (ui.ui2d_tree's TreeRoot.which).
const uint IdeExplorerTree = 0u;

/// The host's flags on an item past ui.ui2d_tree's: its menu is a place's (a folder or a stack) or a file's.
public const uint IdeFileMenuPlace = 256u, IdeFileMenuFile = 512u;

/// The project's places as tree items, sent when they change; ideFilesAt: (number of the list, how many items).
inbox TreeItem ideFiles[4096];
inbox uint4 ideFilesAt[1];

/// The number of the list last taken, + 1: the host sends the list until it hears it.
outbox uint4 ideFilesAck[1];

/// The newest name typed into a row: its words (48 characters, as TreeItem's), then (the IdeRequestRename's number, the key).
outbox uint4 ideNamed[4];

/// A subtle horizontal hairline divider inside the explorer panel.
public tag IdeExplorerRule;
/// A button of the head: what it asks.
public component IdeExplorerButton {
    uint verb;
}
public component IdeExplorerWords {
    uint verb;
}
/// A menu item's words: the verb it asks (IdeExplorerSure: the submenu's "SURE").
public component IdeExplorerItem {
    uint verb;
}
const uint IdeExplorerSure = 1000u;

const uint4 IdeTextNewStack = uint4(0x5453202Bu, 0x004B4341u, 0u, 0u);             // "+ STACK"
const uint4 IdeTextNewFolder = uint4(0x4F46202Bu, 0x5245444Cu, 0u, 0u);            // "+ FOLDER"
const uint4 IdeTextNewFile = uint4(0x4946202Bu, 0x0000454Cu, 0u, 0u);              // "+ FILE"
const uint4 IdeTextMenuNewStack = uint4(0x2057454Eu, 0x43415453u, 0x0000004Bu, 0u); // "NEW STACK"
const uint4 IdeTextMenuNewFolder = uint4(0x2057454Eu, 0x444C4F46u, 0x00005245u, 0u);// "NEW FOLDER"
const uint4 IdeTextMenuNewFile = uint4(0x2057454Eu, 0x454C4946u, 0u, 0u);          // "NEW FILE"
const uint4 IdeTextRename = uint4(0x414E4552u, 0x0000454Du, 0u, 0u);               // "RENAME"
const uint4 IdeTextDelete = uint4(0x454C4544u, 0x00004554u, 0u, 0u);               // "DELETE"
const uint4 IdeTextRemove = uint4(0x4F4D4552u, 0x00004556u, 0u, 0u);               // "REMOVE"
const uint4 IdeTextSure = uint4(0x2C534559u, 0x204F4720u, 0x00004E4Fu, 0u);        // "YES, GO ON"

uint4 ideExplorerWords(uint verb)
{
    if (verb == IdeRequestNewStack) return IdeTextNewStack;
    if (verb == IdeRequestNewFolder) return IdeTextNewFolder;
    if (verb == IdeRequestNewFile) return IdeTextNewFile;
    return uint4(0u, 0u, 0u, 0u);
}
uint4 ideExplorerItemWords(uint verb)
{
    if (verb == IdeRequestNewStack) return IdeTextMenuNewStack;
    if (verb == IdeRequestNewFolder) return IdeTextMenuNewFolder;
    if (verb == IdeRequestNewFile) return IdeTextMenuNewFile;
    if (verb == IdeRequestRename) return IdeTextRename;
    if (verb == IdeRequestDeletePlace) return IdeTextDelete;
    if (verb == IdeRequestRemoveFile) return IdeTextRemove;
    return IdeTextSure;
}

/// A menu's items: a place's (0) or a file's (1).
uint ideExplorerMenuItem(uint menu, uint k)
{
    uint items[8] = { IdeRequestNewStack, IdeRequestNewFolder, IdeRequestRename, IdeRequestDeletePlace,
        IdeRequestNewFile, IdeRequestRename, IdeRequestRemoveFile, 0u };
    return k < 4u ? items[menu * 4u + k] : 0u;
}

// The panel, once, in the EXPLORER tab: the head's buttons over the tree; the two menus, placed where they open.
// ids: the panel, the two menus' roots and their top lists; menuKey: the key of the row a menu was opened on.
system ide_explorer_build
    after ide_layout_build
    once
{
    list Entity panel[1];
    list Entity menus[2];
    list Entity lists[2];
    list Entity trees[1];
    list uint menuKey[1];
    list uint sent[1];       // the number of the list last taken, + 1
    list uint copy[1];       // 1 the frame a new list is copied in
    list uint4 named[4];     // what ideNamed says
    list uint built[1];
    list uint focus[1];      // who had the keys last frame (IdeFocus*)
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;

    Entity tab = ide_layout_build.tabs[IdeSlotExplorer];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    panel[0] = root;

    let head = spawn;
    add child head to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerRank, flags: 0u) to head;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 6.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to head;
    uint verbs[3] = { IdeRequestNewStack, IdeRequestNewFolder, IdeRequestNewFile };
    for (uint i = 0u; i < 3u; i++) {
        let button = spawn;
        add child button to head;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerRank + 1u, flags: UiFlagTakesInput) to button;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter,
            cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
        add UiTakesInput to button;
        add IdeExplorerButton(verb: verbs[i]) to button;
        add DrawOrder(22u) to button;
        let words = spawn;
        add child words to button;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
        add IdeExplorerWords(verb: verbs[i]) to words;
        add DrawOrder(23u) to words;
    }

    let rule = spawn;
    add child rule to root;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add IdeExplorerRule to rule;
    add DrawOrder(22u) to rule;

    let tree = spawn;
    add child tree to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerRank, flags: UiFlagTakesInput | UiFlagClips) to tree;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 6.0, spacing: 1.0, rowSpacing: 0.0, skew: 0.0) to tree;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to tree;
    add UiTakesInput to tree;
    add TreeRoot(which: IdeExplorerTree, rowHeight: UiRowHeight, indent: 16.0, em: UiEmLabel, count: 0u, revision: 0u, order: 22u) to tree;
    trees[0] = tree;

    // The menus: a root placed where it opens, its list hanging from there, DELETE and REMOVE asking again in a submenu.
    for (uint m = 0u; m < 2u; m++) {
        let menu = spawn;
        add child menu to root;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerMenuRank, flags: UiFlagIgnores) to menu;
        add UiMenuRoot to menu;
        add RequestsOwnMenu to menu;
        menus[m] = menu;
        let list = spawn;
        add child list to menu;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerMenuRank, flags: UiFlagIgnores | UiFlagHidden) to list;
        add UiContainer(flags: UiIsContainer | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStretch,
            columns: 0u, padding: UiControlGap, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to list;
        add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(0.0, 0.0), flags: 1u, pad: 0.0) to list;
        add UiFill(colour: uiColour(UiThemeSurface), radius: UiControlRadius) to list;
        add UiMenuList(level: 0u, shown: 0u) to list;
        add UiMenuOwner(target: menu) to list;
        add DrawOrder(60u) to list;
        lists[m] = list;
        for (uint k = 0u; k < 4u; k++) {
            uint verb = ideExplorerMenuItem(m, k);
            if (verb == 0u) break;
            bool requests = verb == IdeRequestDeletePlace || verb == IdeRequestRemoveFile;
            let item = spawn;
            add child item to list;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerMenuRank + 1u + k, flags: UiFlagTakesInput | UiFlagHidden) to item;
            add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart,
                cross: UiAlignCenter, columns: 0u, padding: UiControlPad, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to item;
            add UiFill(colour: uiColour(UiThemeButton), radius: UiControlRadius) to item;
            add UiTakesInput to item;
            add UiMenuItem(value: requests ? 0u : verb, level: 0u) to item;
            add UiMenuOwner(target: menu) to item;
            add DrawOrder(61u) to item;
            let words = spawn;
            add child words to item;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to words;
            add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
            add IdeExplorerItem(verb: verb) to words;
            add UiMenuOwner(target: menu) to words;
            add DrawOrder(62u) to words;
            if (!requests) continue;
            let sub = spawn;
            add child sub to item;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerMenuRank + 10u, flags: UiFlagIgnores | UiFlagHidden) to sub;
            add UiContainer(flags: UiIsContainer | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStretch,
                columns: 0u, padding: UiControlGap, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to sub;
            add UiAnchor(point: float2(1.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(4.0, 0.0), flags: 1u, pad: 0.0) to sub;
            add UiFill(colour: uiColour(UiThemeInset), radius: UiControlRadius) to sub;
            add UiMenuList(level: 1u, shown: 0u) to sub;
            add UiMenuOwner(target: menu) to sub;
            add DrawOrder(63u) to sub;
            let sure = spawn;
            add child sure to sub;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeExplorerMenuRank + 11u, flags: UiFlagTakesInput | UiFlagHidden) to sure;
            add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart,
                cross: UiAlignCenter, columns: 0u, padding: UiControlPad, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to sure;
            add UiFill(colour: uiColour(UiThemeButton), radius: UiControlRadius) to sure;
            add UiTakesInput to sure;
            add UiMenuItem(value: verb, level: 1u) to sure;
            add UiMenuOwner(target: menu) to sure;
            add DrawOrder(64u) to sure;
            let sureWords = spawn;
            add child sureWords to sure;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to sureWords;
            add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeBad)) to sureWords;
            add IdeExplorerItem(verb: IdeExplorerSure) to sureWords;
            add UiMenuOwner(target: menu) to sureWords;
            add DrawOrder(65u) to sureWords;
        }
    }
}

// The host's list, when a new one comes: copied into the tree's pool, then the tree told (after the copy, so it never
// works out what shows from the list before).
system ide_explorer_take
    after ide_explorer_build
    once
{
    ide_explorer_build.copy[0] = 0u;
    if (ide_explorer_build.built[0] == 0u || ideFilesAt.count == 0u) return;
    uint4 at = ideFilesAt[0];
    if (at.x + 1u == ide_explorer_build.sent[0] || ideFiles.count < at.y) return;
    ide_explorer_build.sent[0] = at.x + 1u;
    ide_explorer_build.copy[0] = 1u;
}

system ide_explorer_copy
    after ide_explorer_take
    when ide_explorer_build.copy[0] != 0u
    each slot < 4096
{
    if (slot < ideFiles.count) uiTreeItems[ui2dTreeItemAt(IdeExplorerTree, slot)] = ideFiles[slot];
}

system ide_explorer_bump
    after ide_explorer_copy
    once
{
    if (ide_explorer_build.copy[0] == 0u) return;
    Entity tree = ide_explorer_build.trees[0];
    if (!has<TreeRoot>(tree)) return;
    TreeRoot* t = at<TreeRoot>(tree);
    t->count = min(ideFilesAt[0].y, TreeMostItems);
    t->revision = t->revision + 1u;
}

// A row picked: a left click (or Enter) asks to open it; a right click opens its menu where the pointer is.
system ide_explorer_chosen
    after ui2d_tree_keys, ide_requests
    each event c of TreeChosen
{
    if (c.tree.id != ide_explorer_build.trees[0].id) return;
    TreeItem t = ui2dTreeItemOf(c.tree, c.item);
    if ((c.buttons & 1u) != 0u) {
        if ((t.flags & TreePickable) == 0u) return;
        uint n;
        InterlockedAdd(ide_requests.count[0], 1u, n);
        ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestExplore, 1u, t.key);
        return;
    }
    if ((c.buttons & 2u) == 0u) return;
    uint m = (t.flags & IdeFileMenuPlace) != 0u ? 0u : (t.flags & IdeFileMenuFile) != 0u ? 1u : 2u;
    if (m > 1u) return;
    ide_explorer_build.menuKey[0] = t.key;
    Entity panel = ide_explorer_build.panel[0];
    if (!has<UiLaid>(panel)) return;
    float4 b = uiUnpackWorld(get<UiLaidWorld>(panel)).place.bounds(get<UiLaid>(panel).box);
    float2 pointer = ui2dTreePointerAt(c.tree);
    Entity menu = ide_explorer_build.menus[m];
    at<UiNode>(menu)->position = pointer - (b.xy + b.zw) * 0.5;
    Entity list = ide_explorer_build.lists[m];
    ui2dMenuOpen(menu, list, childAt(list, 0u));
}

// A menu's item chosen: its verb, with the key of the row it was opened on (RENAME edits the row's name first).
system ide_explorer_menu
    after ide_explorer_chosen, ide_requests
    each event m of MenuChosen
{
    if (!has<RequestsOwnMenu>(m.menu) || m.value == 0u) return;
    uint key = ide_explorer_build.menuKey[0];
    if (m.value == IdeRequestRename) { ui2dTreeRename(ide_explorer_build.trees[0], key); return; }
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, m.value, 1u, key);
}

// The head's buttons: with the row selected.
system ide_explorer_buttons
    after ide_explorer_menu
    each event c of UiClicked
{
    if (!has<IdeExplorerButton>(c.entity) || (c.buttons & 1u) == 0u) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, get<IdeExplorerButton>(c.entity).verb, 1u, ui2dTreeSelected(ide_explorer_build.trees[0]));
}

// A name typed into a row: asked, the words in ideNamed under the ask's number.
system ide_explorer_renamed
    after ide_explorer_buttons
    each event r of TreeRenamed
{
    if (r.tree.id != ide_explorer_build.trees[0].id) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestRename, 1u, r.key);
    ide_explorer_build.named[0] = r.name0;
    ide_explorer_build.named[1] = r.name1;
    ide_explorer_build.named[2] = r.name2;
    ide_explorer_build.named[3] = uint4(n + 1u, r.key, 0u, 0u);
}

// When the code takes the keys, the tree lets go of them (and when the tree takes them, the host takes them from the
// code: ideAck says so).
system ide_explorer_focus
    after ide_explorer_renamed
    once
{
    uint focus = ideState(ideGame[0], ideGame.count).focus;
    if (focus == IdeFocusText && ide_explorer_build.focus[0] != IdeFocusText) ui2dTreeLetGo(ide_explorer_build.trees[0]);
    ide_explorer_build.focus[0] = focus;
    for (uint i = 0u; i < 4u; i++) ideNamed[i] = ide_explorer_build.named[i];
    ideFilesAck[0] = uint4(ide_explorer_build.sent[0], 0u, 0u, 0u);
}

// The head's buttons and words, the menus' words: in the theme's colours, hidden with their tab.
system ide_explorer_paint
    after ui2d_theme_take
    each entity e (inout UiFill f, in IdeExplorerButton b)
{
    bool hov = has<UiHovered>(e), prs = has<UiPressed>(e);
    f.colour = uiQuietColour(prs, hov, false, true);
    f.border = uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
    f.borderWidth = 1.0;
}

system ide_explorer_rules
    after ui2d_theme_take
    each entity e (inout UiFill f) with IdeExplorerRule
{
    f.colour = uiColour(UiThemeEdgeSubtle);
}

system ide_explorer_words
    after ide_explorer_paint
    each entity e (inout TextLine t, in IdeExplorerWords w)
{
    textClear(t);
    ideSetText(t, ideExplorerWords(w.verb));
    t.colour = uiControlTextColour(false, true);
    at<UiNode>(e)->box = uiTextBox(t);
    at<UiNode>(parentOf(e))->box = uiControlBox(t);
}

system ide_explorer_items
    after ide_explorer_paint
    each entity e (inout TextLine t, in IdeExplorerItem w)
{
    textClear(t);
    ideSetText(t, ideExplorerItemWords(w.verb));
    t.colour = uiColour(w.verb == IdeExplorerSure ? UiThemeBad : UiThemeText);
    at<UiNode>(e)->box = uiTextBox(t);
    at<UiNode>(parentOf(e))->box = uiControlBox(t);
}

system ide_explorer_ground
    after ui2d_theme_take
    once
{
    if (ide_explorer_build.built[0] == 0u) return;
    at<UiFill>(ide_explorer_build.panel[0])->colour = uiColour(UiThemeSurface);
}

