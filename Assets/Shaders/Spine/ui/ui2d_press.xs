module ui.ui2d_press;
use ui.ui2d;
use engine.input;

// Presses on a ui2d tree spawned on the GPU. A node that takes input (UiFlagTakesInput and the UiTakesInput tag) and that
// ui2d found the pointer over (UiHovered, from its tree's mount in uiTrees) is UiPressed from the frame a pointer button
// went down on it until every button is up; let go over it, it raises UiClicked, which a system hears with
// `each event c of UiClicked` (spine.md §9.4d) and answers by the node's own data: what a press does is the node's,
// never a callback. The buttons come from engine.input, so the world's host sends the pointer as it does a game's.

/// A press let go over the node it went down on: the node, and the buttons let go (1 left, 2 right, 4 middle).
public event UiClicked[256] {
    uint entity;
    uint buttons;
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
    if (!down) {
        if (over && p.pressed != 0u) add UiPressed to e;
        return;
    }
    if (p.released != 0u && over) emit UiClicked(entity: e.id, buttons: p.released);
    if (p.held == 0u) remove UiPressed from e;
}
