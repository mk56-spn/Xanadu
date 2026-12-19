module ide.layout;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_theme;
use ui.ui2d_dock;
use ide.asks;
use ide.words;

// The panels' entities hold a little over the usual 32 MB; asked for at once, the world doesn't grow in its first frames.
world { pool: 134217728 }

// The shader IDE's layout (Docs/engine.md step 7): one ui2d dock over the whole body under the header, every panel a
// tab of it. The game's panel (ide.game_panel) is the GAME tab's content, the explorer (ide.explorer) the EXPLORER tab's,
// the game's entity tree (ide.world) the WORLD tab's, INSPECT (ide.inspect) and RESOURCES (ide.resources) theirs; the
// panels still drawn by the host on the CPU (the code, DATA, PERF, OUTPUT, and the code's problems and values under
// INSPECT, which ide.inspect holds a slot for) are tabs whose content is an IdeSlot, which the dock sizes and hides
// like any content and ide.asks reports in idePlaces, where the host draws them. As each panel moves onto the Spine its
// slot becomes its tree. The first layout: the explorer and resources over WORLD on the left; the game in the middle
// over the inspector and the docks; the code on the right. Tabs drag to any stack or edge, and splitters resize. A
// panel's command asks the world to show it (IdeAskShow), bringing its tab forward. The dock's stacks are see-through
// so the host's panels show under them; the tab strips, splitters and drop previews draw over.

const uint IdeTabs = 9u;

const uint4 IdeSayTabGame = uint4(0x454D4147u, 0x00000000u, 0x00000000u, 0x00000000u);       // "GAME"
const uint4 IdeSayTabExplorer = uint4(0x4C505845u, 0x5245524Fu, 0x00000000u, 0x00000000u);   // "EXPLORER"
const uint4 IdeSayTabResources = uint4(0x4F534552u, 0x45435255u, 0x00000053u, 0x00000000u);  // "RESOURCES"
const uint4 IdeSayTabCode = uint4(0x45444F43u, 0x00000000u, 0x00000000u, 0x00000000u);       // "CODE"
const uint4 IdeSayTabInspect = uint4(0x50534E49u, 0x00544345u, 0x00000000u, 0x00000000u);    // "INSPECT"
const uint4 IdeSayTabData = uint4(0x41544144u, 0x00000000u, 0x00000000u, 0x00000000u);       // "DATA"
const uint4 IdeSayTabPerf = uint4(0x46524550u, 0x00000000u, 0x00000000u, 0x00000000u);       // "PERF"
const uint4 IdeSayTabOutput = uint4(0x5054554Fu, 0x00005455u, 0x00000000u, 0x00000000u);     // "OUTPUT"
const uint4 IdeSayTabWorld = uint4(0x4C524F57u, 0x00000044u, 0x00000000u, 0x00000000u);      // "WORLD"

uint4 ideTabWords(uint slot)
{
    if (slot == IdeSlotViewport) return IdeSayTabGame;
    if (slot == IdeSlotExplorer) return IdeSayTabExplorer;
    if (slot == IdeSlotResources) return IdeSayTabResources;
    if (slot == IdeSlotCode) return IdeSayTabCode;
    if (slot == IdeSlotInspect) return IdeSayTabInspect;
    if (slot == IdeSlotData) return IdeSayTabData;
    if (slot == IdeSlotPerf) return IdeSayTabPerf;
    if (slot == IdeSlotWorld) return IdeSayTabWorld;
    return IdeSayTabOutput;
}

/// A tab header's label: its tab's slot.
public component IdeTabLabel {
    uint slot;
}
/// The 2px accent indicator bar along the top of an active tab header.
public tag IdeTabAccent;

// The dock is kept between runs (user://shader-ide/dock): ide_layout_report sends it out as rows each frame, the host
// writes them when they change, and at start sends back what it kept, from which ide_layout_build builds the dock.
// A row is (kind, a, b, 0) in preorder: a split (IdeDockSplit, dir, ratio as asuint) followed by its two panes; a stack
// (IdeDockStack, its number of tabs) followed by its tabs; a tab (IdeDockTab, its slot, 1 if in front).
const uint IdeDockRows = 32u;
const uint IdeDockSplit = 1u;
const uint IdeDockStack = 2u;
const uint IdeDockTab = 3u;

/// What the host kept: row 0 is (1, how many rows follow, 0, 0) once it has looked (no rows: the first layout).
inbox uint4 ideDockWas[33];
/// The dock now: row 0 is (how many rows follow, 0, 0, 0).
outbox uint4 ideDock[33];

