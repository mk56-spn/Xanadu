module ui.ui2d_dock;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_dragdrop;
use ui.ui2d_theme;
use engine.input;
use engine.rich.rich;

// Dockable tabs on ui2d. A DockRoot UiNode holds a tree of splits (DockSplit, horizontal or vertical, with a draggable
// splitter ratio) whose leaves are stacks (DockStack); a stack holds tabs (DockTab: a UiNode child of the stack), each
// tab holding its header node (DockTabButton) and its content nodes (any ui2d subtree). Clicking a tab's header makes
// it the stack's active tab (DockTabActive) and shows its content, hiding the other tabs' content through the existing
// UiFlagHidden hide mechanism (RichText counts saved and zeroed too). Dragging a tab header starts a UiDragSource drag
// (ui2d_dragdrop, kind DockDragKind): every stack has five UiDropTarget zones (its strip band, and left/right/top/bottom
// edge bands); dropping on a stack's strip moves the tab there, dropping on an edge splits that stack on that side, with
// a preview overlay while dragging. A stack emptied by a move collapses (its parent split is replaced by its sibling).
// Every layout change is an entity-tree change, so a tab's content moves with it; the structure is components and tags
// ([Saved]), ready for scenes. Typed events: DockTabMoved, DockTabActivated, DockSplitResized.
//
// App contract: one DockRoot entity; DockRoot, DockSplit and DockStack are plain UiNodes (no UiContainer); each split
// has exactly two pane children (DockSplit or DockStack) in tree order; each stack's children are tabs; each tab has a
// header child tagged DockTabButton (usually with a label) and zero or more content UiNodes (usually one container).
// Tab content is drawn above DockFillOrder; the library's chrome uses DockSplitterOrder and DockPreviewOrder.

/// The drag kind of a docked tab (a bit for UiDragSource/UiDropTarget).
public const uint DockDragKind = 1u;
/// Drop zones of a stack: its tab strip (moves the tab into the stack) and its four edges (splits the stack).
public const uint DockZoneInto = 0u;
public const uint DockZoneLeft = 1u;
public const uint DockZoneRight = 2u;
public const uint DockZoneTop = 3u;
public const uint DockZoneBottom = 4u;
/// The tab strip's height and tab header widths, the splitter's grab thickness, and the draw orders of the library's
/// chrome (stack backgrounds it spawns on a split, splitters, drop preview; drag halo and ghost follow in ui2d_dragdrop).
public const float DockTabHeight = 30.0;
public const float DockTabWidth = 64.0;     // the narrowest a tab header gets; past it, its label's width
public const float DockTabPad = 14.0;       // room each side of a tab's label
public const float DockSplitterWidth = 5.0;
public const float4 DockStackColour = float4(0.075, 0.085, 0.115, 1.0);
public const uint DockFillOrder = 20u;
public const uint DockStripOrder = 25u;
public const uint DockStripLineOrder = 26u;
public const uint DockSplitterOrder = 40u;
public const uint DockPreviewOrder = 50u;

/// A tab header's width: its label's (its first child's box) with DockTabPad each side, at least DockTabWidth.
float dockTabWidthOf(Entity head)
{
    float words = 0.0;
    if (childCount(head) > 0u) {
        Entity label = childAt(head, 0u);
        if (label.id != 0xFFFFFFFFu && has<UiNode>(label)) {
            float4 b = get<UiNode>(label).box;
            words = b.z - b.x;
        }
    }
    return max(DockTabWidth, ceil(words) + 2.0 * DockTabPad);
}

/// The dock's root UiNode.
[Saved] public tag DockRoot;
/// A split node (a UiNode): dir 0 puts the two panes side by side (horizontal), 1 stacks them (vertical); ratio is the
/// first pane's share of the room after the splitter (0.08..0.92).
[Saved] public component DockSplit {
    uint dir = 0u;
    float ratio = 0.5;
}
/// A leaf stack (a UiNode) of tabs.
[Saved] public tag DockStack;
/// A tab (a UiNode child of a stack).
[Saved] public tag DockTab;
/// Worn by the active tab of a stack.
[Saved] public tag DockTabActive;
/// A tab's header node (a child of its tab): takes input and starts the tab drag.
public tag DockTabButton;
/// The library's splitter handle between a split's two panes.
public tag DockSplitter;
/// The library's recessed tab-strip bar and its bottom hairline across each stack.
public tag DockTabStrip;
public tag DockTabStripLine;

// Per-stack drop zones (library-owned children of the stack), their rectangles kept in sync by the layout pass, and
// the state a hidden panel node needs to be shown again.
component DockDropZone { uint zone; }
component DockContentNode {
    uint baseHidden = 0u;
    uint savedCount = 0u;
    uint hiddenByDock = 0u;
}

/// A tab was moved to another stack (or reordered within its stack / split into a new stack): the tab, the stack it
/// came from, the stack it landed in (the new stack when `zone` split), and the drop zone (DockZone*).
public event DockTabMoved {
    Entity tab;
    Entity from;
    Entity to;
    uint zone;
}
/// A stack's active tab changed (or was chosen for the first time).
public event DockTabActivated {
    Entity tab;
    Entity stack;
}
/// A split's ratio changed (splitter drag or ui2dDockSetSplit).
public event DockSplitResized {
    Entity split;
    float ratio;
}

// ── Requests and state ───────────────────────────────────────────────────────
// 0 pending activation tab id + 1; 1 pending split id + 1; 2 its ratio as uint bits;
// 3 scripted splitter phase (0 none, 1 down, 2 move, 3 up); 4 its splitter id + 1.
pool Buffer uiDockReq[1] { type: uint, rows: 16 };
// 0 scripted splitter pointer (tree pixels).
pool Buffer uiDockReqAt[1] { type: float2, rows: 2 };

