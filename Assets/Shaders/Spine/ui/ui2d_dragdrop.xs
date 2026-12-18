module ui.ui2d_dragdrop;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.text;

// Drag and drop between ui2d panels. A node with UiDragSource starts a drag when it is pressed and the pointer moves
// past a few pixels; while dragging, a ghost follows the pointer, the accepting drop target under it (UiDropTarget,
// kind bits in `accepts` matching the source's `kind`) wears UiDropHover and a halo over its box, and letting go there
// raises UiDropped { source, target, payload } (a typed event; the dock reuses this for its tabs). The ghost shows the
// source's TextLine (its own, or its first child's or grandchild's), so a dragged tab or row reads as itself. The drag session's
// state lives in the two pool buffers so the public helpers (plain functions) can drive it for scripted shots as the
// pointer does: ui2dDragBegin / ui2dDragTo / ui2dDragEnd / ui2dDragCancel, and read it: ui2dDragActive, ui2dDragSource,
// ui2dDragPayload, ui2dDragKind, ui2dDragAt, ui2dDragHover.

/// Accepts every kind.
public const uint UiDragAny = 0xFFFFFFFFu;
/// Draw orders of the library's ghost and halo (above a panel's content and dock chrome).
public const uint UiDragHaloOrder = 60u;
public const uint UiDragGhostOrder = 70u;
const float2 UiDragGhostSize = float2(132.0, 32.0);

/// A node that can be dragged: its kind (a bit, one per kind id) and the payload entity the drag carries.
public component UiDragSource {
    uint kind;
    Entity payload;
}
/// A node a drag may be dropped on: the kinds it accepts (a bit each; UiDragAny accepts all).
public component UiDropTarget {
    uint accepts;
}
/// Worn by the accepting drop target under the pointer while a drag is over it.
public tag UiDropHover;
/// Worn by the library's drag ghost and target halo entities.
public tag UiDragGhost;
public tag UiDragHalo;
/// A drop target that draws its own preview (the dock's zones): the library's halo leaves it alone.
public tag UiDropQuiet;
/// A drop target that adopts the payload entity as its child when a drag is dropped on it (a list accepting items).
public tag UiDropMove;

/// A drag was let go over an accepting target: the source node (its UiDragSource), the target node (its UiDropTarget),
/// the payload entity the source carried, and the dragged kind.
public event UiDropped {
    Entity source;
    Entity target;
    Entity payload;
    uint kind;
}

// ── Session state (pools, so plain helpers can script it as the pointer does) ─
const uint DragStActive = 0u;
const uint DragStSource = 1u;      // entity id of the dragged UiDragSource node
const uint DragStPayload = 2u;     // entity id of its payload
const uint DragStKind = 3u;
const uint DragStHover = 4u;       // entity id of the hovering UiDropTarget, 0xFFFFFFFF none
const uint DragStReal = 5u;        // 1: a real pointer session; 0: scripted
const uint DragStRelease = 6u;     // let go this frame (UiDropped at the end)
const uint DragStPending = 7u;     // a press is down on a source, waiting for the drag threshold
const uint DragStPressSource = 8u;
const uint DragStReq = 9u;         // scripted requests: 1 begin, 2 to, 4 end, 8 cancel
const uint DragStReqSource = 10u;
pool Buffer uiDragState[1] { type: uint, rows: 16 };
// 0 current pointer, 1 press pointer, 2 scripted pointer
pool Buffer uiDragAt[1] { type: float2, rows: 4 };

Entity dragNone() { Entity n = { 0xFFFFFFFFu, 0u }; return n; }

/// Whether a drag is in progress now.
public uint ui2dDragActive() { return uiDragState[DragStActive]; }
/// The dragged source node, or none.
public Entity ui2dDragSource()
{
    uint id = uiDragState[DragStSource];
    return id == 0xFFFFFFFFu ? dragNone() : entityOf(id);
}
/// The payload entity the draggable carries, or none.
public Entity ui2dDragPayload()
{
    uint id = uiDragState[DragStPayload];
    return id == 0xFFFFFFFFu ? dragNone() : entityOf(id);
}
/// The dragged kind bit mask.
public uint ui2dDragKind() { return uiDragState[DragStKind]; }
/// Where the pointer is now, in the tree's pixels.
public float2 ui2dDragAt() { return uiDragAt[0]; }
/// The accepting drop target under the pointer, or none.
public Entity ui2dDragHover()
{
    uint id = uiDragState[DragStHover];
    return id == 0xFFFFFFFFu ? dragNone() : entityOf(id);
}