/// The first layout, as rows: the explorer and resources over the world on the left; the game over the inspector,
/// OUTPUT, DATA and PERF in the middle; the code on the right.
const uint IdeDockFirstRows = 18u;
uint4 ideDockFirst(uint i)
{
    uint4 rows[18] = {
        uint4(IdeDockSplit, 0u, asuint(0.165), 0u),
        uint4(IdeDockSplit, 1u, asuint(0.55), 0u),
        uint4(IdeDockStack, 2u, 0u, 0u), uint4(IdeDockTab, IdeSlotExplorer, 1u, 0u), uint4(IdeDockTab, IdeSlotResources, 0u, 0u),
        uint4(IdeDockStack, 1u, 0u, 0u), uint4(IdeDockTab, IdeSlotWorld, 1u, 0u),
        uint4(IdeDockSplit, 0u, asuint(0.555), 0u),
        uint4(IdeDockSplit, 1u, asuint(0.66), 0u),
        uint4(IdeDockStack, 1u, 0u, 0u), uint4(IdeDockTab, IdeSlotViewport, 1u, 0u),
        uint4(IdeDockStack, 4u, 0u, 0u), uint4(IdeDockTab, IdeSlotInspect, 1u, 0u), uint4(IdeDockTab, IdeSlotOutput, 0u, 0u),
        uint4(IdeDockTab, IdeSlotData, 0u, 0u), uint4(IdeDockTab, IdeSlotPerf, 0u, 0u),
        uint4(IdeDockStack, 1u, 0u, 0u), uint4(IdeDockTab, IdeSlotCode, 1u, 0u) };
    return rows[min(i, IdeDockFirstRows - 1u)];
}

/// Which tabs rows hold (a bit a slot) when they make one whole dock: splits with two panes and ratios the dock allows,
/// stacks of at least one tab and only tabs, each tab's slot at most once, nothing left over or wanting; else
/// IdeDockBad. A dock kept before a tab was added lacks it: ide_layout_build adds it.
const uint IdeDockBad = 0x80000000u;
uint ideDockSeen(uint4 rows[IdeDockRows], uint count)
{
    if (count == 0u) return IdeDockBad;
    uint wants[IdeDockRows + 1u];
    bool inStack[IdeDockRows + 1u];
    wants[0] = 1u;
    inStack[0] = false;
    uint depth = 1u;
    uint seen = 0u;
    for (uint r = 0u; r < count; r++) {
        while (depth > 1u && wants[depth - 1u] == 0u) depth--;
        if (wants[depth - 1u] == 0u) return IdeDockBad;
        wants[depth - 1u]--;
        uint4 row = rows[r];
        bool tab = row.x == IdeDockTab;
        if (tab != inStack[depth - 1u]) return IdeDockBad;
        if (tab) {
            if (row.y >= IdeTabs || (seen & (1u << row.y)) != 0u) return IdeDockBad;
            seen |= 1u << row.y;
            continue;
        }
        if (depth > IdeDockRows) return IdeDockBad;
        if (row.x == IdeDockSplit) {
            float ratio = asfloat(row.z);
            if (row.y > 1u || !(ratio >= 0.08 && ratio <= 0.92)) return IdeDockBad;
            wants[depth] = 2u;
            inStack[depth] = false;
        } else if (row.x == IdeDockStack) {
            if (row.y == 0u || row.y > IdeTabs) return IdeDockBad;
            wants[depth] = row.y;
            inStack[depth] = true;
        } else return IdeDockBad;
        depth++;
    }
    for (uint d = 0u; d < depth; d++) if (wants[d] != 0u) return IdeDockBad;
    return seen;
}