/// Requests that `tab` (a DockTab) become its stack's active tab; applied on the next update, raising DockTabActivated.
public void ui2dDockActivate(Entity tab) { uiDockReq[0] = tab.id + 1u; }
/// Requests that `split` (a DockSplit) take `ratio` (clamped 0.08..0.92); applied on the next update, raising
/// DockSplitResized.
public void ui2dDockSetSplit(Entity split, float ratio)
{
    uiDockReq[1] = split.id + 1u;
    uiDockReq[2] = asuint(ratio);
}
/// Scripted splitter drag: presses `splitter` (a DockSplitter) with the pointer at `at`.
public void ui2dDockSplitterDown(Entity splitter, float2 at)
{
    uiDockReq[4] = splitter.id + 1u;
    uiDockReq[3] = 1u;
    uiDockReqAt[0] = at;
}
/// Scripted splitter drag: moves the pointer to `at`.
public void ui2dDockSplitterMove(float2 at)
{
    uint ph = uiDockReq[3];
    if (ph != 0u && ph != 3u) {
        uiDockReq[3] = 2u;
        uiDockReqAt[0] = at;
    }
}
/// Scripted splitter drag: lets go.
public void ui2dDockSplitterUp()
{
    uint ph = uiDockReq[3];
    if (ph != 0u && ph != 3u) uiDockReq[3] = 3u;
}
/// The splitter handle entity of `split` (the child tagged DockSplitter), or none.
public Entity ui2dDockSplitterOf(Entity split)
{
    uint n = childCount(split);
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(split, i);
        if (c.id != 0xFFFFFFFFu && has<DockSplitter>(c)) return c;
    }
    Entity none = { 0xFFFFFFFFu, 0u };
    return none;
}

const uint DockFlagEnsure = 0u;
const uint DockFlagActivate = 1u;
const uint DockFlagCollapse = 2u;
const uint DockFlagVisibility = 3u;
const uint DockFlagLayout = 4u;
const uint DockFlagRequests = 5u;

system ui2d_dock_state once
{
    list Entity root[1];
    list uint flags[8];      // DockFlag*
    list uint seen[8];       // 0 built, 1 treeChanges, 2 root hash, 3 first layout done
    list Entity preview[1];
    list uint previewBuilt[1];
}

Entity dockNone() { Entity n = { 0xFFFFFFFFu, 0u }; return n; }
float dockClampRatio(float r) { return clamp(r, 0.08, 0.92); }

uint dockRootHash(UiNode n)
{
    uint h = 0x811C9DC5u;
    h = (h ^ asuint(n.box.x)) * 0x01000193u;
    h = (h ^ asuint(n.box.y)) * 0x01000193u;
    h = (h ^ asuint(n.box.z)) * 0x01000193u;
    h = (h ^ asuint(n.box.w)) * 0x01000193u;
    h = (h ^ asuint(n.position.x)) * 0x01000193u;
    h = (h ^ asuint(n.position.y)) * 0x01000193u;
    return h;
}

uint dockZoneRank(uint zone)
{
    if (zone == DockZoneInto) return 30u;
    if (zone == DockZoneLeft || zone == DockZoneRight) return 24u;
    return 18u;
}

float dockRatioFromPointer(Entity split, float2 pointer)
{
    UiLaid l = get<UiLaid>(split);
    UiLaidWorld lw = get<UiLaidWorld>(split);
    UiWorld w = uiUnpackWorld(lw);
    float2 sz = l.box.zw - l.box.xy;
    UiPointed pt = uiPointedAt(w, pointer, sz);
    DockSplit d = get<DockSplit>(split);
    if (d.dir == 0u) {
        float usable = max((l.box.z - l.box.x) - DockSplitterWidth, 1e-3);
        return (pt.local.x - l.box.x - DockSplitterWidth * 0.5) / usable;
    }
    float usable = max((l.box.w - l.box.y) - DockSplitterWidth, 1e-3);
    return (pt.local.y - l.box.y - DockSplitterWidth * 0.5) / usable;
}

uint dockTabCount(Entity stack)
{
    uint count = 0u;
    uint n = childCount(stack);
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(stack, i);
        if (c.id != 0xFFFFFFFFu && has<DockTab>(c)) count++;
    }
    return count;
}

// ── Changes and requests ─────────────────────────────────────────────────────
system ui2d_dock_config
    after input_ingest
    each entity r (in UiNode n) with DockRoot
{
    ui2d_dock_state.root[0] = r;
    uint h = dockRootHash(n);
    uint tc = treeChanges;
    bool rootChanged = ui2d_dock_state.seen[2] != h;
    bool treeChanged = ui2d_dock_state.seen[1] != tc;
    if (rootChanged || treeChanged || ui2d_dock_state.seen[0] == 0u) {
        if (ui2d_dock_state.seen[0] == 0u) {
            ui2d_dock_state.seen[0] = 1u;
            ui2d_dock_state.flags[DockFlagEnsure] = 1u;
            ui2d_dock_state.flags[DockFlagActivate] = 1u;
            ui2d_dock_state.flags[DockFlagVisibility] = 1u;
        }
        if (rootChanged) ui2d_dock_state.seen[2] = h;
        if (treeChanged) {
            ui2d_dock_state.seen[1] = tc;
            ui2d_dock_state.flags[DockFlagEnsure] = 1u;
            ui2d_dock_state.flags[DockFlagActivate] = 1u;
            ui2d_dock_state.flags[DockFlagCollapse] = 1u;
            ui2d_dock_state.flags[DockFlagVisibility] = 1u;
        }
        ui2d_dock_state.flags[DockFlagLayout] = 1u;
    }
    if (uiDockReq[0] != 0u) ui2d_dock_state.flags[DockFlagActivate] = 1u;
    if (uiDockReq[1] != 0u) ui2d_dock_state.flags[DockFlagRequests] = 1u;
    // A scripted splitter grab whose splitter vanished is dropped.
    uint ph = uiDockReq[3];
    if (ph != 0u && ph != 3u) {
        uint sid = uiDockReq[4];
        if (sid == 0u || !has<DockSplitter>(entityOf(sid - 1u))) uiDockReq[3] = 0u;
    }
}

