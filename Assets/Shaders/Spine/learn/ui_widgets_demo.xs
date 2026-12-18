module learn.ui_widgets_demo;
use engine.input;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_menu;
use ui.ui2d_table;
use ui.ui2d_grid;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.font.decode;
use learn.ui_widgets_events;
use learn.ui_widgets_ui;

// UI WIDGETS: the three ui2d library pieces at 1920x1080 — a dropdown menu (with a nested submenu), a sortable
// virtualised table of 100,000 rows, and a virtualised thumbnail grid — all entities laid out, hit and drawn by ui2d's
// GPU systems with signals crossing the Spine as typed events.
//
// Open: ./run.sh shaders --open=Spine/learn/ui_widgets --shot=... --size=1080 (or --fill).
// The script uniform runs the demo itself (opens the menu, sorts, scrolls and selects the table and grid); any real
// input stops it. The table is sorted by Score descending, scrolled to row ~50,000 and has a range/toggle selection;
// the grid is scrolled and has two tiles selected; the menu is open on its Layout submenu.

/// 1: the demo drives itself; 0: off. Fixed addresses in richBytes for this stack's chrome and menu labels.
public const uint WsStatusAt = 16384u;
public const uint WsTitleAt = 17408u;
public const uint WsHelpAt = 17664u;
public const uint WsTableLabelAt = 18048u;
public const uint WsGridLabelAt = 18176u;
public const uint WsButtonLabelAt = 18304u;
public const uint WsDynAt = 18432u;
public const uint WsGridArtCount = 16u;
public const uint WsGridArtSize = 96u;
public const uint WsGridItemCount = 600u;
public const uint WsGrowBatch = 8192u;
public const uint WsSliderDone = 0xFFFFFFFFu;

public const uint WsChosen = 11u;
public const uint WsTableSelKind = 12u;
public const uint WsTableSelCount = 13u;
public const uint WsTableSelIdx = 14u;
public const uint WsGridSelKind = 15u;
public const uint WsGridSelCount = 16u;
public const uint WsGridSelIdx = 17u;
public const uint WsDragIdx = 18u;
public const uint WsTable = 1u;
public const uint WsGrid = 2u;
public const uint WsReady = 6u;
public const uint WsRowsMade = 7u;

/// How many table rows to grow (at most TableMaxRows: 100,000 gives the 100k test).
[Default(100000)] uniform uint uiWidgetsRows;
/// 1: the demo drives itself (opens the menu, sorts, scrolls and selects the table and grid); 0: off; real input stops it.
[Default(1)] uniform uint uiWidgetsScript;

public tag WsBack;
public component WsArt { uint kind; }

pool Surface widgetArt[16] { format: rgba16f, size: (96, 96), life: multi_frame };

string WsTitle = "[b][color=#e8ebff]UI widgets[/color][/b]  [color=#7d86ab]dropdown menu · sortable virtualised table · thumbnail grid — laid out, hit and drawn on the GPU[/color]";
string WsHelp = "[color=#6d7699]Menu: click the button, click items or use Up/Down, Right, Enter, Left, Escape (an outside press closes it) · Table: click a header to sort, drag its right edge to resize, click / Shift-click / Ctrl-click rows, wheel scrolls · Grid: click / Shift-click / Ctrl-click tiles, drag a tile for drag-start, wheel scrolls[/color]";
string WsTableLabel = "[b][color=#cfd6ff]Sortable table[/color][/b]  [color=#7d86ab]100,000 rows, 24 row entities[/color]";
string WsGridLabel = "[b][color=#cfd6ff]Thumbnails[/color][/b]  [color=#7d86ab]surface tiles, 600 items, 24 entities[/color]";
string WsButtonLabel = "[b][color=#e8ebff]View options[/color][/b]  [color=#7d86ab]v[/color]";
string WsLayoutLabel = "[color=#d7dcf2]Layout[/color]  [color=#7d86ab]>[/color]";
string WsThemeLabel = "[color=#d7dcf2]Theme[/color]  [color=#7d86ab]>[/color]";
string WsAutoLabel = "[color=#d7dcf2]Auto refresh[/color]";
string WsResetLabel = "[color=#d7dcf2]Reset panel[/color]";
string WsGridOpt = "[color=#d7dcf2]Grid[/color]";
string WsListOpt = "[color=#d7dcf2]List[/color]";
string WsColsOpt = "[color=#d7dcf2]Columns[/color]";
string WsMidnightOpt = "[color=#d7dcf2]Midnight[/color]";
string WsDawnOpt = "[color=#d7dcf2]Dawn[/color]";
string WsForestOpt = "[color=#d7dcf2]Forest[/color]";

