module learn.ui_dock_demo;
use engine.input;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_dragdrop;
use ui.ui2d_dock;
use engine.text;

// DOCKABLE TABS & DRAG-DROP: the ui2d dock library piece and the generic drag-and-drop piece on one 1920x1080 stage.
// The top area is a dock (ui/ui2d_dock): four stacks of tabs across a horizontal split of two vertical splits, six tabs
// with simple panel content (a coloured swatch and a caption). Below it are two lists for generic drag-and-drop
// (ui/ui2d_dragdrop): items dragged between them move in the entity tree on the typed UiDropped event.
// The script uniform (uiDockScript, default 1) drives the demo for shots: drag "World" onto Inspector's stack strip
// (mid-drag shot: ghost, drop halo and strip preview), drag "Timeline" onto Assets' right edge (new split, source split
// collapses), drag the main splitter, and drag Item 1 from the source list into the target list. Hold any world frame
// with --pause=<frame> for a deterministic shot (before: 50, mid tab drag: 170, mid split drag: 265, mid splitter
// drag: 360, mid list drag: 445, after: 500).
// Open: ./run.sh shaders --open=Spine/learn/ui_dock_demo --shot=<png> --shot-frame=900 --pause=170

[Default(1)] uniform uint uiDockScript;

/// The drag kind of a list item.
const uint WsItemKind = 2u;
const float DkStatusEm = 15.0;

string DkTitle = "Dockable tabs & drag-drop";
string DkHelp = "click a tab - drag a tab onto a strip to move or an edge to split - drag a splitter - drag items between lists";
string DkTabScene = "Scene";
string DkTabWorld = "World";
string DkTabAssets = "Assets";
string DkTabInspector = "Inspector";
string DkTabConsole = "Console";
string DkTabTimeline = "Timeline";
string DkCapScene = "Scene graph";
string DkCapWorld = "World map";
string DkCapAssets = "Asset browser";
string DkCapInspector = "Properties";
string DkCapConsole = "Output log";
string DkCapTimeline = "Timeline";
string DkListSource = "SOURCE LIST - drag a row";
string DkListTarget = "TARGET LIST - drop here (UiDropMove)";
string DkItem1 = "Item 1 - draggable row";
string DkItem2 = "Item 2 - draggable row";
string DkItem3 = "Item 3 - draggable row";
string DkItem4 = "Item 4 - draggable row";
string DkItem5 = "Item 5 - already in target";
string DkItem6 = "Item 6 - already in target";
string DkStHead = "EVENTS  moved ";
string DkStAct = "  activated ";
string DkStRes = "  resized ";
string DkStRatio = "  ratio ";
string DkStDrop = "  drops ";
string DkStZone = "  last zone ";

public tag WsBack;
public tag WsList;
public component WsItem { uint id; }
component WsLabel { uint slot; }

uint wsByte(uint word, uint i) { return (word >> ((i & 3u) * 8u)) & 0xFFu; }

system ws_state once
{
    list uint s[16];        // 0 built; 1 moves, 2 activations, 3 resizes, 4 drops, 5 last zone
    list float f[4];        // 0 last split ratio
    list Entity splits[8];
    list Entity stacks[4];
    list Entity tabs[8];
    list Entity buttons[8];
    list Entity lists[2];
    list Entity items[8];
    list Entity statusLine[1];
}

