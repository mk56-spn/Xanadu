module ui.dock;
using engine.input;
using engine.text as text;
using ui.theme;
using ui.ui2d as ui;

// Docked tabs: panes split side by side or one above the other, each pane a stack of tabs with a strip of their headers.
//
//     singleton Window : ui.Widget { ui.Grow(1); }
//     void Build()
//     {
//         Entity split = dock.addSplit(Window, ui.Horizontal, 0.3);
//         Entity left = dock.addStack(split), right = dock.addStack(split);
//         Entity files = dock.addTab(left, "Files");
//         cmd.SpawnChild(files, FileList);                // a tab's content is its children, which fill it
//     }
//     void Frame() { ui.HandleInput(); dock.HandleInput(); dock.Update(); ui.Layout(); }
//
// A Split holds two panes, each a Split or a TabStack, and the library's Splitter between them. Dragging the splitter sets
// SplitRatio. A TabStack shows the tab marked Front and hides the others; clicking a header brings its tab to the front.
// Dragging a header onto another stack's strip or middle moves the tab there, and onto a stack's edge splits that stack.
// A stack left with no tabs is removed, and its sibling takes its split's place.

/// The height of a tab strip, the thickness of a splitter, and the smallest and largest SplitRatio.
public const float StripHeight = 28, SplitterWidth = 5, MinRatio = 0.08, MaxRatio = 0.92;
/// Where a dragged tab goes on the stack under the pointer: into it, or into a new stack at one of its edges.
public const uint DropInto = 0, DropLeft = 1, DropRight = 2, DropTop = 3, DropBottom = 4;
/// How close to an edge, as a share of the stack's size, the pointer has to be to split the stack there.
const float EdgeShare = 0.25;

/// The first pane's share of a Split's length, without the splitter.
public component SplitRatio { float ratio = 0.5; }
/// On a tab's header: the tab.
public component TabOf { Entity tab; }
/// On a tab: its header.
public component HeaderOf { Entity header; }
/// The tab its stack shows.
public tag Front;

public prefab Split : ui.Widget { SplitRatio; ui.Stack(ui.Horizontal, 0, ui.Stretch); ui.Grow(1); }
prefab Splitter : ui.Widget { ui.Control; ui.Box(float2(SplitterWidth, SplitterWidth)); ui.Style(ThemeHairline, ThemeText, 0); }
public prefab TabStack : ui.Column { ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Grow(1); ui.Style(ThemeSurface, ThemeText, 0); }
prefab Strip : ui.Row { ui.Stack(ui.Horizontal, 0, ui.Stretch); ui.Box(float2(0, StripHeight)); ui.Style(ThemeInset, ThemeText, 0); }
/// A tab. Its content is its children; without a Stack, each fills it.
public prefab Tab : ui.Widget { ui.Grow(1); ui.ClipText; ui.CustomDraw; ui.Hidden; }
prefab Header : ui.Button { ui.Box(float2(64, StripHeight), 14); ui.Style(ThemeClear, ThemeTextDim, 0); }

/// The header being dragged, and where its tab would go if it were let go now.
public singleton DockDrag {
    Entity header;      // ENTITY_NONE when no tab is dragged
    Entity target;      // the stack under the pointer, or ENTITY_NONE
    uint zone;          // Drop…
    float4 preview;     // left, top, width, height of where the tab would go
}

/// Shows where a dragged tab would go.
singleton DropPreview { DrawRect; DrawOrder(ui.WidgetOrder + 65535); }

/// Adds a split under `parent`. `direction` is ui.Horizontal for panes side by side, ui.Vertical for one above the other;
/// `ratio` is the first pane's share. Add its two panes next.
public Entity addSplit(Entity parent, uint direction, float ratio)
{
    return cmd.SpawnChild(parent, Split, ui.Stack(direction, 0, ui.Stretch), SplitRatio(clamp(ratio, MinRatio, MaxRatio)));
}

/// Adds a stack of tabs under `parent`.
public Entity addStack(Entity parent)
{
    Entity stack = cmd.SpawnChild(parent, TabStack);
    cmd.SpawnChild(stack, Strip);
    return stack;
}

/// Adds a tab to a stack, behind the others. Spawn its content as its children.
public Entity addTab(Entity stack, Characters title)
{
    Entity tab = cmd.SpawnChild(stack, Tab);
    Entity header = cmd.Spawn(Header, TabOf(tab), ui.buttonText(title));
    cmd.Add(tab, HeaderOf(header));
    return tab;
}