/// Scripted drag: begins dragging `source` (a UiDragSource node) with the pointer at `at`.
public void ui2dDragBegin(Entity source, float2 at)
{
    uiDragState[DragStReqSource] = source.id;
    uiDragAt[2] = at;
    uiDragState[DragStReq] = uiDragState[DragStReq] | 1u;
}
/// Scripted drag: moves the pointer to `at`.
public void ui2dDragTo(float2 at)
{
    uiDragAt[2] = at;
    uiDragState[DragStReq] = uiDragState[DragStReq] | 2u;
}
/// Scripted drag: lets go at the last pointer position (dropping on the accepting target there, if any).
public void ui2dDragEnd() { uiDragState[DragStReq] = uiDragState[DragStReq] | 4u; }
/// Scripted drag: abandons the drag without raising UiDropped.
public void ui2dDragCancel() { uiDragState[DragStReq] = uiDragState[DragStReq] | 8u; }

/// The TextLine a drag's ghost shows: the source's own, else its first child's or grandchild's that has one.
Entity dragLabelOf(Entity src)
{
    if (has<TextLine>(src)) return src;
    uint n = childCount(src);
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(src, i);
        if (has<TextLine>(c)) return c;
    }
    for (uint i = 0u; i < n; i++) {
        Entity c = childAt(src, i);
        uint m = childCount(c);
        for (uint k = 0u; k < m; k++) {
            Entity g = childAt(c, k);
            if (has<TextLine>(g)) return g;
        }
    }
    return dragNone();
}