system ws_state once
{
    list uint s[24];
    list Entity menuRoot[1];
    list Entity menuButton[1];
    list Entity menuItems[12];
    list Entity menuLists[3];
    list Entity tableRoot[1];
    list Entity gridRoot[1];
}

uint wsHash(uint a, uint b)
{
    uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u;
    h ^= h >> 15u; h *= 0x2C1B3C6Du; h ^= h >> 12u; h *= 0x297A2D39u; h ^= h >> 15u;
    return h;
}

// ── The demo script ─────────────────────────────────────────────────────────
// The script drives the demo for shots: it writes the widgets' request state (open menu, sort, scroll, pending
// selection) the same systems read from real input, and touches no events. The systems that own the handles are later
// in this file, so it has no incoming order edges in either module order.
system ws_script once
{
    if (uiWidgetsScript == 0u) return;
    uint ready = ws_grow.scriptReady[0];
    if (ready == 0u) return;
    uint since = frameIndex - (ready - 1u);
    Entity none = { 0xFFFFFFFFu, 0u };
    Entity menuE = ws_state.menuRoot[0];
    Entity tableE = ws_state.tableRoot[0];
    Entity gridE = ws_state.gridRoot[0];

    if (since == 8u) {
        // open the menu on its top list
        ui2d_menu_state.hasOpen[0] = 1u;
        ui2d_menu_state.openMenu[0] = menuE;
        ui2d_menu_state.depth[0] = 1u;
        ui2d_menu_state.activeList[0] = ws_state.menuLists[0];
        ui2d_menu_state.highlight[0] = ws_state.menuItems[0];
    } else if (since == 12u) {
        // simulate choosing the "Dawn" item (value 202) and closing
        ws_state.s[WsChosen] = 202u;
        ui2d_menu_state.hasOpen[0] = 0u;
        ui2d_menu_state.depth[0] = 0u;
    } else if (since == 20u) {
        // reopen
        ui2d_menu_state.hasOpen[0] = 1u;
        ui2d_menu_state.openMenu[0] = menuE;
        ui2d_menu_state.depth[0] = 1u;
        ui2d_menu_state.activeList[0] = ws_state.menuLists[0];
        ui2d_menu_state.highlight[0] = ws_state.menuItems[0];
    } else if (since == 24u) {
        // hover / open the Layout submenu: top item Layout highlighted, first submenu item Grid highlighted
        ui2d_menu_state.hasOpen[0] = 1u;
        ui2d_menu_state.openMenu[0] = menuE;
        ui2d_menu_state.depth[0] = 2u;
        ui2d_menu_state.activeList[0] = ws_state.menuLists[0];
        ui2d_menu_state.highlight[0] = ws_state.menuItems[0];
        ui2d_menu_state.activeList[1] = ws_state.menuLists[1];
        ui2d_menu_state.highlight[1] = ws_state.menuItems[4];
    } else if (since == 32u) {
        if (has<TableRoot>(tableE)) {
            TableRoot* tr = at<TableRoot>(tableE);
            tr->sortCol = 1u;
            tr->sortAsc = 1u;
        }
    } else if (since == 36u) {
        if (has<TableRoot>(tableE)) at<TableRoot>(tableE)->sortAsc = 0u;
    } else if (since == 40u) {
        if (has<TableRoot>(tableE)) at<TableRoot>(tableE)->scroll = 49992.0 * 32.0;
    } else if (since == 46u) {
        ui2d_table_state.sel[2] = 1u;
        ui2d_table_state.sel[3] = 49996u;
        ui2d_table_state.sel[4] = 1u;
        ui2d_table_state.pendingTable[0] = tableE;
        ui2d_table_state.pendingRow[0] = none;
        ui2d_table_state.pendingItem[0] = none;
    } else if (since == 48u) {
        ui2d_table_state.sel[2] = 2u;
        ui2d_table_state.sel[3] = 50002u;
        ui2d_table_state.sel[4] = 1u;
        ui2d_table_state.pendingTable[0] = tableE;
        ui2d_table_state.pendingRow[0] = none;
        ui2d_table_state.pendingItem[0] = none;
    } else if (since == 50u) {
        ui2d_table_state.sel[2] = 3u;
        ui2d_table_state.sel[3] = 49998u;
        ui2d_table_state.sel[4] = 1u;
        ui2d_table_state.pendingTable[0] = tableE;
        ui2d_table_state.pendingRow[0] = none;
        ui2d_table_state.pendingItem[0] = none;
    } else if (since == 56u) {
        if (has<GridRoot>(gridE)) at<GridRoot>(gridE)->scroll = 5.0 * 148.0;
    } else if (since == 60u) {
        ui2d_grid_state.sel[2] = 1u;
        ui2d_grid_state.sel[3] = 17u;
        ui2d_grid_state.sel[4] = 1u;
        ui2d_grid_state.pendingGrid[0] = gridE;
        ui2d_grid_state.pendingTile[0] = none;
        ui2d_grid_state.pendingItem[0] = none;
    } else if (since == 62u) {
        ui2d_grid_state.sel[2] = 3u;
        ui2d_grid_state.sel[3] = 22u;
        ui2d_grid_state.sel[4] = 1u;
        ui2d_grid_state.pendingGrid[0] = gridE;
        ui2d_grid_state.pendingTile[0] = none;
        ui2d_grid_state.pendingItem[0] = none;
    }
}