/// Deletes a tab and its header. Its content is deleted only if the app deletes it too.
public void removeTab(Entity tab)
{
    if (has<HeaderOf>(tab)) cmd.Delete(get<HeaderOf>(tab).header);
    cmd.Delete(tab);
}

/// Brings a tab to the front of its stack.
public void showTab(Entity tab)
{
    Entity stack = parentOf(tab);
    for (uint i = 0; i < childCount(stack); i++) {
        Entity other = childAt(stack, i);
        if (has<Tab>(other) && other != tab && has<Front>(other)) cmd.Remove(other, Front);
    }
    cmd.Add(tab, Front);
}

/// Brings clicked tabs to the front, moves the splitter being dragged, and moves a dragged tab where it is let go.
public void HandleInput() { ShowClickedTab(); DragSplitter(); FindDropTarget(); DragTab(); }

/// Removes empty stacks, places every splitter and header, and hides the tabs that aren't in front.
public void Update() { CloseEmptyStacks(); UpdateSplits(); UpdateStacks(); }

void ShowClickedTab()
{
    Entity clicked = ui.PointerState.clicked;
    if (has<TabOf>(clicked) && (ui.PointerState.buttons & 1) != 0 && DockDrag.header == ENTITY_NONE) showTab(get<TabOf>(clicked).tab);
}

/// Sets the ratio of the split whose splitter is held, from the pointer.
void DragSplitter()
{
    Entity splitter = ui.PointerState.active;
    if (!has<Splitter>(splitter) || (Pointer.held & 1) == 0) return;
    Entity split = parentOf(splitter);
    float4 rect = get<ui.Box>(split).rect;
    bool across = get<ui.Stack>(split).direction == ui.Horizontal;
    float start = across ? rect.x : rect.y, length = across ? rect.z : rect.w, at = across ? Pointer.position.x : Pointer.position.y;
    at<SplitRatio>(split)->ratio = clamp((at - start - 0.5 * SplitterWidth) / max(length - SplitterWidth, 1), MinRatio, MaxRatio);
}

/// While a tab is dragged: the stack under the pointer, and which part of it.
void FindDropTarget(Entity e, TabStack, in ui.Box b)
{
    if (DockDrag.header == ENTITY_NONE || b.order == 0) return;
    float2 p = Pointer.position - b.rect.xy;
    if (any(p < 0) || any(p >= b.rect.zw)) return;
    float2 body = float2(b.rect.z, b.rect.w - StripHeight), at = (p - float2(0, StripHeight)) / max(body, 1);
    float4 edges = float4(at.x, 1 - at.x, at.y, 1 - at.y);
    float nearest = min(min(edges.x, edges.y), min(edges.z, edges.w));
    uint zone = p.y < StripHeight || nearest > EdgeShare ? DropInto : nearest == edges.x ? DropLeft : nearest == edges.y ? DropRight : nearest == edges.z ? DropTop : DropBottom;
    float4 preview = b.rect;
    if (zone == DropLeft) preview.z *= 0.5;
    if (zone == DropRight) { preview.z *= 0.5; preview.x += preview.z; }
    if (zone == DropTop) preview.w *= 0.5;
    if (zone == DropBottom) { preview.w *= 0.5; preview.y += preview.w; }
    DockDrag.target = e;
    DockDrag.zone = zone;
    DockDrag.preview = preview;
}

/// Starts dragging a header once the pointer moves away from where it was pressed, and moves its tab when it is let go.
void DragTab()
{
    Entity active = ui.PointerState.active;
    if (DockDrag.header == ENTITY_NONE && has<TabOf>(active) && ui.PointerState.wasDragged != 0 && (Pointer.held & 1) != 0) DockDrag.header = active;
    bool dropping = DockDrag.header != ENTITY_NONE && (Pointer.held & 1) == 0;
    if (dropping && has<TabStack>(DockDrag.target) && has<TabOf>(DockDrag.header)) dropTab(get<TabOf>(DockDrag.header).tab, DockDrag.target, DockDrag.zone);
    if (dropping) DockDrag.header = ENTITY_NONE;
    bool shown = DockDrag.header != ENTITY_NONE && DockDrag.target != ENTITY_NONE;
    DropPreview.DrawRect.rect = shown ? DockDrag.preview : float4(0, 0, 0, 0);
    DropPreview.DrawRect.cut = float4(0, 0, screenSize);
    DockDrag.target = ENTITY_NONE;
}