// The dock, once: root, splits, stacks, and a tab a panel with its header; a slot's tab holds its IdeSlot. tabs: each
// slot's tab (the GAME tab at IdeSlotViewport, where ide.game_panel puts its tree). The dock brings each stack's first
// tab forward.
system ide_layout_build
    once
{
    list Entity root[1];
    list Entity tabs[9];
    list uint built[1];
    if (built[0] != 0u || ideDockWas.count == 0u) return;
    built[0] = 1u;

    float2 size = ideState(ideGame[0], ideGame.count).size;
    let dock = spawn;
    add DockRoot to dock;
    add UiNode(box: uiCentred(size), position: size * 0.5, turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to dock;
    root[0] = dock;

    // The rows to build: the kept layout when it reads as a whole dock with each tab at most once, else the first one.
    uint4 rows[IdeDockRows];
    uint count = min(ideDockWas.count - 1u, IdeDockRows);
    for (uint i = 0u; i < count; i++) rows[i] = ideDockWas[i + 1u];
    uint seen = ideDockSeen(rows, count);
    if (seen == IdeDockBad || count + IdeTabs > IdeDockRows) {
        count = IdeDockFirstRows;
        for (uint i = 0u; i < count; i++) rows[i] = ideDockFirst(i);
        seen = (1u << IdeTabs) - 1u;
    }
    // A tab the kept dock lacks (added since it was kept) goes behind the others in the explorer's stack (the first
    // stack without it).
    uint stack = IdeDockRows, last = IdeDockRows;
    for (uint r = 0u; r < count; r++) {
        if (rows[r].x == IdeDockStack) {
            last = r;
            if (stack == IdeDockRows) stack = r;
        }
        if (rows[r].x == IdeDockTab && rows[r].y == IdeSlotExplorer) stack = last;
    }
    for (uint slot = 0u; slot < IdeTabs; slot++) {
        if ((seen & (1u << slot)) != 0u || stack == IdeDockRows) continue;
        uint at = stack + 1u + rows[stack].y;
        for (uint r = count; r > at; r--) rows[r] = rows[r - 1u];
        rows[at] = uint4(IdeDockTab, slot, 0u, 0u);
        rows[stack].y = rows[stack].y + 1u;
        count++;
    }

    // Preorder: each row takes the next free place under the innermost parent that still wants children.
    Entity parents[IdeDockRows + 1u];
    uint wants[IdeDockRows + 1u];
    parents[0] = dock;
    wants[0] = 1u;
    uint depth = 1u;
    for (uint r = 0u; r < count; r++) {
        while (depth > 1u && wants[depth - 1u] == 0u) depth--;
        Entity parent = parents[depth - 1u];
        wants[depth - 1u]--;
        uint4 row = rows[r];
        if (row.x == IdeDockSplit) {
            let split = spawn;
            add child split to parent;
            add DockSplit(dir: row.y, ratio: asfloat(row.z)) to split;
            add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to split;
            parents[depth] = split;
            wants[depth] = 2u;
            depth++;
            continue;
        }
        if (row.x == IdeDockStack) {
            let stack = spawn;
            add child stack to parent;
            add DockStack to stack;
            add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to stack;
            add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to stack;
            add DrawOrder(DockFillOrder) to stack;
            parents[depth] = stack;
            wants[depth] = row.y;
            depth++;
            continue;
        }
        uint which = row.y;
        let tab = spawn;
        add child tab to parent;
        add DockTab to tab;
        if (row.z != 0u) add DockTabActive to tab;
        add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to tab;
        tabs[which] = tab;

        let head = spawn;
        add child head to tab;
        add DockTabButton to head;
        add UiNode(box: uiCentred(float2(DockTabWidth, DockTabHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 20u, flags: UiFlagTakesInput) to head;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to head;
        add DrawOrder(30u) to head;
        let words = spawn;
        add child words to head;
        add UiNode(box: uiCentred(float2(8.0, 8.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
        add IdeTabLabel(slot: which) to words;
        add DrawOrder(31u) to words;
        let accent = spawn;
        add child accent to head;
        add UiNode(box: uiCentred(float2(DockTabWidth, 2.0)), position: float2(0.0, -DockTabHeight * 0.5 + 1.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagIgnores | UiFlagHidden) to accent;
        add UiFill(colour: uiColour(UiThemeAccent), radius: 0.0) to accent;
        add IdeTabAccent to accent;
        add DrawOrder(32u) to accent;

        if (which == IdeSlotViewport || which == IdeSlotExplorer || which == IdeSlotWorld || which == IdeSlotInspect || which == IdeSlotResources) continue;
        let slot = spawn;
        add child slot to tab;
        add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to slot;
        add IdeSlot(which: which) to slot;
    }
}

// Every frame: the dock as rows in ideDock, for the host to keep while they change: row 0 says how many follow, then
// the tree in preorder (splits, stacks, tabs; the library's splitters, drop zones and the tabs' contents left out).
system ide_layout_report
    after ide_layout_build
    once
{
    if (ide_layout_build.built[0] == 0u) return;
    uint nodes[IdeDockRows];
    uint top = 0u;
    uint count = 0u;
    nodes[top++] = ide_layout_build.root[0].id;
    while (top > 0u) {
        Entity n = entityOf(nodes[--top]);
        if (!has<UiNode>(n)) continue;
        uint kids = 0u;
        if (has<DockSplit>(n)) {
            DockSplit split = *at<DockSplit>(n);
            if (count < IdeDockRows) ideDock[1u + count++] = uint4(IdeDockSplit, split.dir, asuint(split.ratio), 0u);
        } else if (has<DockStack>(n)) {
            uint cn = childCount(n);
            for (uint i = 0u; i < cn; i++) if (has<DockTab>(childAt(n, i))) kids++;
            if (count < IdeDockRows) ideDock[1u + count++] = uint4(IdeDockStack, kids, 0u, 0u);
        } else if (has<DockTab>(n)) {
            uint which = IdeTabs;
            for (uint i = 0u; i < IdeTabs; i++) if (ide_layout_build.tabs[i].id == n.id) which = i;
            if (count < IdeDockRows) ideDock[1u + count++] = uint4(IdeDockTab, which, has<DockTabActive>(n) ? 1u : 0u, 0u);
            continue;
        }
        // Children last to first, so the first comes off the stack first.
        uint cn = childCount(n);
        for (uint i = cn; i > 0u; i--) {
            Entity c = childAt(n, i - 1u);
            if (c.id == 0xFFFFFFFFu || !has<UiNode>(c)) continue;
            if ((has<DockSplit>(c) || has<DockStack>(c) || has<DockTab>(c)) && top < IdeDockRows) nodes[top++] = c.id;
        }
    }
    ideDock[0] = uint4(count, 0u, 0u, 0u);
}

// Every frame: the dock over the world's area, and a panel the host asked to show brought forward.
system ide_layout_show
    after ide_layout_build, ide_asks_said
    once
{
    if (ide_layout_build.built[0] == 0u) return;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    UiNode* root = at<UiNode>(ide_layout_build.root[0]);
    float2 was = root->box.zw - root->box.xy;
    if (any(abs(was - s.size) > 0.5)) {
        root->box = uiCentred(s.size);
        root->position = s.size * 0.5;
    }
    uint shown = ide_asks.shown[0];
    if (shown != 0u) {
        ide_asks.shown[0] = 0u;
        if (shown - 1u < IdeSlots) ui2dDockActivate(ide_layout_build.tabs[shown - 1u]);
    }
}

// The dock's stacks see-through (the host's panels are under them); the splitters are the library's, in the theme.
system ide_layout_stacks
    after ui2d_theme_take
    each entity e (inout UiFill f) with DockStack
{
    f.colour = float4(0.0, 0.0, 0.0, 0.0);
}

// A tab's header: active tabs merge seamlessly into their panel surface below; inactive tabs stay clean over the
// recessed tab strip and light subtly on hover or press.
system ide_layout_heads
    after ui2d_theme_take
    each entity e (inout UiFill f) with DockTabButton
{
    bool front = has<DockTabActive>(parentOf(e));
    if (front) {
        f.colour = uiColour(UiThemeSurface);
        f.border = float4(0.0, 0.0, 0.0, 0.0);
        f.borderWidth = 0.0;
    } else if (has<UiPressed>(e)) {
        f.colour = float4(uiColour(UiThemeHover).rgb, 0.55);
        f.borderWidth = 0.0;
    } else if (has<UiHovered>(e)) {
        f.colour = float4(uiColour(UiThemeHover).rgb, 0.32);
        f.borderWidth = 0.0;
    } else {
        f.colour = float4(0.0, 0.0, 0.0, 0.0);
        f.borderWidth = 0.0;
    }
    f.radius = 0.0;
}

// Active tab top accent bar: spans the tab header width along its top edge.
system ide_layout_accents
    after ide_layout_heads
    each entity e (inout UiNode n, inout UiFill f) with IdeTabAccent
{
    Entity head = parentOf(e);
    bool front = has<DockTabActive>(parentOf(head));
    float w = has<UiNode>(head) ? max(get<UiNode>(head).box.z - get<UiNode>(head).box.x, 1.0) : DockTabWidth;
    n.box = uiCentred(float2(w, 2.0));
    n.position = float2(0.0, -DockTabHeight * 0.5 + 1.0);
    n.flags = front ? UiFlagIgnores : (UiFlagIgnores | UiFlagHidden);
    f.colour = uiColour(UiThemeAccent);
}

// A tab's words: bright when active, crisp on hover, calm dimmed text behind.
system ide_layout_labels
    after ide_layout_heads
    each entity e (inout TextLine t, in IdeTabLabel l)
{
    Entity head = parentOf(e);
    bool front = has<DockTabActive>(parentOf(head));
    bool hov = has<UiHovered>(head);
    textClear(t);
    ideSay(t, ideTabWords(l.slot));
    t.colour = uiColour(front ? UiThemeTextBright : hov ? UiThemeText : UiThemeTextDim);
    at<UiNode>(e)->box = uiTextBox(t);
}