// ── Library entities (created once, hidden until a drag) ────────────────────
system ui2d_drag_init
    when ui2d_drag_init.built[0] == 0u
    once
{
    list uint built[1];
    list Entity ghost[1];
    list Entity halo[1];
    list Entity label[1];
    built[0] = 1u;

    let g = spawn;
    add UiDragGhost to g;
    add UiNode(box: uiCentred(UiDragGhostSize), position: float2(-10000.0, -10000.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: UiFlagHidden) to g;
    add UiFill(colour: float4(0.34, 0.58, 0.95, 0.88), radius: 8.0) to g;
    add Target(FinalFrame) to g;
    add DrawOrder(UiDragGhostOrder) to g;
    ghost[0] = g;

    let gl = spawn;
    add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: UiFlagHidden) to gl;
    add TextLine(count: 0u, size: UiEmLabel, colour: float4(0.97, 0.98, 1.0, 1.0)) to gl;
    add Target(FinalFrame) to gl;
    add DrawOrder(UiDragGhostOrder + 1u) to gl;
    add child gl to g;
    label[0] = gl;

    let h = spawn;
    add UiDragHalo to h;
    add UiNode(box: uiCentred(float2(1.0, 1.0)), position: float2(-10000.0, -10000.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: UiFlagHidden) to h;
    add UiFill(colour: float4(0.38, 0.64, 1.0, 0.20), radius: 6.0) to h;
    add Target(FinalFrame) to h;
    add DrawOrder(UiDragHaloOrder) to h;
    halo[0] = h;
    uiDragState[DragStHover] = 0xFFFFFFFFu;
    uiDragState[DragStSource] = 0xFFFFFFFFu;
    uiDragState[DragStPayload] = 0xFFFFFFFFu;
}

// ── Per-frame state, hover and drop ─────────────────────────────────────────
system ui2d_drag_state once
{
    list uint active[1];   // a drag session is in progress this frame
    list uint best[1];     // this frame's top accepting drop target bid (0 none)
}

system ui2d_drag_press
    after input_ingest
    each event p of UiPress
{
    if ((p.button & 1u) == 0u) return;
    if (uiDragState[DragStActive] != 0u) return;
    if (!has<UiDragSource>(p.target)) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    uiDragState[DragStPending] = 1u;
    uiDragState[DragStPressSource] = p.target.id;
    uiDragAt[1] = get<Pointer>(input - 1u).at;
}

system ui2d_drag_tick
    after ui2d_drag_init, ui2d_drag_press, ui2d_widget_apply, input_ingest
    once
{
    uint input = input_ingest.state[0];
    bool hasPtr = input != 0u && has<Pointer>(input - 1u);
    Pointer ptr = hasPtr ? get<Pointer>(input - 1u) : (Pointer)0;

    bool started = false;
    // Scripted requests first (begin, move, let go, cancel).
    uint req = uiDragState[DragStReq];
    if (req != 0u) {
        uiDragState[DragStReq] = 0u;
        if ((req & 8u) != 0u) {
            uint oldHover = uiDragState[DragStHover];
            if (oldHover != 0xFFFFFFFFu && has<UiDropTarget>(entityOf(oldHover)))
                remove UiDropHover from entityOf(oldHover);
            uiDragState[DragStActive] = 0u;
            uiDragState[DragStRelease] = 0u;
            uiDragState[DragStHover] = 0xFFFFFFFFu;
            uiDragState[DragStReal] = 0u;
            uiDragState[DragStPending] = 0u;
        }
        if ((req & 1u) != 0u) {
            Entity src = entityOf(uiDragState[DragStReqSource]);
            if (has<UiDragSource>(src) && has<UiNode>(src)) {
                UiDragSource s = get<UiDragSource>(src);
                uiDragState[DragStActive] = 1u;
                uiDragState[DragStReal] = 0u;
                uiDragState[DragStRelease] = 0u;
                uiDragState[DragStPending] = 0u;
                uiDragState[DragStSource] = src.id;
                uiDragState[DragStPayload] = s.payload.id;
                uiDragState[DragStKind] = s.kind;
                uiDragState[DragStHover] = 0xFFFFFFFFu;
                uiDragAt[0] = uiDragAt[2];
                started = true;
            }
        }
        if ((req & 2u) != 0u && uiDragState[DragStActive] != 0u) uiDragAt[0] = uiDragAt[2];
        if ((req & 4u) != 0u && uiDragState[DragStActive] != 0u) uiDragState[DragStRelease] = 1u;
    }

    // A real press on a source waits for the drag threshold; letting go before it is just a click.
    if (uiDragState[DragStActive] == 0u && uiDragState[DragStPending] != 0u) {
        Entity src = entityOf(uiDragState[DragStPressSource]);
        if (!has<UiDragSource>(src) || !hasPtr) {
            uiDragState[DragStPending] = 0u;
        } else if ((ptr.held & 1u) == 0u) {
            uiDragState[DragStPending] = 0u;
        } else {
            float2 d = ptr.at - uiDragAt[1];
            if (dot(d, d) > 16.0) {
                UiDragSource s = get<UiDragSource>(src);
                uiDragState[DragStActive] = 1u;
                uiDragState[DragStReal] = 1u;
                uiDragState[DragStRelease] = 0u;
                uiDragState[DragStPending] = 0u;
                uiDragState[DragStSource] = src.id;
                uiDragState[DragStPayload] = s.payload.id;
                uiDragState[DragStKind] = s.kind;
                uiDragState[DragStHover] = 0xFFFFFFFFu;
                uiDragAt[0] = ptr.at;
                started = true;
            }
        }
    }

    // A real drag follows the pointer and lets go when the button is up (or the input vanishes).
    if (uiDragState[DragStActive] != 0u && uiDragState[DragStReal] != 0u) {
        if (!hasPtr || (ptr.held & 1u) == 0u) {
            uiDragState[DragStRelease] = 1u;
        } else {
            uiDragAt[0] = ptr.at;
        }
    }

    bool active = uiDragState[DragStActive] != 0u;
    ui2d_drag_state.active[0] = active ? 1u : 0u;
    if (active) ui2d_drag_state.best[0] = 0u;

    // Ghost follows the pointer (or hides when idle), showing the source's label from the frame the drag starts.
    Entity g = ui2d_drag_init.ghost[0];
    Entity gl = ui2d_drag_init.label[0];
    if (has<UiNode>(g) && has<TextLine>(gl)) {
        UiNode* gn = at<UiNode>(g);
        if (started) {
            Entity from = dragLabelOf(entityOf(uiDragState[DragStSource]));
            TextLine t = get<TextLine>(gl);
            if (has<TextLine>(from)) {
                TextLine src = get<TextLine>(from);
                t.chars = src.chars;
                t.count = src.count;
            } else {
                t.count = 0u;
            }
            set<TextLine>(gl, t);
            float w = max(UiDragGhostSize.x, textLineWidth(t) + 32.0);
            gn->box = uiCentred(float2(w, UiDragGhostSize.y));
            at<UiNode>(gl)->box = uiTextBox(t);
        }
        uint shown = active ? 0u : UiFlagHidden;
        gn->flags = shown;
        at<UiNode>(gl)->flags = shown;
        if (active) gn->position = uiDragAt[0] + float2(0.0, -20.0);
    }
}

// The accepting drop target under the pointer: highest paintRank wins (paintRank in the top byte, entity id below).
system ui2d_drag_hover
    after ui2d_drag_tick, ui2d_settle
    when ui2d_drag_state.active[0] != 0u
    each entity t (in UiDropTarget d, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    if ((n.flags & UiFlagHidden) != 0u) return;
    uint kind = uiDragState[DragStKind];
    if ((d.accepts & kind) == 0u) return;
    float2 at = uiDragAt[0];
    UiWorld w = uiUnpackWorld(lw);
    UiPointed pt = uiPointedAt(w, at, uiBoxSize(l.box));
    if (w.cut.state == UiCutAway || !w.cut.keeps(at) || !uiBoxHolds(l.box, pt.local)) return;
    uint bid = ((min(n.paintRank, 0xFEu) + 1u) << 24) | (t.id & 0xFFFFFFu);
    uint prev;
    InterlockedMax(ui2d_drag_state.best[0], bid, prev);
}

// Resolves the hover, shows the halo, and on release raises UiDropped and ends the session.
// Drop targets tagged UiDropMove move the dropped payload entity under themselves (a tree change, so a list's items
// reflow in its container). Runs after the event's sort step like any UiDropped consumer.
system ui2d_drag_move
    each event d of UiDropped
{
    if (!has<UiDropMove>(d.target)) return;
    if (d.payload.id == 0xFFFFFFFFu || d.payload.id == d.target.id) return;
    Entity moved = d.payload;
    Entity into = d.target;
    add child moved to into;
}

system ui2d_drag_apply
    after ui2d_drag_hover, ui2d_drag_tick
    once
{
    if (ui2d_drag_state.active[0] == 0u) return;
    uint bid = ui2d_drag_state.best[0];
    uint want = bid != 0u ? (bid & 0xFFFFFFu) : 0xFFFFFFFFu;
    uint old = uiDragState[DragStHover];
    if (want != old) {
        if (old != 0xFFFFFFFFu && has<UiDropTarget>(entityOf(old)))
            remove UiDropHover from entityOf(old);
        if (want != 0xFFFFFFFFu && has<UiDropTarget>(entityOf(want)))
            add UiDropHover to entityOf(want);
        uiDragState[DragStHover] = want;
    }

    Entity haloE = ui2d_drag_init.halo[0];
    if (has<UiNode>(haloE)) {
        bool shown = false;
        if (want != 0xFFFFFFFFu) {
            Entity target = entityOf(want);
            if (!has<UiDropQuiet>(target) && has<UiLaid>(target) && has<UiLaidWorld>(target)) {
                float4 r = uiDrawnRect(get<UiLaid>(target), get<UiLaidWorld>(target));
                UiNode* hn = at<UiNode>(haloE);
                hn->box = uiCentred(float2(max(r.z, 1.0), max(r.w, 1.0)));
                hn->position = float2(r.x + r.z * 0.5, r.y + r.w * 0.5);
                hn->flags = 0u;
                shown = true;
            }
        }
        if (!shown) at<UiNode>(haloE)->flags = UiFlagHidden;
    }

    if (uiDragState[DragStRelease] != 0u) {
        uint sourceId = uiDragState[DragStSource];
        uint payloadId = uiDragState[DragStPayload];
        uint kind = uiDragState[DragStKind];
        if (want != 0xFFFFFFFFu) {
            if (has<UiDropTarget>(entityOf(want))) remove UiDropHover from entityOf(want);
            emit UiDropped(source: entityOf(sourceId), target: entityOf(want), payload: entityOf(payloadId), kind: kind);
        }
        uiDragState[DragStActive] = 0u;
        uiDragState[DragStRelease] = 0u;
        uiDragState[DragStHover] = 0xFFFFFFFFu;
        uiDragState[DragStSource] = 0xFFFFFFFFu;
        uiDragState[DragStPayload] = 0xFFFFFFFFu;
        uiDragState[DragStKind] = 0u;
        uiDragState[DragStReal] = 0u;
        ui2d_drag_state.active[0] = 0u;
        if (has<UiNode>(haloE)) at<UiNode>(haloE)->flags = UiFlagHidden;
        Entity g = ui2d_drag_init.ghost[0];
        if (has<UiNode>(g)) at<UiNode>(g)->flags = UiFlagHidden;
        Entity gl = ui2d_drag_init.label[0];
        if (has<UiNode>(gl)) at<UiNode>(gl)->flags = UiFlagHidden;
    }
}

// The ghost, its words and the halo in the theme's colours (ui.ui2d_theme): the lit fill and its words, the halo the
// lit colour, see-through.
system ui2d_drag_look
    after ui2d_theme_take, ui2d_drag_init
    once
{
    if (ui2d_drag_init.built[0] == 0u) return;
    Entity g = ui2d_drag_init.ghost[0];
    if (has<UiFill>(g)) at<UiFill>(g)->colour = float4(uiColour(UiThemeLit).rgb, 0.9);
    Entity gl = ui2d_drag_init.label[0];
    if (has<TextLine>(gl)) at<TextLine>(gl)->colour = uiColour(UiThemeTextLit);
    Entity h = ui2d_drag_init.halo[0];
    if (has<UiFill>(h)) at<UiFill>(h)->colour = float4(uiColour(UiThemeLit).rgb, 0.25);
}