/// Moves a tab into a stack, or into a new stack at one of its edges.
void dropTab(Entity tab, Entity stack, uint zone)
{
    Entity from = parentOf(tab);
    if (zone == DropInto) {
        if (stack == from) return;
        for (uint i = 0; i < childCount(stack); i++) if (has<Front>(childAt(stack, i))) cmd.Remove(childAt(stack, i), Front);
        cmd.AddChild(stack, tab);
        cmd.Add(tab, Front);
        return;
    }
    if (stack == from && tabCount(from) == 1) return;
    Entity parent = parentOf(stack);
    bool first = zone == DropLeft || zone == DropTop;
    uint direction = zone == DropLeft || zone == DropRight ? ui.Horizontal : ui.Vertical;
    Entity split = cmd.Spawn(Split, ui.Stack(direction, 0, ui.Stretch), SplitRatio(0.5), ui.Grow(get<ui.Grow>(stack).weight));
    cmd.AddChild(parent, split, childIndex(stack));
    if (!first) cmd.AddChild(split, stack);
    Entity added = addStack(split);
    if (first) cmd.AddChild(split, stack);
    cmd.AddChild(added, tab);
    cmd.Add(tab, Front);
}

uint tabCount(Entity stack)
{
    uint n = 0;
    for (uint i = 0; i < childCount(stack); i++) if (has<Tab>(childAt(stack, i))) n++;
    return n;
}

/// A stack with no tabs is deleted, and the other pane of its split takes the split's place. A stack that isn't in a split
/// stays.
void CloseEmptyStacks(Entity e, TabStack)
{
    Entity split = parentOf(e);
    if (tabCount(e) != 0 || !has<Split>(split)) return;
    Entity other = ENTITY_NONE, splitter = ENTITY_NONE;
    for (uint i = 0; i < childCount(split); i++) {
        Entity c = childAt(split, i);
        if (has<Splitter>(c)) splitter = c;
        else if (c != e) other = c;
    }
    cmd.AddChild(parentOf(split), other, childIndex(split));
    cmd.Add(other, ui.Grow(get<ui.Grow>(split).weight));
    for (uint i = 0; i < childCount(e); i++) cmd.Delete(childAt(e, i));
    cmd.Delete(e);
    if (splitter != ENTITY_NONE) cmd.Delete(splitter);
    cmd.Delete(split);
}

/// Puts the splitter between a split's panes, making one if it has none, and gives the panes their shares.
void UpdateSplits(Entity e, in SplitRatio r)
{
    Entity splitter = ENTITY_NONE;
    uint pane = 0;
    for (uint i = 0; i < childCount(e); i++) {
        Entity c = childAt(e, i);
        if (has<Splitter>(c)) { splitter = c; continue; }
        if (has<ui.Grow>(c)) at<ui.Grow>(c)->weight = pane++ == 0 ? r.ratio : 1 - r.ratio;
    }
    if (splitter == ENTITY_NONE) {
        Entity made = cmd.Spawn(Splitter);
        cmd.AddChild(e, made, 1);
    } else if (childIndex(splitter) != 1) cmd.AddChild(e, splitter, 1);
}

/// Shows the front tab, or the first if none is in front, and puts the headers in the strip in the tabs' order.
void UpdateStacks(Entity e, TabStack)
{
    Entity strip = childAt(e, 0), front = ENTITY_NONE, first = ENTITY_NONE;
    for (uint i = 0; i < childCount(e); i++) {
        Entity c = childAt(e, i);
        if (!has<Tab>(c)) continue;
        if (first == ENTITY_NONE) first = c;
        if (front == ENTITY_NONE && has<Front>(c)) front = c;
    }
    if (front == ENTITY_NONE && first != ENTITY_NONE) { front = first; cmd.Add(front, Front); }
    uint k = 0;
    for (uint i = 0; i < childCount(e); i++) {
        Entity tab = childAt(e, i);
        if (!has<Tab>(tab)) continue;
        bool shown = tab == front;
        if (has<ui.Hidden>(tab) == shown) cmd.Set(tab, ui.Hidden, !shown);
        if (has<Front>(tab) && !shown) cmd.Remove(tab, Front);
        Entity header = has<HeaderOf>(tab) ? get<HeaderOf>(tab).header : ENTITY_NONE;
        if (!has<TabOf>(header)) continue;
        if (has<ui.Selected>(header) != shown) cmd.Set(header, ui.Selected, shown);
        if (parentOf(header) != strip || childIndex(header) != k) cmd.AddChild(strip, header, k);
        k++;
    }
}

colour DropPreviewLook(in DrawRect r, DropPreview, Pixel px)
{
    float4 c = Theme.colours[ThemeAccent];
    float edge = ui.boxCoverage(px.local, r.rect.zw, 4) - ui.boxCoverage(px.local, r.rect.zw - 4, 2);
    c.a *= 0.18 + 0.6 * edge;
    return c;
}
