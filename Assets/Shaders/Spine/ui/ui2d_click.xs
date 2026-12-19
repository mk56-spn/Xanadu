module ui.ui2d_click;
use ui.ui2d;
use engine.input;
use engine.rich.rich;

// Shared widget plumbing on ui2d: the pointer's topmost hover (`UiHovered`), the pressed node (`UiPressed`), and typed
// press/click events; labels laid by ui2d kept in their laid boxes; small rich-markup writers.

/// A pointer button went down on the topmost hovered node (button: a pointer button bit, 1 left, 2 right, 4 middle).
public event UiPress { Entity target; uint button; }
/// Modifier bits on UiClick: Shift and Ctrl held (a click event carries them so scripted clicks set them too).
public const uint UiModShift = 1u;
public const uint UiModCtrl = 2u;
/// A held button was let go while the pointer was still over the node it pressed (mods: UiModShift | UiModCtrl).
public event UiClick { Entity target; uint button; uint mods; }

/// The topmost-hit and press state each frame; the persistent lists survive between frames.
system ui2d_widget_state
    after ui2d_settle
    once
{
    list uint best[UiMostTrees];        // this frame's top bid per tree
    list uint hasWin[UiMostTrees];      // a hovered node was found
    list Entity winE[UiMostTrees];      // that node
    list uint heldActive[UiMostTrees];  // a button is down on a node of this tree
    list Entity heldE[UiMostTrees];     // that node
    list uint heldMask[UiMostTrees];    // the buttons down

    for (uint o = 0u; o < UiMostTrees; o++) {
        best[o] = 0u;
        hasWin[o] = 0u;
    }
}

/// The bid ui2d ranks hits by (paint rank, then the tree's slot).
uint uiWidgetBid(Entity e, UiNode n, uint baseSlot)
{
    return ((min(n.paintRank, 0xFFFEu) + 1u) << 16) | ((e.id - baseSlot) & 0xFFFFu);
}

system ui2d_widget_rank
    after ui2d_widget_state
    each entity e (in UiNode n) with UiHovered
{
    uint owner = n.owner;
    if (owner >= UiMostTrees) return;
    uint baseSlot = uiTrees.count > 0u ? uiTrees[owner].bases.x : 0u;
    uint prev;
    InterlockedMax(ui2d_widget_state.best[owner], uiWidgetBid(e, n, baseSlot), prev);
}

// Only the topmost hovered node keeps UiHovered: widgets highlight and hover-event just what the pointer hits.
system ui2d_widget_win
    after ui2d_widget_rank
    each entity e (in UiNode n) with UiHovered
{
    uint owner = n.owner;
    if (owner >= UiMostTrees) return;
    uint baseSlot = uiTrees.count > 0u ? uiTrees[owner].bases.x : 0u;
    if (uiWidgetBid(e, n, baseSlot) == ui2d_widget_state.best[owner]) {
        ui2d_widget_state.hasWin[owner] = 1u;
        ui2d_widget_state.winE[owner] = e;
    } else {
        remove UiHovered from e;
    }
}

// Presses and releases: the node under a down button wears UiPressed; UiPress and UiClick are raised on its edges.
system ui2d_widget_apply
    after ui2d_widget_win, input_ingest
    once
{
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    uint mods = 0u;
    if (has<KeyBits>(input - 1u)) {
        KeyBits bits = get<KeyBits>(input - 1u);
        if (keyHeld(bits, KeyLeftShift) || keyHeld(bits, KeyRightShift)) mods |= UiModShift;
        if (keyHeld(bits, KeyLeftCtrl) || keyHeld(bits, KeyRightCtrl)) mods |= UiModCtrl;
    }
    for (uint o = 0u; o < UiMostTrees; o++) {
        uint held = ui2d_widget_state.heldActive[o];
        Entity heldE = ui2d_widget_state.heldE[o];
        uint mask = ui2d_widget_state.heldMask[o];
        if (held != 0u && !has<UiNode>(heldE)) {
            held = 0u;
            mask = 0u;
            ui2d_widget_state.heldActive[o] = 0u;
            ui2d_widget_state.heldMask[o] = 0u;
        }
        if (held != 0u && (p.released & mask) != 0u) {
            uint up = p.released & mask;
            if (ui2d_widget_state.hasWin[o] != 0u && ui2d_widget_state.winE[o].id == heldE.id)
                emit UiClick(target: heldE, button: up, mods: mods);
            remove UiPressed from heldE;
            mask &= ~up;
            if (mask == 0u) held = 0u;
            ui2d_widget_state.heldActive[o] = held;
            ui2d_widget_state.heldMask[o] = mask;
        }
        if (held == 0u && p.pressed != 0u && ui2d_widget_state.hasWin[o] != 0u) {
            Entity w = ui2d_widget_state.winE[o];
            ui2d_widget_state.heldActive[o] = 1u;
            ui2d_widget_state.heldE[o] = w;
            ui2d_widget_state.heldMask[o] = p.pressed;
            add UiPressed to w;
            emit UiPress(target: w, button: p.pressed);
        }
    }
}

// A node with RichText and a UiNode is laid out by ui2d; rich_layout reads DrawRect, so keep it the laid world box.
system ui2d_label_sync
    after ui2d_settle
    each entity e (in RichText t, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    if (!has<DrawRect>(e)) return;
    UiWorld w = uiUnpackWorld(lw);
    float4 b = w.place.bounds(l.box);
    DrawRect* r = at<DrawRect>(e);
    r->rect = float4(b.xy, b.zw - b.xy);
    r->cut = uiDrawnCut(lw);
}

/// Writes `v` in decimal into the markup at `at`, zero-padded to `width`; returns the bytes written.
public uint uiRichUint(uint* bytes, uint at, uint v, uint width)
{
    uint digits = 1u;
    for (uint p = v; p >= 10u; p /= 10u) digits++;
    uint n = max(digits, width);
    for (uint d = n; d > 0u; d--) {
        uint p = 1u;
        for (uint k = 1u; k < d; k++) p *= 10u;
        richPut(bytes, at++, 48u + (v / p) % 10u);
    }
    return n;
}

/// Writes `v` in decimal with `decimals` after the point, rounded; returns the bytes written.
public uint uiRichFixed(uint* bytes, uint at, float v, uint decimals)
{
    uint n = 0u;
    if (v < 0.0) { richPut(bytes, at + n++, 45u); v = -v; }
    uint scale = 1u;
    for (uint k = 0u; k < decimals; k++) scale *= 10u;
    uint whole = uint(round(v * float(scale)));
    n += uiRichUint(bytes, at + n, whole / scale, 1u);
    if (decimals > 0u) {
        richPut(bytes, at + n++, 46u);
        n += uiRichUint(bytes, at + n, whole % scale, decimals);
    }
    return n;
}