system ui2d_dock_requests
    after ui2d_dock_config
    when ui2d_dock_state.flags[DockFlagRequests] != 0u
    once
{
    ui2d_dock_state.flags[DockFlagRequests] = 0u;
    uint sid = uiDockReq[1];
    uiDockReq[1] = 0u;
    if (sid == 0u) return;
    Entity split = entityOf(sid - 1u);
    if (!has<DockSplit>(split)) return;
    float r = dockClampRatio(asfloat(uiDockReq[2]));
    DockSplit* d = at<DockSplit>(split);
    if (abs(r - d->ratio) > 1e-4) {
        d->ratio = r;
        ui2d_dock_state.flags[DockFlagLayout] = 1u;
        emit DockSplitResized(split: split, ratio: r);
    }
}

// ── Chrome: splitters, drop zones, drag sources, content markers ────────────
system ui2d_dock_ensure
    after ui2d_dock_config
    when ui2d_dock_state.flags[DockFlagEnsure] != 0u
    once
{
    ui2d_dock_state.flags[DockFlagEnsure] = 0u;
    Entity root = ui2d_dock_state.root[0];
    if (root.id == 0xFFFFFFFFu || !has<DockRoot>(root)) return;
    uint nodes[1024];
    uint top = 0u;
    uint nch = childCount(root);
    for (uint i = 0u; i < nch && top < 1024u; i++) {
        Entity c = childAt(root, i);
        if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
            nodes[top++] = c.id;
    }
    bool added = false;
    while (top > 0u) {
        top--;
        Entity n = entityOf(nodes[top]);
        if (!has<UiNode>(n)) continue;
        if (has<DockSplit>(n)) {
            bool hasSpl = false;
            uint cn = childCount(n);
            for (uint i = 0u; i < cn; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<DockSplitter>(c)) hasSpl = true;
            }
            if (!hasSpl) {
                let spl = spawn;
                add DockSplitter to spl;
                add UiTakesInput to spl;
                add UiNode(box: uiCentred(float2(DockSplitterWidth, DockSplitterWidth)), position: float2(0.0, 0.0),
                    turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 60u, flags: UiFlagTakesInput) to spl;
                add UiFill(colour: float4(0.05, 0.055, 0.08, 1.0), radius: 0.0, border: float4(0.18, 0.20, 0.27, 0.7), borderWidth: 1.0) to spl;
                add Target(FinalFrame) to spl;
                add DrawOrder(DockSplitterOrder) to spl;
                add child spl to n;
                added = true;
            }
            for (uint i = 0u; i < cn && top < 1024u; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
                    nodes[top++] = c.id;
            }
        } else if (has<DockStack>(n)) {
            uint mask = 0u;
            bool hasStrip = false, hasLine = false;
            uint cn = childCount(n);
            for (uint i = 0u; i < cn; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<DockDropZone>(c)) {
                    uint z = get<DockDropZone>(c).zone;
                    if (z < 5u) mask = mask | (1u << z);
                }
                if (c.id != 0xFFFFFFFFu && has<DockTabStrip>(c)) hasStrip = true;
                if (c.id != 0xFFFFFFFFu && has<DockTabStripLine>(c)) hasLine = true;
            }
            if (!hasStrip) {
                let st = spawn;
                add UiNode(box: uiCentred(float2(1.0, DockTabHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                    owner: 0u, paintRank: 1u, flags: 0u) to st;
                add DockTabStrip to st;
                add UiFill(colour: uiColour(UiThemeInset), radius: 0.0) to st;
                add Target(FinalFrame) to st;
                add DrawOrder(DockStripOrder) to st;
                add child st to n;
                added = true;
            }
            if (!hasLine) {
                let ln = spawn;
                add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                    owner: 0u, paintRank: 2u, flags: 0u) to ln;
                add DockTabStripLine to ln;
                add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to ln;
                add Target(FinalFrame) to ln;
                add DrawOrder(DockStripLineOrder) to ln;
                add child ln to n;
                added = true;
            }
            for (uint z = 0u; z < 5u; z++) {
                if ((mask & (1u << z)) != 0u) continue;
                let zn = spawn;
                add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                    owner: 0u, paintRank: dockZoneRank(z), flags: 0u) to zn;
                add DockDropZone(zone: z) to zn;
                add UiDropTarget(accepts: DockDragKind) to zn;
                add UiDropQuiet to zn;
                add child zn to n;
                added = true;
            }
            for (uint i = 0u; i < cn && top < 1024u; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<DockTab>(c)) nodes[top++] = c.id;
            }
        } else if (has<DockTab>(n)) {
            uint cn = childCount(n);
            for (uint i = 0u; i < cn && top < 1024u; i++) {
                Entity c = childAt(n, i);
                if (c.id == 0xFFFFFFFFu || !has<UiNode>(c)) continue;
                if (has<DockTabButton>(c)) {
                    if (!has<UiDragSource>(c)) {
                        add UiDragSource(kind: DockDragKind, payload: n) to c;
                        added = true;
                    }
                    if (!has<UiTakesInput>(c)) {
                        add UiTakesInput to c;
                        added = true;
                    }
                } else {
                    nodes[top++] = c.id;
                }
            }
        } else if (has<DockRoot>(n)) {
            uint cn = childCount(n);
            for (uint i = 0u; i < cn && top < 1024u; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
                    nodes[top++] = c.id;
            }
        } else {
            // Panel content: mark it once so showing and hiding can restore its own state.
            if (!has<DockContentNode>(n)) {
                UiNode un = get<UiNode>(n);
                add DockContentNode(baseHidden: (un.flags & UiFlagHidden) != 0u ? 1u : 0u, savedCount: 0u,
                    hiddenByDock: 0u) to n;
                added = true;
            }
            uint cn = childCount(n);
            for (uint i = 0u; i < cn && top < 1024u; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<UiNode>(c)) nodes[top++] = c.id;
            }
        }
    }
    if (added) {
        ui2d_dock_state.flags[DockFlagLayout] = 1u;
        ui2d_dock_state.flags[DockFlagVisibility] = 1u;
    }
}

