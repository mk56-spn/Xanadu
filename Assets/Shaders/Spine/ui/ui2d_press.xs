module ui.ui2d_press;
use ui.ui2d;
use engine.input;

// Presses on a ui2d tree spawned on the GPU. A node that takes input (UiFlagTakesInput and the UiTakesInput tag) and that
// ui2d found the pointer over (UiHovered, from its tree's mount in uiTrees) is UiPressed from the frame a pointer button
// went down on it until every button is up; let go over it, it raises UiClicked, which a system hears with
// `each event c of UiClicked` (spine.md §9.4d) and answers by the node's own data: what a press does is the node's,
// never a callback. A node tagged UiDrags also raises UiDragged on the frame it is pressed and each frame the pointer
// moves while it stays pressed, saying where across the node the pointer is: a track, a slider, a scrub. The buttons
// come from engine.input, so the world's host sends the pointer as it does a game's.

/// A press let go over the node it went down on: the node, and the buttons let go (1 left, 2 right, 4 middle).
public event UiClicked[256] {
    Entity entity;
    uint buttons;
}

/// A press held on a UiDrags node, on the frame it went down and each frame the pointer moved: the node, the buttons
/// held, and where the pointer is across the node's laid box (0 at its left or top, 1 at its right or bottom; past
/// those outside it).
public event UiDragged[256] {
    Entity entity;
    uint buttons;
    float2 along;
}

/// A node that hears where a press on it is dragged (UiDragged).
public tag UiDrags;

/// Where tree point `p` is across a node laid at `l` in `lw`: 0..1 over its box.
float2 uiDragAlong(UiLaid l, UiLaidWorld lw, float2 p)
{
    float2 size = max(l.box.zw - l.box.xy, float2(1e-6, 1e-6));
    UiPointed at = uiPointedAt(uiUnpackWorld(lw), p, size);
    return (at.local - l.box.xy) / size;
}

system ui2d_press
    after ui2d_settle, input_ingest
    each entity e (in UiNode n)
{
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    bool over = has<UiHovered>(e) && (n.flags & UiFlagTakesInput) != 0u;
    bool down = has<UiPressed>(e);
    bool pressing = !down && over && p.pressed != 0u;
    bool drags = has<UiDrags>(e) && n.owner < UiMostTrees && (pressing || (down && p.held != 0u && any(p.moved != float2(0.0, 0.0))));
    if (drags) {
        UiLaid l = get<UiLaid>(e);
        UiLaidWorld lw = get<UiLaidWorld>(e);
        float2 along = uiDragAlong(l, lw, uiTrees[n.owner].origin.zw);
        emit UiDragged(entity: e, buttons: pressing ? p.pressed : p.held, along: along);
    }
    if (!down) {
        if (pressing) add UiPressed to e;
        return;
    }
    if (p.released != 0u && over) emit UiClicked(entity: e, buttons: p.released);
    if (p.held == 0u) remove UiPressed from e;
}