// ── Building the demo ───────────────────────────────────────────────────────
system ws_start once
{
    if (ws_state.s[0] != 0u) return;
    ws_state.s[0] = 1u;
    ws_state.f[0] = 0.5;

    // Backdrop.
    let back = spawn;
    add WsBack to back;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
    add Target(FinalFrame) to back;
    add DrawOrder(0u) to back;

    // Chrome text roots (filled by ws_fill_labels).
    let title = spawn;
    add WsLabel(slot: 0u) to title;
    add UiNode(box: uiCentred(float2(300.0, 32.0)), position: float2(960.0, 26.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to title;
    add TextLine(count: 0u, size: 24.0, colour: float4(0.92, 0.94, 1.0, 1.0)) to title;
    add Target(FinalFrame) to title;
    add DrawOrder(4u) to title;
    let help = spawn;
    add WsLabel(slot: 1u) to help;
    add UiNode(box: uiCentred(float2(900.0, 20.0)), position: float2(960.0, 58.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to help;
    add TextLine(count: 0u, size: 14.0, colour: float4(0.60, 0.64, 0.76, 1.0)) to help;
    add Target(FinalFrame) to help;
    add DrawOrder(4u) to help;

    // ── Dock root, splits and stacks ──
    let droot = spawn;
    add DockRoot to droot;
    add UiNode(box: uiCentred(float2(1860.0, 650.0)), position: float2(960.0, 435.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to droot;
    add UiFill(colour: float4(0.045, 0.052, 0.075, 1.0), radius: 10.0) to droot;
    add Target(FinalFrame) to droot;
    add DrawOrder(19u) to droot;

    let hsplit = spawn;
    add DockSplit(dir: 0u, ratio: 0.5) to hsplit;
    add UiNode(box: uiCentred(float2(1860.0, 650.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to hsplit;
    add child hsplit to droot;
    ws_state.splits[0] = hsplit;

    let lsplit = spawn;
    add DockSplit(dir: 1u, ratio: 0.5) to lsplit;
    add UiNode(box: uiCentred(float2(927.0, 650.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to lsplit;
    add child lsplit to hsplit;
    ws_state.splits[1] = lsplit;

    let rsplit = spawn;
    add DockSplit(dir: 1u, ratio: 0.5) to rsplit;
    add UiNode(box: uiCentred(float2(927.0, 650.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to rsplit;
    add child rsplit to hsplit;
    ws_state.splits[2] = rsplit;

    for (uint si = 0u; si < 4u; si++) {
        let st = spawn;
        add DockStack to st;
        add UiNode(box: uiCentred(float2(900.0, 300.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to st;
        add UiFill(colour: DockStackColour, radius: 8.0) to st;
        add Target(FinalFrame) to st;
        add DrawOrder(DockFillOrder) to st;
        ws_state.stacks[si] = st;
    }
    Entity stA = ws_state.stacks[0];
    Entity stB = ws_state.stacks[1];
    Entity stC = ws_state.stacks[2];
    Entity stD = ws_state.stacks[3];
    add child stA to lsplit;
    add child stB to lsplit;
    add child stC to rsplit;
    add child stD to rsplit;

    // ── Tabs (6): title label, header button, content panel with a swatch and caption ──
    float4 panelCols[6] = {
        float4(0.09, 0.12, 0.18, 1.0), float4(0.08, 0.13, 0.16, 1.0), float4(0.09, 0.14, 0.11, 1.0),
        float4(0.14, 0.11, 0.08, 1.0), float4(0.12, 0.09, 0.16, 1.0), float4(0.15, 0.09, 0.12, 1.0)
    };
    float4 swatchCols[6] = {
        float4(0.28, 0.45, 0.75, 1.0), float4(0.20, 0.62, 0.68, 1.0), float4(0.32, 0.66, 0.38, 1.0),
        float4(0.85, 0.58, 0.25, 1.0), float4(0.62, 0.42, 0.85, 1.0), float4(0.86, 0.36, 0.55, 1.0)
    };
    uint stackOfTab[6] = { 0u, 0u, 1u, 2u, 2u, 3u };
    for (uint ti = 0u; ti < 6u; ti++) {
        let st = entityOf(ws_state.stacks[stackOfTab[ti]].id);
        let tab = spawn;
        add DockTab to tab;
        add child tab to st;
        add UiNode(box: uiCentred(float2(900.0, 300.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to tab;
        ws_state.tabs[ti] = tab;

        let btn = spawn;
        add DockTabButton to btn;
        add child btn to tab;
        add UiNode(box: uiCentred(float2(148.0, 28.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 20u, flags: UiFlagTakesInput) to btn;
        add UiFill(colour: float4(0.095, 0.108, 0.15, 1.0), radius: 6.0) to btn;
        add Target(FinalFrame) to btn;
        add DrawOrder(30u) to btn;
        ws_state.buttons[ti] = btn;

        let tl = spawn;
        add child tl to btn;
        add WsLabel(slot: 2u + ti) to tl;
        add UiNode(box: uiCentred(float2(120.0, 20.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to tl;
        add TextLine(count: 0u, size: 15.0, colour: float4(0.90, 0.93, 1.0, 1.0)) to tl;
        add Target(FinalFrame) to tl;
        add DrawOrder(31u) to tl;

        let panel = spawn;
        add child panel to tab;
        add UiNode(box: uiCentred(float2(900.0, 250.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to panel;
        add UiContainer(flags: UiIsContainer | UiVertical, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
            padding: 12.0, spacing: 12.0, rowSpacing: 0.0, skew: 0.0) to panel;
        add UiFill(colour: panelCols[ti], radius: 8.0) to panel;
        add Target(FinalFrame) to panel;
        add DrawOrder(21u) to panel;

        let sw = spawn;
        add child sw to panel;
        add UiNode(box: uiCentred(float2(140.0, 90.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to sw;
        add UiFill(colour: swatchCols[ti], radius: 10.0) to sw;
        add Target(FinalFrame) to sw;
        add DrawOrder(22u) to sw;

        let cap = spawn;
        add child cap to panel;
        add WsLabel(slot: 8u + ti) to cap;
        add UiNode(box: uiCentred(float2(240.0, 26.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to cap;
        add TextLine(count: 0u, size: 18.0, colour: float4(0.86, 0.90, 0.98, 1.0)) to cap;
        add Target(FinalFrame) to cap;
        add DrawOrder(23u) to cap;
    }

    // ── Two lists for generic drag-and-drop ──
    for (uint li = 0u; li < 2u; li++) {
        let hd = spawn;
        add WsLabel(slot: 14u + li) to hd;
        add UiNode(box: uiCentred(float2(360.0, 22.0)), position: li == 0u ? float2(260.0, 790.0) : float2(1180.0, 790.0),
            turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to hd;
        add TextLine(count: 0u, size: 16.0, colour: float4(0.96, 0.84, 0.46, 1.0)) to hd;
        add Target(FinalFrame) to hd;
        add DrawOrder(4u) to hd;

        let lp = spawn;
        add UiNode(box: uiCentred(float2(880.0, 230.0)), position: li == 0u ? float2(500.0, 925.0) : float2(1420.0, 925.0),
            turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to lp;
        add UiContainer(flags: UiIsContainer | UiVertical, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
            padding: 20.0, spacing: 8.0, rowSpacing: 0.0, skew: 0.0) to lp;
        add UiFill(colour: float4(0.06, 0.07, 0.10, 1.0), radius: 10.0) to lp;
        add Target(FinalFrame) to lp;
        add DrawOrder(21u) to lp;
        add WsList to lp;
        add UiDropTarget(accepts: WsItemKind) to lp;
        add UiDropMove to lp;
        ws_state.lists[li] = lp;
    }

    for (uint ii = 0u; ii < 6u; ii++) {
        let it = spawn;
        add UiNode(box: uiCentred(float2(840.0, 38.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 5u, flags: UiFlagTakesInput) to it;
        add UiFill(colour: float4(0.12, 0.15, 0.22, 1.0), radius: 6.0) to it;
        add Target(FinalFrame) to it;
        add DrawOrder(22u) to it;
        add UiDragSource(kind: WsItemKind, payload: it) to it;
        add WsItem(id: ii) to it;
        Entity targetList = ws_state.lists[0];
        if (ii >= 4u) targetList = ws_state.lists[1];
        add child it to targetList;
        ws_state.items[ii] = it;

        let il = spawn;
        add child il to it;
        add WsLabel(slot: 16u + ii) to il;
        add UiNode(box: uiCentred(float2(200.0, 24.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to il;
        add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(16.0, 0.0), flags: 1u, pad: 0.0) to il;
        add TextLine(count: 0u, size: 16.0, colour: float4(0.88, 0.91, 0.98, 1.0)) to il;
        add Target(FinalFrame) to il;
        add DrawOrder(23u) to il;
    }

    // Status line (rewritten each frame from the event counters).
    let status = spawn;
    add UiNode(box: uiCentred(float2(400.0, 20.0)), position: float2(960.0, 1056.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to status;
    add TextLine(count: 0u, size: DkStatusEm, colour: float4(0.88, 0.90, 0.96, 1.0)) to status;
    add Target(FinalFrame) to status;
    add DrawOrder(4u) to status;
    ws_state.statusLine[0] = status;
}

// ── Static labels: fill each TextLine once from its string and size its box ──
system ws_fill_labels
    each entity e (in WsLabel l)
{
    TextLine t = get<TextLine>(e);
    if (t.count != 0u) return;
    textClear(t);
    if (l.slot == 0u) { for (uint k = 0u; k < DkTitleLength; k++) textPut(t, wsByte(DkTitle[k >> 2u], k)); }
    else if (l.slot == 1u) { for (uint k = 0u; k < DkHelpLength; k++) textPut(t, wsByte(DkHelp[k >> 2u], k)); }
    else if (l.slot == 2u) { for (uint k = 0u; k < DkTabSceneLength; k++) textPut(t, wsByte(DkTabScene[k >> 2u], k)); }
    else if (l.slot == 3u) { for (uint k = 0u; k < DkTabWorldLength; k++) textPut(t, wsByte(DkTabWorld[k >> 2u], k)); }
    else if (l.slot == 4u) { for (uint k = 0u; k < DkTabAssetsLength; k++) textPut(t, wsByte(DkTabAssets[k >> 2u], k)); }
    else if (l.slot == 5u) { for (uint k = 0u; k < DkTabInspectorLength; k++) textPut(t, wsByte(DkTabInspector[k >> 2u], k)); }
    else if (l.slot == 6u) { for (uint k = 0u; k < DkTabConsoleLength; k++) textPut(t, wsByte(DkTabConsole[k >> 2u], k)); }
    else if (l.slot == 7u) { for (uint k = 0u; k < DkTabTimelineLength; k++) textPut(t, wsByte(DkTabTimeline[k >> 2u], k)); }
    else if (l.slot == 8u) { for (uint k = 0u; k < DkCapSceneLength; k++) textPut(t, wsByte(DkCapScene[k >> 2u], k)); }
    else if (l.slot == 9u) { for (uint k = 0u; k < DkCapWorldLength; k++) textPut(t, wsByte(DkCapWorld[k >> 2u], k)); }
    else if (l.slot == 10u) { for (uint k = 0u; k < DkCapAssetsLength; k++) textPut(t, wsByte(DkCapAssets[k >> 2u], k)); }
    else if (l.slot == 11u) { for (uint k = 0u; k < DkCapInspectorLength; k++) textPut(t, wsByte(DkCapInspector[k >> 2u], k)); }
    else if (l.slot == 12u) { for (uint k = 0u; k < DkCapConsoleLength; k++) textPut(t, wsByte(DkCapConsole[k >> 2u], k)); }
    else if (l.slot == 13u) { for (uint k = 0u; k < DkCapTimelineLength; k++) textPut(t, wsByte(DkCapTimeline[k >> 2u], k)); }
    else if (l.slot == 14u) { for (uint k = 0u; k < DkListSourceLength; k++) textPut(t, wsByte(DkListSource[k >> 2u], k)); }
    else if (l.slot == 15u) { for (uint k = 0u; k < DkListTargetLength; k++) textPut(t, wsByte(DkListTarget[k >> 2u], k)); }
    else if (l.slot == 16u) { for (uint k = 0u; k < DkItem1Length; k++) textPut(t, wsByte(DkItem1[k >> 2u], k)); }
    else if (l.slot == 17u) { for (uint k = 0u; k < DkItem2Length; k++) textPut(t, wsByte(DkItem2[k >> 2u], k)); }
    else if (l.slot == 18u) { for (uint k = 0u; k < DkItem3Length; k++) textPut(t, wsByte(DkItem3[k >> 2u], k)); }
    else if (l.slot == 19u) { for (uint k = 0u; k < DkItem4Length; k++) textPut(t, wsByte(DkItem4[k >> 2u], k)); }
    else if (l.slot == 20u) { for (uint k = 0u; k < DkItem5Length; k++) textPut(t, wsByte(DkItem5[k >> 2u], k)); }
    else if (l.slot == 21u) { for (uint k = 0u; k < DkItem6Length; k++) textPut(t, wsByte(DkItem6[k >> 2u], k)); }
    set<TextLine>(e, t);
    at<UiNode>(e)->box = uiTextBox(t.count, t.size);
}

// ── Skins: tab headers by active/hover/pressed, list items by hover/pressed ──
system ws_skin
    each entity e (inout UiFill f) with DockTabButton
{
    Entity tab = parentOf(e);
    bool active = has<DockTab>(tab) && has<DockTabActive>(tab);
    float4 c = active ? float4(0.15, 0.22, 0.39, 1.0) : float4(0.095, 0.108, 0.15, 1.0);
    if (has<UiHovered>(e)) c = active ? float4(0.18, 0.26, 0.45, 1.0) : float4(0.12, 0.15, 0.22, 1.0);
    if (has<UiPressed>(e)) c = float4(0.22, 0.32, 0.55, 1.0);
    f.colour = c;
}

system ws_item_skin
    each entity e (inout UiFill f) with WsItem
{
    if (has<UiPressed>(e)) f.colour = float4(0.22, 0.32, 0.55, 1.0);
    else if (has<UiHovered>(e)) f.colour = float4(0.16, 0.20, 0.31, 1.0);
    else f.colour = float4(0.12, 0.15, 0.22, 1.0);
}

// ── The scripted demo (world frames; hold any with --pause=<frame>) ─────────
system ws_script once
{
    if (uiDockScript == 0u) return;
    uint f = frameIndex;

    // Drag "World" (stack A tab 2) onto stack C's strip: move.
    if (f == 140u) { Entity b = ws_state.buttons[1]; if (b.id != 0xFFFFFFFFu) ui2dDragBegin(b, float2(255.0, 125.0)); }
    if (f == 148u) ui2dDragTo(float2(1400.0, 125.0));
    if (f == 194u) ui2dDragEnd();

    // Drag "Timeline" (stack D) onto stack B's right edge: split stack B; stack D collapses.
    if (f == 240u) { Entity b = ws_state.buttons[5]; if (b.id != 0xFFFFFFFFu) ui2dDragBegin(b, float2(1038.0, 453.0)); }
    if (f == 244u) ui2dDragTo(float2(912.0, 600.0));
    if (f == 290u) ui2dDragEnd();

    // Drag the main splitter from ratio 0.5 to ~0.62.
    if (f == 350u) {
        Entity spl = ui2dDockSplitterOf(ws_state.splits[0]);
        ui2dDockSplitterDown(spl, float2(960.0, 435.0));
    }
    if (f == 354u) ui2dDockSplitterMove(float2(990.0, 435.0));
    if (f == 358u) ui2dDockSplitterMove(float2(1030.0, 435.0));
    if (f == 362u) ui2dDockSplitterMove(float2(1070.0, 435.0));
    if (f == 366u) ui2dDockSplitterMove(float2(1110.0, 435.0));
    if (f == 370u) ui2dDockSplitterMove(float2(1150.0, 435.0));
    if (f == 374u) ui2dDockSplitterMove(float2(1182.0, 435.0));
    if (f == 378u) ui2dDockSplitterUp();

    // Drag Item 1 from the source list into the target list.
    if (f == 420u) { Entity it = ws_state.items[0]; if (it.id != 0xFFFFFFFFu) ui2dDragBegin(it, float2(500.0, 849.0)); }
    if (f == 424u) ui2dDragTo(float2(1420.0, 925.0));
    if (f == 470u) ui2dDragEnd();
}

// ── Event records for the status line ───────────────────────────────────────
system ws_on_moved each event m of DockTabMoved
{
    uint prev;
    InterlockedAdd(ws_state.s[1], 1u, prev);
    ws_state.s[5] = m.zone;
}

system ws_on_activated each event a of DockTabActivated
{
    uint prev;
    InterlockedAdd(ws_state.s[2], 1u, prev);
}

system ws_on_resized each event r of DockSplitResized
{
    uint prev;
    InterlockedAdd(ws_state.s[3], 1u, prev);
    ws_state.f[0] = r.ratio;
}

system ws_on_drop each event d of UiDropped
{
    if (d.kind != WsItemKind) return;
    if (!has<WsItem>(d.payload) || !has<WsList>(d.target)) return;
    uint prev;
    InterlockedAdd(ws_state.s[4], 1u, prev);
}

system ws_status once
{
    if (ws_state.s[0] == 0u) return;
    Entity se = ws_state.statusLine[0];
    if (!has<TextLine>(se)) return;
    TextLine t = get<TextLine>(se);
    textClear(t);
    t.size = DkStatusEm;
    t.colour = float4(0.88, 0.90, 0.96, 1.0);
    for (uint k = 0u; k < DkStHeadLength; k++) textPut(t, wsByte(DkStHead[k >> 2u], k));
    textUint(t, ws_state.s[1]);
    for (uint k = 0u; k < DkStActLength; k++) textPut(t, wsByte(DkStAct[k >> 2u], k));
    textUint(t, ws_state.s[2]);
    for (uint k = 0u; k < DkStResLength; k++) textPut(t, wsByte(DkStRes[k >> 2u], k));
    textUint(t, ws_state.s[3]);
    for (uint k = 0u; k < DkStRatioLength; k++) textPut(t, wsByte(DkStRatio[k >> 2u], k));
    textFixed(t, ws_state.f[0], 2u);
    for (uint k = 0u; k < DkStDropLength; k++) textPut(t, wsByte(DkStDrop[k >> 2u], k));
    textUint(t, ws_state.s[4]);
    for (uint k = 0u; k < DkStZoneLength; k++) textPut(t, wsByte(DkStZone[k >> 2u], k));
    textUint(t, ws_state.s[5]);
    set<TextLine>(se, t);
    at<UiNode>(se)->box = uiTextBox(t.count, t.size);
}

system ws_back each fragment px of entity e with WsBack
{
    float2 p = px.uv * 2.0 - 1.0;
    float3 c = lerp(float3(0.055, 0.06, 0.10), float3(0.018, 0.02, 0.038), saturate(length(p * float2(0.8, 1.0))));
    c += float3(0.035, 0.02, 0.06) * (0.5 + 0.5 * sin(time * 0.25 + p.x * 2.0 + p.y));
    merge float4(c, 1.0) into e.target with blend mix;
}