// ── Splitter drag (real pointer or scripted) ────────────────────────────────
system ui2d_dock_splitter
    after ui2d_dock_requests, ui2d_widget_apply, input_ingest
    each entity sp with DockSplitter
{
    uint phase = uiDockReq[3];
    if (phase == 3u) {
        // Let go: any thread may end the scripted grab once.
        uiDockReq[3] = 0u;
        uiDockReq[4] = 0u;
        return;
    }
    Entity split = parentOf(sp);
    if (!has<DockSplit>(split) || !has<UiLaid>(split) || !has<UiLaidWorld>(split)) return;
    bool apply = false;
    float2 pointer = float2(0.0, 0.0);
    if (phase != 0u && uiDockReq[4] == sp.id + 1u) {
        pointer = uiDockReqAt[0];
        apply = true;
    } else if (phase == 0u && has<UiPressed>(sp)) {
        uint input = input_ingest.state[0];
        if (input != 0u && has<Pointer>(input - 1u)) {
            pointer = get<Pointer>(input - 1u).at;
            apply = true;
        }
    }
    if (!apply) return;
    float r = dockClampRatio(dockRatioFromPointer(split, pointer));
    DockSplit* d = at<DockSplit>(split);
    if (abs(r - d->ratio) > 1e-4) {
        d->ratio = r;
        uint prev;
        InterlockedMax(ui2d_dock_state.flags[DockFlagLayout], 1u, prev);
        emit DockSplitResized(split: split, ratio: r);
    }
}

// ── Clicks, drops, activation, collapse and visibility ──────────────────────
system ui2d_dock_click
    after ui2d_widget_apply
    each event c of UiClick
{
    if ((c.button & 1u) == 0u) return;
    Entity btn = c.target;
    if (!has<DockTabButton>(btn)) return;
    Entity tab = parentOf(btn);
    if (!has<DockTab>(tab)) return;
    uiDockReq[0] = tab.id + 1u;
    uint prev;
    InterlockedMax(ui2d_dock_state.flags[DockFlagActivate], 1u, prev);
}

