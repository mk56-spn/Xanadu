module ide.layout;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_theme;
use ui.ui2d_dock;
use ide.asks;
use ide.words;

// The shader IDE's layout (Docs/engine.md step 7): one ui2d dock over the whole body under the header, every panel a
// tab of it. The game's panel (ide.game_panel) is the GAME tab's content and the explorer (ide.explorer) the EXPLORER
// tab's; the panels still drawn by the host on the CPU (the resources, the code, the inspector, DATA, PERF and OUTPUT)
// are tabs whose content is an IdeSlot,
// which the dock sizes and hides like any content and ide.asks reports in idePlaces, where the host draws them. As each
// panel moves onto the Spine its slot becomes its tree. The first layout: the explorer and resources on the left; the
// game in the middle over the inspector and the docks; the code on the right. Tabs drag to any stack or edge, and
// splitters resize. A panel's command asks the world to show it (IdeAskShow), bringing its tab forward. The dock's
// stacks are see-through so the host's panels show under them; the tab strips, splitters and drop previews draw over.

const float IdeTabEm = 11.0;

/// A tab: its slot (IdeSlot*; the GAME tab is IdeSlotViewport's) and the stack it starts in.
const uint IdeTabs = 8u;
uint2 ideTabAt(uint i)
{
    // Stacks: 0 left, 1 the middle's top, 2 the middle's bottom, 3 right.
    uint2 rows[8] = {
        uint2(IdeSlotExplorer, 0u), uint2(IdeSlotResources, 0u),
        uint2(IdeSlotViewport, 1u),
        uint2(IdeSlotInspect, 2u), uint2(IdeSlotOutput, 2u), uint2(IdeSlotData, 2u), uint2(IdeSlotPerf, 2u),
        uint2(IdeSlotCode, 3u) };
    return rows[min(i, IdeTabs - 1u)];
}

const uint4 IdeSayTabGame = uint4(0x454D4147u, 0x00000000u, 0x00000000u, 0x00000000u);       // "GAME"
const uint4 IdeSayTabExplorer = uint4(0x4C505845u, 0x5245524Fu, 0x00000000u, 0x00000000u);   // "EXPLORER"
const uint4 IdeSayTabResources = uint4(0x4F534552u, 0x45435255u, 0x00000053u, 0x00000000u);  // "RESOURCES"
const uint4 IdeSayTabCode = uint4(0x45444F43u, 0x00000000u, 0x00000000u, 0x00000000u);       // "CODE"
const uint4 IdeSayTabInspect = uint4(0x50534E49u, 0x00544345u, 0x00000000u, 0x00000000u);    // "INSPECT"
const uint4 IdeSayTabData = uint4(0x41544144u, 0x00000000u, 0x00000000u, 0x00000000u);       // "DATA"
const uint4 IdeSayTabPerf = uint4(0x46524550u, 0x00000000u, 0x00000000u, 0x00000000u);       // "PERF"
const uint4 IdeSayTabOutput = uint4(0x5054554Fu, 0x00005455u, 0x00000000u, 0x00000000u);     // "OUTPUT"

uint4 ideTabWords(uint slot)
{
    if (slot == IdeSlotViewport) return IdeSayTabGame;
    if (slot == IdeSlotExplorer) return IdeSayTabExplorer;
    if (slot == IdeSlotResources) return IdeSayTabResources;
    if (slot == IdeSlotCode) return IdeSayTabCode;
    if (slot == IdeSlotInspect) return IdeSayTabInspect;
    if (slot == IdeSlotData) return IdeSayTabData;
    if (slot == IdeSlotPerf) return IdeSayTabPerf;
    return IdeSayTabOutput;
}

/// A tab header's label: its tab's slot.
public component IdeTabLabel {
    uint slot;
}