system ws_start once
{
    list Entity handleMenuButton[1];
    list Entity handleMenuItems[12];
    list Entity handleTable[1];
    list Entity handleGrid[1];

    if (ws_state.s[0] != 0u) return;
    ws_state.s[0] = 1u;
    uint* bytes = richBytes.slot(0u);

    let back = spawn;
    add WsBack to back;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
    add Target(FinalFrame) to back;
    add DrawOrder(0u) to back;

    // Chrome texts: copied into their fixed slots.
    for (uint k = 0u; k < (WsTitleLength + 3u) / 4u; k++) richBytes[WsTitleAt / 4u + k] = WsTitle[k];
    let title = spawn;
    add RichText(first: WsTitleAt, count: WsTitleLength, size: 25.0, spacing: 1.05, colour: float4(0.92, 0.94, 1.0, 1.0)) to title;
    add RichState() to title;
    add DrawRect(rect: float4(60.0, 20.0, 1800.0, 44.0)) to title;
    add Target(FinalFrame) to title;
    add DrawOrder(4u) to title;

    for (uint k = 0u; k < (WsHelpLength + 3u) / 4u; k++) richBytes[WsHelpAt / 4u + k] = WsHelp[k];
    let help = spawn;
    add RichText(first: WsHelpAt, count: WsHelpLength, size: 15.0, spacing: 1.05, colour: float4(0.75, 0.78, 0.88, 1.0)) to help;
    add RichState() to help;
    add DrawRect(rect: float4(60.0, 64.0, 1800.0, 28.0)) to help;
    add Target(FinalFrame) to help;
    add DrawOrder(4u) to help;

    for (uint k = 0u; k < (WsTableLabelLength + 3u) / 4u; k++) richBytes[WsTableLabelAt / 4u + k] = WsTableLabel[k];
    let tlab = spawn;
    add RichText(first: WsTableLabelAt, count: WsTableLabelLength, size: 17.0, spacing: 1.0, colour: float4(0.88, 0.90, 0.96, 1.0)) to tlab;
    add RichState() to tlab;
    add DrawRect(rect: float4(560.0, 164.0, 700.0, 28.0)) to tlab;
    add Target(FinalFrame) to tlab;
    add DrawOrder(4u) to tlab;

    for (uint k = 0u; k < (WsGridLabelLength + 3u) / 4u; k++) richBytes[WsGridLabelAt / 4u + k] = WsGridLabel[k];
    let glab = spawn;
    add RichText(first: WsGridLabelAt, count: WsGridLabelLength, size: 17.0, spacing: 1.0, colour: float4(0.88, 0.90, 0.96, 1.0)) to glab;
    add RichState() to glab;
    add DrawRect(rect: float4(1280.0, 164.0, 600.0, 28.0)) to glab;
    add Target(FinalFrame) to glab;
    add DrawOrder(4u) to glab;

    // The status card and its line.
    let card = spawn;
    add UiNode(box: uiCentred(float2(1800.0, 232.0)), position: float2(960.0, 920.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 1u, flags: 0u) to card;
    add UiFill(colour: float4(0.075, 0.085, 0.12, 1.0), radius: 12.0) to card;
    add Target(FinalFrame) to card;
    add DrawOrder(1u) to card;

    let status = spawn;
    add RichText(first: WsStatusAt, count: 768u, size: 21.0, spacing: 1.25, colour: float4(0.88, 0.90, 0.96, 1.0)) to status;
    add RichState() to status;
    add DrawRect(rect: float4(84.0, 824.0, 1752.0, 190.0)) to status;
    add Target(FinalFrame) to status;
    add DrawOrder(4u) to status;
    ws_state.s[5] = status.id + 1u;

    // Thumbnail art surfaces: one small surface per art kind, each drawn by its own look entity.
    for (uint k = 0u; k < WsGridArtCount; k++) {
        let art = spawn;
        add WsArt(kind: k) to art;
        add DrawRect(rect: float4(0.0, 0.0, float(WsGridArtSize), float(WsGridArtSize))) to art;
        add Target(widgetArt.slot(k)) to art;
        add DrawOrder(0u) to art;
    }

    // The table and the grid: data roots; rows are grown over the next frames by ws_grow.
    let te = spawn;
    add TableRoot(at: float2(560.0, 196.0), size: float2(700.0, 584.0), rowHeight: 32.0, headerHeight: 40.0,
        widths: float4(250.0, 160.0, 150.0, 140.0), rowCount: 0u, source: 0u, sortCol: 0u, sortAsc: 1u, revision: 0u, scroll: 0.0) to te;
    ws_state.tableRoot[0] = te;
    ws_start.handleTable[0] = te;
    ws_state.s[WsTable] = te.id + 1u;

    let ge = spawn;
    add GridRoot(at: float2(1280.0, 196.0), size: float2(600.0, 580.0), tileW: 175.0, tileH: 136.0, gap: 12.0,
        scroll: 0.0, itemCount: WsGridItemCount, revision: 1u) to ge;
    ws_state.gridRoot[0] = ge;
    ws_start.handleGrid[0] = ge;
    ws_state.s[WsGrid] = ge.id + 1u;
    for (uint k = 0u; k < WsGridItemCount; k++) {
        let it = spawn;
        add GridItem(id: k) to it;
        add GridThumb(target: widgetArt.slot(k % WsGridArtCount)) to it;
    }

    // ── The dropdown menu ──
    let root = spawn;
    add UiNode(box: uiCentred(float2(280.0, 44.0)), position: float2(200.0, 130.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 10u, flags: 0u) to root;
    add UiMenuRoot to root;
    ws_state.menuRoot[0] = root;
    ws_state.s[3] = root.id + 1u;

    for (uint k = 0u; k < (WsButtonLabelLength + 3u) / 4u; k++) richBytes[WsButtonLabelAt / 4u + k] = WsButtonLabel[k];
    let btn = spawn;
    add child btn to root;
    add UiNode(box: uiCentred(float2(280.0, 44.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 11u, flags: UiFlagTakesInput) to btn;
    add UiFill(colour: float4(0.13, 0.15, 0.21, 1.0), radius: 8.0) to btn;
    add Target(FinalFrame) to btn;
    add DrawOrder(5u) to btn;
    add UiMenuButton to btn;
    add UiMenuOwner(target: root) to btn;
    ws_state.menuButton[0] = btn;
    ws_start.handleMenuButton[0] = btn;

    let blab = spawn;
    add child blab to btn;
    add UiNode(box: uiCentred(float2(252.0, 25.2)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to blab;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(14.0, 0.0), flags: 1u, pad: 0.0) to blab;
    add RichText(first: WsButtonLabelAt, count: WsButtonLabelLength, size: 19.0, spacing: 1.0, colour: float4(0.92, 0.94, 1.0, 1.0), align: 0u) to blab;
    add RichState() to blab;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to blab;
    add Target(FinalFrame) to blab;
    add DrawOrder(7u) to blab;
    add UiMenuOwner(target: root) to blab;
    add UiMenuLabel(full: WsButtonLabelLength) to blab;

    let top = spawn;
    add child top to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 12u, flags: 0u) to top;
    add UiContainer(flags: UiIsContainer | UiVertical | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStart,
        columns: 0u, padding: 4.0, spacing: 2.0, rowSpacing: 2.0, skew: 0.0) to top;
    add UiAnchor(point: float2(0.0, 1.0), pivot: float2(0.0, 0.0), inset: float2(0.0, 6.0), flags: 1u, pad: 0.0) to top;
    add UiFill(colour: float4(0.085, 0.095, 0.135, 0.98), radius: 8.0) to top;
    add Target(FinalFrame) to top;
    add DrawOrder(5u) to top;
    add UiMenuList(level: 0u, shown: 0u) to top;
    add UiMenuOwner(target: root) to top;
    ws_state.menuLists[0] = top;

    uint cursor = WsDynAt;

    // item 0: Layout (submenu at level 1)
    let it0 = spawn;
    add child it0 to top;
    add UiNode(box: uiCentred(float2(252.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 20u, flags: UiFlagTakesInput | UiFlagHidden) to it0;
    add UiFill(colour: float4(0.13, 0.145, 0.20, 1.0), radius: 5.0) to it0;
    add Target(FinalFrame) to it0;
    add DrawOrder(6u) to it0;
    add UiMenuItem(value: 10u, level: 0u) to it0;
    add UiMenuOwner(target: root) to it0;
    ws_state.menuItems[0] = it0;
    ws_start.handleMenuItems[0] = it0;
    for (uint k = 0u; k < (WsLayoutLabelLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsLayoutLabel[k];
    let l0 = spawn;
    add child l0 to it0;
    add UiNode(box: uiCentred(float2(228.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l0;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l0;
    add RichText(first: cursor, count: WsLayoutLabelLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l0;
    add RichState() to l0;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l0;
    add Target(FinalFrame) to l0;
    add DrawOrder(7u) to l0;
    add UiMenuOwner(target: root) to l0;
    add UiMenuLabel(full: WsLayoutLabelLength) to l0;
    cursor += 64u;

    let sub1 = spawn;
    add child sub1 to it0;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 13u, flags: 0u) to sub1;
    add UiContainer(flags: UiIsContainer | UiVertical | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStart,
        columns: 0u, padding: 4.0, spacing: 2.0, rowSpacing: 2.0, skew: 0.0) to sub1;
    add UiAnchor(point: float2(1.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(4.0, 0.0), flags: 1u, pad: 0.0) to sub1;
    add UiFill(colour: float4(0.075, 0.085, 0.125, 0.98), radius: 8.0) to sub1;
    add Target(FinalFrame) to sub1;
    add DrawOrder(6u) to sub1;
    add UiMenuList(level: 1u, shown: 0u) to sub1;
    add UiMenuOwner(target: root) to sub1;
    ws_state.menuLists[1] = sub1;

    let it4 = spawn;
    add child it4 to sub1;
    add UiNode(box: uiCentred(float2(212.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 21u, flags: UiFlagTakesInput | UiFlagHidden) to it4;
    add UiFill(colour: float4(0.11, 0.12, 0.17, 1.0), radius: 5.0) to it4;
    add Target(FinalFrame) to it4;
    add DrawOrder(7u) to it4;
    add UiMenuItem(value: 101u, level: 1u) to it4;
    add UiMenuOwner(target: root) to it4;
    ws_state.menuItems[4] = it4;
    ws_start.handleMenuItems[4] = it4;
    for (uint k = 0u; k < (WsGridOptLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsGridOpt[k];
    let l4 = spawn;
    add child l4 to it4;
    add UiNode(box: uiCentred(float2(188.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l4;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l4;
    add RichText(first: cursor, count: WsGridOptLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l4;
    add RichState() to l4;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l4;
    add Target(FinalFrame) to l4;
    add DrawOrder(8u) to l4;
    add UiMenuOwner(target: root) to l4;
    add UiMenuLabel(full: WsGridOptLength) to l4;
    cursor += 64u;

    let it5 = spawn;
    add child it5 to sub1;
    add UiNode(box: uiCentred(float2(212.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 21u, flags: UiFlagTakesInput | UiFlagHidden) to it5;
    add UiFill(colour: float4(0.11, 0.12, 0.17, 1.0), radius: 5.0) to it5;
    add Target(FinalFrame) to it5;
    add DrawOrder(7u) to it5;
    add UiMenuItem(value: 102u, level: 1u) to it5;
    add UiMenuOwner(target: root) to it5;
    ws_state.menuItems[5] = it5;
    ws_start.handleMenuItems[5] = it5;
    for (uint k = 0u; k < (WsListOptLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsListOpt[k];
    let l5 = spawn;
    add child l5 to it5;
    add UiNode(box: uiCentred(float2(188.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l5;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l5;
    add RichText(first: cursor, count: WsListOptLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l5;
    add RichState() to l5;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l5;
    add Target(FinalFrame) to l5;
    add DrawOrder(8u) to l5;
    add UiMenuOwner(target: root) to l5;
    add UiMenuLabel(full: WsListOptLength) to l5;
    cursor += 64u;

    let it6 = spawn;
    add child it6 to sub1;
    add UiNode(box: uiCentred(float2(212.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 21u, flags: UiFlagTakesInput | UiFlagHidden) to it6;
    add UiFill(colour: float4(0.11, 0.12, 0.17, 1.0), radius: 5.0) to it6;
    add Target(FinalFrame) to it6;
    add DrawOrder(7u) to it6;
    add UiMenuItem(value: 103u, level: 1u) to it6;
    add UiMenuOwner(target: root) to it6;
    ws_state.menuItems[6] = it6;
    ws_start.handleMenuItems[6] = it6;
    for (uint k = 0u; k < (WsColsOptLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsColsOpt[k];
    let l6 = spawn;
    add child l6 to it6;
    add UiNode(box: uiCentred(float2(188.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l6;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l6;
    add RichText(first: cursor, count: WsColsOptLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l6;
    add RichState() to l6;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l6;
    add Target(FinalFrame) to l6;
    add DrawOrder(8u) to l6;
    add UiMenuOwner(target: root) to l6;
    add UiMenuLabel(full: WsColsOptLength) to l6;
    cursor += 64u;

    // item 1: Theme (submenu at level 1)
    let it1 = spawn;
    add child it1 to top;
    add UiNode(box: uiCentred(float2(252.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 20u, flags: UiFlagTakesInput | UiFlagHidden) to it1;
    add UiFill(colour: float4(0.13, 0.145, 0.20, 1.0), radius: 5.0) to it1;
    add Target(FinalFrame) to it1;
    add DrawOrder(6u) to it1;
    add UiMenuItem(value: 20u, level: 0u) to it1;
    add UiMenuOwner(target: root) to it1;
    ws_state.menuItems[1] = it1;
    ws_start.handleMenuItems[1] = it1;
    for (uint k = 0u; k < (WsThemeLabelLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsThemeLabel[k];
    let l1 = spawn;
    add child l1 to it1;
    add UiNode(box: uiCentred(float2(228.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l1;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l1;
    add RichText(first: cursor, count: WsThemeLabelLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l1;
    add RichState() to l1;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l1;
    add Target(FinalFrame) to l1;
    add DrawOrder(7u) to l1;
    add UiMenuOwner(target: root) to l1;
    add UiMenuLabel(full: WsThemeLabelLength) to l1;
    cursor += 64u;

    let sub2 = spawn;
    add child sub2 to it1;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 13u, flags: 0u) to sub2;
    add UiContainer(flags: UiIsContainer | UiVertical | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStart,
        columns: 0u, padding: 4.0, spacing: 2.0, rowSpacing: 2.0, skew: 0.0) to sub2;
    add UiAnchor(point: float2(1.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(4.0, 0.0), flags: 1u, pad: 0.0) to sub2;
    add UiFill(colour: float4(0.075, 0.085, 0.125, 0.98), radius: 8.0) to sub2;
    add Target(FinalFrame) to sub2;
    add DrawOrder(6u) to sub2;
    add UiMenuList(level: 1u, shown: 0u) to sub2;
    add UiMenuOwner(target: root) to sub2;
    ws_state.menuLists[2] = sub2;

    let it7 = spawn;
    add child it7 to sub2;
    add UiNode(box: uiCentred(float2(212.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 21u, flags: UiFlagTakesInput | UiFlagHidden) to it7;
    add UiFill(colour: float4(0.11, 0.12, 0.17, 1.0), radius: 5.0) to it7;
    add Target(FinalFrame) to it7;
    add DrawOrder(7u) to it7;
    add UiMenuItem(value: 201u, level: 1u) to it7;
    add UiMenuOwner(target: root) to it7;
    ws_state.menuItems[7] = it7;
    ws_start.handleMenuItems[7] = it7;
    for (uint k = 0u; k < (WsMidnightOptLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsMidnightOpt[k];
    let l7 = spawn;
    add child l7 to it7;
    add UiNode(box: uiCentred(float2(188.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l7;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l7;
    add RichText(first: cursor, count: WsMidnightOptLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l7;
    add RichState() to l7;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l7;
    add Target(FinalFrame) to l7;
    add DrawOrder(8u) to l7;
    add UiMenuOwner(target: root) to l7;
    add UiMenuLabel(full: WsMidnightOptLength) to l7;
    cursor += 64u;

    let it8 = spawn;
    add child it8 to sub2;
    add UiNode(box: uiCentred(float2(212.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 21u, flags: UiFlagTakesInput | UiFlagHidden) to it8;
    add UiFill(colour: float4(0.11, 0.12, 0.17, 1.0), radius: 5.0) to it8;
    add Target(FinalFrame) to it8;
    add DrawOrder(7u) to it8;
    add UiMenuItem(value: 202u, level: 1u) to it8;
    add UiMenuOwner(target: root) to it8;
    ws_state.menuItems[8] = it8;
    ws_start.handleMenuItems[8] = it8;
    for (uint k = 0u; k < (WsDawnOptLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsDawnOpt[k];
    let l8 = spawn;
    add child l8 to it8;
    add UiNode(box: uiCentred(float2(188.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l8;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l8;
    add RichText(first: cursor, count: WsDawnOptLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l8;
    add RichState() to l8;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l8;
    add Target(FinalFrame) to l8;
    add DrawOrder(8u) to l8;
    add UiMenuOwner(target: root) to l8;
    add UiMenuLabel(full: WsDawnOptLength) to l8;
    cursor += 64u;

    let it9 = spawn;
    add child it9 to sub2;
    add UiNode(box: uiCentred(float2(212.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 21u, flags: UiFlagTakesInput | UiFlagHidden) to it9;
    add UiFill(colour: float4(0.11, 0.12, 0.17, 1.0), radius: 5.0) to it9;
    add Target(FinalFrame) to it9;
    add DrawOrder(7u) to it9;
    add UiMenuItem(value: 203u, level: 1u) to it9;
    add UiMenuOwner(target: root) to it9;
    ws_state.menuItems[9] = it9;
    ws_start.handleMenuItems[9] = it9;
    for (uint k = 0u; k < (WsForestOptLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsForestOpt[k];
    let l9 = spawn;
    add child l9 to it9;
    add UiNode(box: uiCentred(float2(188.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l9;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l9;
    add RichText(first: cursor, count: WsForestOptLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l9;
    add RichState() to l9;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l9;
    add Target(FinalFrame) to l9;
    add DrawOrder(8u) to l9;
    add UiMenuOwner(target: root) to l9;
    add UiMenuLabel(full: WsForestOptLength) to l9;
    cursor += 64u;

    // item 2: Auto refresh
    let it2 = spawn;
    add child it2 to top;
    add UiNode(box: uiCentred(float2(252.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 20u, flags: UiFlagTakesInput | UiFlagHidden) to it2;
    add UiFill(colour: float4(0.13, 0.145, 0.20, 1.0), radius: 5.0) to it2;
    add Target(FinalFrame) to it2;
    add DrawOrder(6u) to it2;
    add UiMenuItem(value: 30u, level: 0u) to it2;
    add UiMenuOwner(target: root) to it2;
    ws_state.menuItems[2] = it2;
    ws_start.handleMenuItems[2] = it2;
    for (uint k = 0u; k < (WsAutoLabelLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsAutoLabel[k];
    let l2 = spawn;
    add child l2 to it2;
    add UiNode(box: uiCentred(float2(228.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l2;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l2;
    add RichText(first: cursor, count: WsAutoLabelLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l2;
    add RichState() to l2;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l2;
    add Target(FinalFrame) to l2;
    add DrawOrder(7u) to l2;
    add UiMenuOwner(target: root) to l2;
    add UiMenuLabel(full: WsAutoLabelLength) to l2;
    cursor += 64u;

    // item 3: Reset panel
    let it3 = spawn;
    add child it3 to top;
    add UiNode(box: uiCentred(float2(252.0, 32.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 20u, flags: UiFlagTakesInput | UiFlagHidden) to it3;
    add UiFill(colour: float4(0.13, 0.145, 0.20, 1.0), radius: 5.0) to it3;
    add Target(FinalFrame) to it3;
    add DrawOrder(6u) to it3;
    add UiMenuItem(value: 40u, level: 0u) to it3;
    add UiMenuOwner(target: root) to it3;
    ws_state.menuItems[3] = it3;
    ws_start.handleMenuItems[3] = it3;
    for (uint k = 0u; k < (WsResetLabelLength + 3u) / 4u; k++) richBytes[(cursor + k * 4u) / 4u] = WsResetLabel[k];
    let l3 = spawn;
    add child l3 to it3;
    add UiNode(box: uiCentred(float2(228.0, 23.85)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to l3;
    add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(12.0, 0.0), flags: 1u, pad: 0.0) to l3;
    add RichText(first: cursor, count: WsResetLabelLength, size: 18.0, spacing: 1.0, colour: float4(0.86, 0.88, 0.95, 1.0), align: 0u) to l3;
    add RichState() to l3;
    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to l3;
    add Target(FinalFrame) to l3;
    add DrawOrder(7u) to l3;
    add UiMenuOwner(target: root) to l3;
    add UiMenuLabel(full: WsResetLabelLength) to l3;
}

// ── Growing the table rows ──────────────────────────────────────────────────
system ws_grow
    after ws_start
    once
{
    list uint scriptReady[1];

    if (ws_state.s[WsReady] != 0u) return;
    uint target = min(uiWidgetsRows, TableMaxRows);
    uint made = ws_state.s[WsRowsMade];
    uint end = min(target, made + WsGrowBatch);
    for (uint i = made; i < end; i++) {
        let e = spawn;
        uint h1 = wsHash(i, 11u);
        uint h2 = wsHash(i, 23u);
        uint h3 = wsHash(i, 37u);
        add TableRow(id: i, x: 50.0 + float(h1 % 10000u) / 100.0, y: 1.0 + float(h2 % 4000u) / 100.0,
            z: float(h3 % 60000u) / 100.0) to e;
    }
    ws_state.s[WsRowsMade] = end;
    if (end >= target) {
        ws_state.s[WsReady] = frameIndex + 1u;
        ws_grow.scriptReady[0] = frameIndex + 1u;
        Entity te = ws_start.handleTable[0];
        if (has<TableRoot>(te)) {
            at<TableRoot>(te)->rowCount = target;
            at<TableRoot>(te)->revision = 1u;
        }
    }
}

// ── Looks: backdrop and procedural thumbnail surfaces ───────────────────────
system ws_back each fragment px of entity e with WsBack
{
    float2 p = px.uv * 2.0 - 1.0;
    float3 c = lerp(float3(0.055, 0.06, 0.10), float3(0.018, 0.02, 0.038), saturate(length(p * float2(0.8, 1.0))));
    c += float3(0.035, 0.02, 0.06) * (0.5 + 0.5 * sin(time * 0.25 + p.x * 2.0 + p.y));
    merge float4(c, 1.0) into e.target with blend mix;
}

system ws_art each fragment px of entity e (in WsArt a)
{
    float2 uv = px.uv;
    float h = frac(float(a.kind) * 0.381966 + 0.07);
    float3 base = 0.5 + 0.5 * cos(6.2831853 * (h + float3(0.0, 0.33, 0.67)));
    float3 c = lerp(base * 0.32, base * 0.92, uv.y);
    uint m = a.kind % 4u;
    float2 p = uv * 2.0 - 1.0;
    if (m == 0u) {
        c += 0.10 * sin((uv.x + uv.y) * 30.0);
    } else if (m == 1u) {
        float2 g = floor(uv * 5.0);
        c *= 0.74 + 0.26 * frac((g.x + g.y) * 0.5);
    } else if (m == 2u) {
        float r = length(p);
        c = lerp(c, float3(1.0, 0.95, 0.8), (1.0 - smoothstep(0.12, 0.17, abs(r - 0.45))) * 0.55);
    } else {
        float w = sin(p.x * 5.0 + time * 0.4) * 0.22;
        c += float3(0.16, 0.18, 0.22) * smoothstep(0.10, 0.0, abs(p.y - w));
    }
    float r = length(p - float2(0.0, 0.05));
    c += float3(0.18, 0.20, 0.24) * saturate(1.0 - r * 2.2);
    merge float4(saturate(c), 1.0) into e.target with blend mix;
}