system ui2d_dock_drop
    each event d of UiDropped
{
    if (d.kind != DockDragKind) return;
    if (!has<DockDropZone>(d.target)) return;
    Entity tab = d.payload;
    if (!has<DockTab>(tab)) return;
    Entity targetStack = parentOf(d.target);
    if (!has<DockStack>(targetStack)) return;
    Entity from = parentOf(tab);
    if (!has<DockStack>(from)) return;
    uint zone = get<DockDropZone>(d.target).zone;
    bool same = from.id == targetStack.id;
    uint prev;

    if (zone == DockZoneInto) {
        bool moved = !same;
        if (!moved) {
            uint cn = childCount(from);
            uint lastTab = 0xFFFFFFFFu;
            for (uint i = 0u; i < cn; i++) {
                Entity c = childAt(from, i);
                if (c.id != 0xFFFFFFFFu && has<DockTab>(c)) lastTab = c.id;
            }
            moved = lastTab != tab.id;
        }
        if (same) {
            if (moved) add child tab to from;
        } else {
            add child tab to targetStack;
        }
        if (moved) emit DockTabMoved(tab: tab, from: from, to: targetStack, zone: zone);
        uiDockReq[0] = tab.id + 1u;
        InterlockedMax(ui2d_dock_state.flags[DockFlagActivate], 1u, prev);
        return;
    }

    // An edge zone splits targetStack, with the dragged tab in a new stack on that side.
    if (same && dockTabCount(from) <= 1u) return;
    uint dir = (zone == DockZoneLeft || zone == DockZoneRight) ? 0u : 1u;
    bool first = zone == DockZoneLeft || zone == DockZoneTop;
    Entity parent = parentOf(targetStack);
    if (parent.id == 0xFFFFFFFFu) return;
    uint atIdx = childIndex(targetStack);

    let sp = spawn;
    add UiNode(box: uiCentred(float2(0.0, 0.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to sp;
    add DockSplit(dir: dir, ratio: 0.5) to sp;
    add child sp to parent at atIdx;

    let ns = spawn;
    add UiNode(box: uiCentred(float2(0.0, 0.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to ns;
    add DockStack to ns;
    add UiFill(colour: DockStackColour, radius: 8.0) to ns;
    add Target(FinalFrame) to ns;
    add DrawOrder(DockFillOrder) to ns;

    if (first) {
        add child ns to sp at 0u;
        add child targetStack to sp at 1u;
    } else {
        add child targetStack to sp at 0u;
        add child ns to sp at 1u;
    }
    add child tab to ns;
    remove DockTabActive from tab;

    emit DockTabMoved(tab: tab, from: from, to: ns, zone: zone);
    uiDockReq[0] = tab.id + 1u;
    InterlockedMax(ui2d_dock_state.flags[DockFlagActivate], 1u, prev);
    InterlockedMax(ui2d_dock_state.flags[DockFlagCollapse], 1u, prev);
    InterlockedMax(ui2d_dock_state.flags[DockFlagLayout], 1u, prev);
    InterlockedMax(ui2d_dock_state.flags[DockFlagVisibility], 1u, prev);
}

system ui2d_dock_activate
    after ui2d_dock_config, ui2d_dock_click, ui2d_dock_drop
    when ui2d_dock_state.flags[DockFlagActivate] != 0u
    once
{
    ui2d_dock_state.flags[DockFlagActivate] = 0u;
    Entity root = ui2d_dock_state.root[0];
    if (root.id == 0xFFFFFFFFu || !has<DockRoot>(root)) return;
    uint pending = uiDockReq[0];
    uiDockReq[0] = 0u;
    uint pendingTab = pending != 0u ? pending - 1u : 0xFFFFFFFFu;

    uint nodes[256];
    uint top = 0u;
    uint nch = childCount(root);
    for (uint i = 0u; i < nch && top < 256u; i++) {
        Entity c = childAt(root, i);
        if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
            nodes[top++] = c.id;
    }
    while (top > 0u) {
        top--;
        Entity n = entityOf(nodes[top]);
        if (!has<UiNode>(n)) continue;
        if (has<DockStack>(n) && !has<DockTab>(n)) {
            uint cn = childCount(n);
            uint firstTab = 0xFFFFFFFFu, activeTab = 0xFFFFFFFFu, wantTab = 0xFFFFFFFFu;
            uint activeCount = 0u;
            for (uint i = 0u; i < cn; i++) {
                Entity c = childAt(n, i);
                if (c.id == 0xFFFFFFFFu || !has<DockTab>(c)) continue;
                if (firstTab == 0xFFFFFFFFu) firstTab = c.id;
                if (c.id == pendingTab) wantTab = c.id;
                if (has<DockTabActive>(c)) {
                    if (activeTab == 0xFFFFFFFFu) activeTab = c.id;
                    activeCount++;
                }
            }
            if (wantTab == 0xFFFFFFFFu) wantTab = activeTab != 0xFFFFFFFFu ? activeTab : firstTab;
            if (wantTab != 0xFFFFFFFFu) {
                bool changed = false;
                if (activeTab != wantTab || activeCount == 0u) {
                    if (activeTab != 0xFFFFFFFFu && activeTab != wantTab)
                        remove DockTabActive from entityOf(activeTab);
                    add DockTabActive to entityOf(wantTab);
                    changed = true;
                }
                if (activeCount > 1u) {
                    for (uint i = 0u; i < cn; i++) {
                        Entity c = childAt(n, i);
                        if (c.id != 0xFFFFFFFFu && has<DockTab>(c) && has<DockTabActive>(c) && c.id != wantTab)
                            remove DockTabActive from c;
                    }
                    changed = true;
                }
                if (changed) {
                    emit DockTabActivated(tab: entityOf(wantTab), stack: n);
                    ui2d_dock_state.flags[DockFlagLayout] = 1u;
                    ui2d_dock_state.flags[DockFlagVisibility] = 1u;
                }
            }
        }
        if (has<DockSplit>(n) || has<DockStack>(n)) {
            uint cn = childCount(n);
            for (uint i = 0u; i < cn && top < 256u; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
                    nodes[top++] = c.id;
            }
        }
    }
}

system ui2d_dock_collapse
    after ui2d_dock_config, ui2d_dock_drop, ui2d_dock_activate
    when ui2d_dock_state.flags[DockFlagCollapse] != 0u
    once
{
    ui2d_dock_state.flags[DockFlagCollapse] = 0u;
    Entity root = ui2d_dock_state.root[0];
    if (root.id == 0xFFFFFFFFu || !has<DockRoot>(root)) return;
    uint nodes[256];
    uint top = 0u;
    uint nch = childCount(root);
    for (uint i = 0u; i < nch && top < 256u; i++) {
        Entity c = childAt(root, i);
        if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
            nodes[top++] = c.id;
    }
    while (top > 0u) {
        top--;
        Entity s = entityOf(nodes[top]);
        if (!has<UiNode>(s)) continue;
        if (has<DockStack>(s) && !has<DockTab>(s) && dockTabCount(s) == 0u) {
            Entity parent = parentOf(s);
            if (parent.id == 0xFFFFFFFFu) continue;
            if (has<DockRoot>(parent)) {
                uint cn = childCount(s);
                for (uint i = 0u; i < cn; i++) {
                    Entity c = childAt(s, i);
                    if (c.id != 0xFFFFFFFFu && (has<DockDropZone>(c) || has<DockTabStrip>(c) || has<DockTabStripLine>(c))) despawn c;
                }
                despawn s;
                ui2d_dock_state.flags[DockFlagLayout] = 1u;
                return;
            }
            if (has<DockSplit>(parent)) {
                Entity gp = parentOf(parent);
                if (gp.id == 0xFFFFFFFFu) continue;
                Entity sibling = dockNone();
                uint cn = childCount(parent);
                for (uint i = 0u; i < cn; i++) {
                    Entity c = childAt(parent, i);
                    if (c.id != 0xFFFFFFFFu && c.id != s.id && has<UiNode>(c)
                        && (has<DockSplit>(c) || has<DockStack>(c))) {
                        if (sibling.id == 0xFFFFFFFFu) sibling = c;
                    }
                }
                if (sibling.id == 0xFFFFFFFFu) continue;
                uint atIdx = childIndex(parent);
                add child sibling to gp at atIdx;
                for (uint i = 0u; i < cn; i++) {
                    Entity c = childAt(parent, i);
                    if (c.id != 0xFFFFFFFFu && has<DockSplitter>(c)) despawn c;
                }
                uint sn = childCount(s);
                for (uint i = 0u; i < sn; i++) {
                    Entity c = childAt(s, i);
                    if (c.id != 0xFFFFFFFFu && (has<DockDropZone>(c) || has<DockTabStrip>(c) || has<DockTabStripLine>(c))) despawn c;
                }
                despawn s;
                despawn parent;
                ui2d_dock_state.flags[DockFlagLayout] = 1u;
                return;
            }
            continue;
        }
        if (has<DockSplit>(s) || has<DockStack>(s)) {
            uint cn = childCount(s);
            for (uint i = 0u; i < cn && top < 256u; i++) {
                Entity c = childAt(s, i);
                if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
                    nodes[top++] = c.id;
            }
        }
    }
}

system ui2d_dock_visibility
    after ui2d_dock_config, ui2d_dock_ensure, ui2d_dock_drop, ui2d_dock_activate, ui2d_dock_collapse
    when ui2d_dock_state.flags[DockFlagVisibility] != 0u
    once
{
    ui2d_dock_state.flags[DockFlagVisibility] = 0u;
    Entity root = ui2d_dock_state.root[0];
    if (root.id == 0xFFFFFFFFu || !has<DockRoot>(root)) return;
    uint nodes[256];
    uint walk[1024];
    uint top = 0u;
    uint nch = childCount(root);
    for (uint i = 0u; i < nch && top < 256u; i++) {
        Entity c = childAt(root, i);
        if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
            nodes[top++] = c.id;
    }
    while (top > 0u) {
        top--;
        Entity n = entityOf(nodes[top]);
        if (!has<UiNode>(n)) continue;
        if (has<DockStack>(n) && !has<DockTab>(n)) {
            uint cn = childCount(n);
            for (uint i = 0u; i < cn; i++) {
                Entity tab = childAt(n, i);
                if (tab.id == 0xFFFFFFFFu || !has<DockTab>(tab)) continue;
                bool active = has<DockTabActive>(tab);
                uint tn = childCount(tab);
                for (uint k = 0u; k < tn; k++) {
                    Entity content = childAt(tab, k);
                    if (content.id == 0xFFFFFFFFu || !has<UiNode>(content) || has<DockTabButton>(content))
                        continue;
                    uint wt = 0u;
                    walk[wt++] = content.id;
                    while (wt > 0u) {
                        wt--;
                        Entity e = entityOf(walk[wt]);
                        if (!has<UiNode>(e)) continue;
                        if (has<DockContentNode>(e)) {
                            DockContentNode* s = at<DockContentNode>(e);
                            UiNode* un = at<UiNode>(e);
                            if (active) {
                                if (s->hiddenByDock != 0u) {
                                    if (s->baseHidden != 0u) un->flags = un->flags | UiFlagHidden;
                                    else un->flags = un->flags & ~UiFlagHidden;
                                    if (has<RichText>(e)) at<RichText>(e)->count = s->savedCount;
                                    s->hiddenByDock = 0u;
                                }
                            } else {
                                if (s->hiddenByDock == 0u) {
                                    if (has<RichText>(e)) {
                                        RichText rt = get<RichText>(e);
                                        s->savedCount = rt.count;
                                        if (rt.count != 0u) at<RichText>(e)->count = 0u;
                                    }
                                    s->hiddenByDock = 1u;
                                }
                                un->flags = un->flags | UiFlagHidden;
                            }
                        } else if (!active) {
                            at<UiNode>(e)->flags = at<UiNode>(e)->flags | UiFlagHidden;
                        }
                        uint en = childCount(e);
                        for (uint j = 0u; j < en && wt < 1024u; j++) {
                            Entity c = childAt(e, j);
                            if (c.id != 0xFFFFFFFFu && has<UiNode>(c)) walk[wt++] = c.id;
                        }
                    }
                }
            }
        }
        if (has<DockSplit>(n) || has<DockStack>(n)) {
            uint cn = childCount(n);
            for (uint i = 0u; i < cn && top < 256u; i++) {
                Entity c = childAt(n, i);
                if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c)))
                    nodes[top++] = c.id;
            }
        }
    }
}

// ── Layout: boxes and positions of the tree, tab headers, contents, zones ───
system ui2d_dock_layout
    after ui2d_dock_config, ui2d_dock_requests, ui2d_dock_splitter, ui2d_dock_ensure, ui2d_dock_drop,
        ui2d_dock_activate, ui2d_dock_collapse, ui2d_dock_visibility
    when ui2d_dock_state.flags[DockFlagLayout] != 0u
    once
{
    ui2d_dock_state.flags[DockFlagLayout] = 0u;
    Entity root = ui2d_dock_state.root[0];
    if (root.id == 0xFFFFFFFFu || !has<DockRoot>(root)) return;
    UiNode rn = get<UiNode>(root);
    float4 rb = rn.box;

    uint ids[128];
    float4 rects[128];
    uint top = 0u;
    uint rnch = childCount(root);
    for (uint i = 0u; i < rnch && top < 128u; i++) {
        Entity c = childAt(root, i);
        if (c.id != 0xFFFFFFFFu && has<UiNode>(c) && (has<DockSplit>(c) || has<DockStack>(c))) {
            ids[top] = c.id;
            rects[top] = rb;
            top++;
        }
    }
    while (top > 0u) {
        top--;
        Entity n = entityOf(ids[top]);
        float4 rect = rects[top];
        if (!has<UiNode>(n)) continue;
        float2 center = float2((rect.x + rect.z) * 0.5, (rect.y + rect.w) * 0.5);
        float2 size = float2(max(rect.z - rect.x, 1.0), max(rect.w - rect.y, 1.0));
        UiNode* un = at<UiNode>(n);
        un->box = uiCentred(size);
        un->position = center;
        float4 lb = un->box;

        if (has<DockSplit>(n)) {
            DockSplit d = get<DockSplit>(n);
            Entity paneA = dockNone(), paneB = dockNone(), spl = dockNone();
            uint cn = childCount(n);
            for (uint i = 0u; i < cn; i++) {
                Entity c = childAt(n, i);
                if (c.id == 0xFFFFFFFFu || !has<UiNode>(c)) continue;
                if (has<DockSplitter>(c)) spl = c;
                else if (has<DockSplit>(c) || has<DockStack>(c)) {
                    if (paneA.id == 0xFFFFFFFFu) paneA = c;
                    else if (paneB.id == 0xFFFFFFFFu) paneB = c;
                }
            }
            float r = dockClampRatio(d.ratio);
            float4 ra = lb, rB = lb, rs = lb;
            if (d.dir == 0u) {
                float usable = max((lb.z - lb.x) - DockSplitterWidth, 0.0);
                float aW = usable * r;
                ra = float4(lb.x, lb.y, lb.x + aW, lb.w);
                rs = float4(lb.x + aW, lb.y, lb.x + aW + DockSplitterWidth, lb.w);
                rB = float4(lb.x + aW + DockSplitterWidth, lb.y, lb.z, lb.w);
            } else {
                float usable = max((lb.w - lb.y) - DockSplitterWidth, 0.0);
                float aH = usable * r;
                ra = float4(lb.x, lb.y, lb.z, lb.y + aH);
                rs = float4(lb.x, lb.y + aH, lb.z, lb.y + aH + DockSplitterWidth);
                rB = float4(lb.x, lb.y + aH + DockSplitterWidth, lb.z, lb.w);
            }
            if (paneA.id != 0xFFFFFFFFu && top < 128u) { ids[top] = paneA.id; rects[top] = ra; top++; }
            if (paneB.id != 0xFFFFFFFFu && top < 128u) { ids[top] = paneB.id; rects[top] = rB; top++; }
            if (spl.id != 0xFFFFFFFFu) {
                UiNode* sn = at<UiNode>(spl);
                sn->box = uiCentred(float2(max(rs.z - rs.x, 1.0), max(rs.w - rs.y, 1.0)));
                sn->position = float2((rs.x + rs.z) * 0.5, (rs.y + rs.w) * 0.5);
            }
        } else if (has<DockStack>(n)) {
            float4 sb = lb;
            float contentH = max(sb.w - (sb.y + DockTabHeight), 1.0);
            float contentW = max(sb.z - sb.x, 1.0);
            uint cn = childCount(n);
            uint k = 0u;
            float tabX = sb.x;
            for (uint i = 0u; i < cn; i++) {
                Entity c = childAt(n, i);
                if (c.id == 0xFFFFFFFFu || !has<UiNode>(c)) continue;
                if (has<DockTab>(c)) {
                    UiNode* tn = at<UiNode>(c);
                    tn->box = uiCentred(size);
                    tn->position = float2(0.0, 0.0);
                    tn->flags = 0u;
                    uint tcn = childCount(c);
                    for (uint j = 0u; j < tcn; j++) {
                        Entity tc = childAt(c, j);
                        if (tc.id == 0xFFFFFFFFu || !has<UiNode>(tc)) continue;
                        UiNode* cnnode = at<UiNode>(tc);
                        if (has<DockTabButton>(tc)) {
                            float w = dockTabWidthOf(tc);
                            cnnode->box = uiCentred(float2(w, DockTabHeight));
                            cnnode->position = float2(tabX + w * 0.5, sb.y + DockTabHeight * 0.5);
                            tabX += w;
                            cnnode->flags = UiFlagTakesInput;
                            cnnode->paintRank = 20u + min(k, 200u);
                        } else {
                            cnnode->box = uiCentred(float2(contentW, contentH));
                            cnnode->position = float2((sb.x + sb.z) * 0.5, sb.y + DockTabHeight + contentH * 0.5);
                        }
                    }
                    k++;
                } else if (has<DockTabStrip>(c)) {
                    UiNode* stn = at<UiNode>(c);
                    stn->box = uiCentred(float2(contentW, DockTabHeight));
                    stn->position = float2((sb.x + sb.z) * 0.5, sb.y + DockTabHeight * 0.5);
                    stn->flags = 0u;
                } else if (has<DockTabStripLine>(c)) {
                    UiNode* lnn = at<UiNode>(c);
                    lnn->box = uiCentred(float2(contentW, 1.0));
                    lnn->position = float2((sb.x + sb.z) * 0.5, sb.y + DockTabHeight - 0.5);
                    lnn->flags = 0u;
                } else if (has<DockDropZone>(c)) {
                    uint zone = get<DockDropZone>(c).zone;
                    float y0 = sb.y + min(DockTabHeight, sb.w - sb.y);
                    float y1 = sb.w;
                    float bh = max(y1 - y0, 1.0);
                    float leftW = min(90.0, max(24.0, contentW * 0.22));
                    float topH = min(90.0, max(24.0, bh * 0.22));
                    float4 zr = float4(sb.x, y0, sb.x + leftW, y1);
                    if (zone == DockZoneInto) zr = float4(sb.x, sb.y, sb.z, sb.y + min(DockTabHeight, sb.w - sb.y));
                    else if (zone == DockZoneLeft) zr = float4(sb.x, y0, sb.x + leftW, y1);
                    else if (zone == DockZoneRight) zr = float4(sb.z - leftW, y0, sb.z, y1);
                    else if (zone == DockZoneTop) zr = float4(sb.x, y0, sb.z, y0 + topH);
                    else zr = float4(sb.x, y1 - topH, sb.z, y1);
                    UiNode* zn = at<UiNode>(c);
                    zn->box = uiCentred(float2(max(zr.z - zr.x, 1.0), max(zr.w - zr.y, 1.0)));
                    zn->position = float2((zr.x + zr.z) * 0.5, (zr.y + zr.w) * 0.5);
                    zn->flags = 0u;
                    zn->paintRank = dockZoneRank(zone);
                }
            }
        }
    }
}

// ── Drop preview overlay while dragging a dock tab over a zone ──────────────
system ui2d_dock_preview
    after ui2d_dock_layout, ui2d_drag_apply
    once
{
    if (ui2d_dock_state.previewBuilt[0] == 0u) {
        ui2d_dock_state.previewBuilt[0] = 1u;
        let p = spawn;
        add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(-10000.0, -10000.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: UiFlagHidden) to p;
        add UiFill(colour: float4(0.38, 0.64, 1.0, 0.30), radius: 8.0) to p;
        add Target(FinalFrame) to p;
        add DrawOrder(DockPreviewOrder) to p;
        ui2d_dock_state.preview[0] = p;
        return;
    }
    Entity p = ui2d_dock_state.preview[0];
    if (!has<UiNode>(p)) return;
    bool shown = false;
    if (ui2dDragActive() != 0u && ui2dDragKind() == DockDragKind) {
        Entity hov = ui2dDragHover();
        if (hov.id != 0xFFFFFFFFu && has<DockDropZone>(hov)) {
            Entity stack = parentOf(hov);
            if (has<DockStack>(stack) && has<UiLaid>(stack) && has<UiLaidWorld>(stack)) {
                float4 r = uiDrawnRect(get<UiLaid>(stack), get<UiLaidWorld>(stack));
                uint zone = get<DockDropZone>(hov).zone;
                float x = r.x, y = r.y, w = max(r.z, 1.0), h = max(r.w, 1.0);
                if (zone == DockZoneInto) h = min(DockTabHeight, h);
                else if (zone == DockZoneLeft) w *= 0.5;
                else if (zone == DockZoneRight) { x += w * 0.5; w *= 0.5; }
                else if (zone == DockZoneTop) h *= 0.5;
                else { y += h * 0.5; h *= 0.5; }
                UiNode* pn = at<UiNode>(p);
                pn->box = uiCentred(float2(max(w, 1.0), max(h, 1.0)));
                pn->position = float2(x + w * 0.5, y + h * 0.5);
                pn->flags = 0u;
                shown = true;
            }
        }
    }
    if (!shown) at<UiNode>(p)->flags = UiFlagHidden;
}

// The dock's chrome in the theme's colours (ui.ui2d_theme): splitters are sleek recessed seams framed by subtle
// hairlines that light up on hover/drag; tab strips are recessed wells with a crisp bottom hairline; the drop preview
// is a translucent accented overlay with a crisp border.
system ui2d_dock_chrome
    after ui2d_theme_take, ui2d_dock_preview
    each entity e (inout UiFill f) with DockSplitter
{
    bool held = has<UiPressed>(e);
    bool hov = has<UiHovered>(e);
    f.colour = held ? uiColour(UiThemeAccent) : hov ? uiColour(UiThemeEdge) : uiColour(UiThemeBackdrop);
    f.border = held ? uiColour(UiThemeAccent) : hov ? uiColour(UiThemeAccent) : float4(uiColour(UiThemeEdgeSubtle).rgb, 0.75);
    f.borderWidth = 1.0;
    f.radius = 0.0;
}

system ui2d_dock_strips
    after ui2d_theme_take, ui2d_dock_preview
    each entity e (inout UiFill f) with DockTabStrip
{
    f.colour = uiColour(UiThemeInset);
}

system ui2d_dock_strip_lines
    after ui2d_theme_take, ui2d_dock_preview
    each entity e (inout UiFill f) with DockTabStripLine
{
    f.colour = uiColour(UiThemeEdgeSubtle);
}

system ui2d_dock_preview_look
    after ui2d_theme_take, ui2d_dock_preview
    once
{
    if (ui2d_dock_state.previewBuilt[0] == 0u) return;
    Entity p = ui2d_dock_state.preview[0];
    if (has<UiFill>(p)) {
        UiFill* pf = at<UiFill>(p);
        pf->colour = float4(uiColour(UiThemeAccent).rgb, 0.18);
        pf->border = uiColour(UiThemeAccent);
        pf->borderWidth = 2.0;
        pf->radius = 6.0;
    }
}