// The dock, once: root, splits, stacks, and a tab a panel with its header; a slot's tab holds its IdeSlot. tabs: each
// slot's tab (the GAME tab at IdeSlotViewport, where ide.game_panel puts its tree). The dock brings each stack's first
// tab forward.
system ide_layout_build
    once
{
    list Entity root[1];
    list Entity tabs[8];
    list uint built[1];
    if (built[0] != 0u) return;
    built[0] = 1u;

    float2 size = ideState(ideGame[0], ideGame.count).size;
    let dock = spawn;
    add DockRoot to dock;
    add UiNode(box: uiCentred(size), position: size * 0.5, turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to dock;
    root[0] = dock;

    // left | (middle | right); the middle is the game over the docks. Each split's two panes in order.
    let outer = spawn;
    add child outer to dock;
    add DockSplit(dir: 0u, ratio: 0.165) to outer;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to outer;
    let left = spawn;
    add child left to outer;
    add DockStack to left;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to left;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to left;
    add DrawOrder(DockFillOrder) to left;
    let rest = spawn;
    add child rest to outer;
    add DockSplit(dir: 0u, ratio: 0.555) to rest;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rest;
    let middle = spawn;
    add child middle to rest;
    add DockSplit(dir: 1u, ratio: 0.66) to middle;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to middle;
    let top = spawn;
    add child top to middle;
    add DockStack to top;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to top;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to top;
    add DrawOrder(DockFillOrder) to top;
    let bottom = spawn;
    add child bottom to middle;
    add DockStack to bottom;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to bottom;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to bottom;
    add DrawOrder(DockFillOrder) to bottom;
    let right = spawn;
    add child right to rest;
    add DockStack to right;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to right;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to right;
    add DrawOrder(DockFillOrder) to right;
    Entity stacks[4] = { left, top, bottom, right };

    for (uint i = 0u; i < IdeTabs; i++) {
        uint2 t = ideTabAt(i);
        Entity stack = stacks[t.y];
        let tab = spawn;
        add child tab to stack;
        add DockTab to tab;
        add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to tab;
        tabs[t.x] = tab;

        let head = spawn;
        add child head to tab;
        add DockTabButton to head;
        add UiNode(box: uiCentred(float2(DockTabWidth - 2.0, DockTabHeight - 2.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 20u, flags: UiFlagTakesInput) to head;
        add UiFill(colour: uiColour(UiThemeButton), radius: 3.0) to head;
        add DrawOrder(30u) to head;
        let words = spawn;
        add child words to head;
        add UiNode(box: uiCentred(float2(8.0, 8.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: IdeTabEm, colour: uiColour(UiThemeText)) to words;
        add IdeTabLabel(slot: t.x) to words;
        add DrawOrder(31u) to words;

        if (t.x == IdeSlotViewport || t.x == IdeSlotExplorer) continue;
        let slot = spawn;
        add child slot to tab;
        add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to slot;
        add IdeSlot(which: t.x) to slot;
    }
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

// The dock's chrome in the IDE's theme: stacks see-through (the host's panels are under them), splitters the edge colour.
system ide_layout_stacks
    after ui2d_theme_take
    each entity e (inout UiFill f) with DockStack
{
    f.colour = float4(0.0, 0.0, 0.0, 0.0);
}

system ide_layout_splitters
    after ui2d_theme_take
    each entity e (inout UiFill f) with DockSplitter
{
    f.colour = has<UiPressed>(e) ? uiColour(UiThemeAccent) : has<UiHovered>(e) ? uiColour(UiThemeHover) : uiColour(UiThemeEdge);
}

// A tab's header: lit while its tab is in front, by hover and press otherwise.
system ide_layout_heads
    after ui2d_theme_take
    each entity e (inout UiFill f) with DockTabButton
{
    bool front = has<DockTabActive>(parentOf(e));
    float4 c = uiColour(front ? UiThemeLit : UiThemeButton);
    if (has<UiPressed>(e)) c = uiColour(UiThemePressed);
    else if (has<UiHovered>(e) && !front) c = uiColour(UiThemeHover);
    f.colour = c;
}

// A tab's words, coloured by whether its tab is in front.
system ide_layout_labels
    after ide_layout_heads
    each entity e (inout TextLine t, in IdeTabLabel l)
{
    bool front = has<DockTabActive>(parentOf(parentOf(e)));
    textClear(t);
    ideSay(t, ideTabWords(l.slot));
    t.colour = uiColour(front ? UiThemeTextLit : UiThemeTextDim);
    at<UiNode>(e)->box = uiTextBox(t);
}
