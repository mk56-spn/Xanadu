module ui.ui2d;
using engine.input;
using engine.text as text;
using ui.theme;

// 2D widgets. A widget is an entity; the entity tree is the widget tree.
//
//     singleton Menu : ui.Column { }
//     prefab PlayButton : ui.Button { }
//     void Start() { Build(); }
//     void Frame() { ui.HandleInput(); HandlePlayButton(); ui.Layout(); }
//     void HandlePlayButton(PlayButton, ui.Clicked[] clicks) { … }
//
// A widget is sized to fit its text or its children, and is never smaller than Box.minSize. Stack places the children in a
// line, in tree order; without a Stack, each child fills the widget. Content is clipped to the widget. Children draw over
// their parent, and later siblings (with their children) draw over earlier ones.

/// Limits: visible widgets, nesting depth, and widget trees.
const uint MaxWidgets = 65536, MaxDepth = 62, MaxRoots = 256;
/// A widget's DrawOrder is this plus its Box.order, so widgets draw over everything with a lower DrawOrder.
public const uint WidgetOrder = 65536;

/// A widget's size and padding, and the results of Layout. Every pixel reads it, so it is kept to 64 bytes.
public component Box {
    float2 minSize;     // minimum size in pixels
    float padding;      // space between the edge and the content
    uint order;         // draw order among widgets, from 1; 0 if it isn't visible
    float4 rect;        // left, top, width, height on the target
    float4 clip;        // left, top, right, bottom of the visible area
    half4 background;   // background colour
    uint2 thumb;        // scroll bar thumb relative to rect: left | top << 16, width | height << 16
}

/// Background and text colours (Theme… indices from ui.theme) and corner radius in pixels.
public component Style { uint background = 255; uint textColour = 7; float cornerRadius; }

/// Places the children in a line. `align` is across the line, `justify` along it: 0 is the start, 0.5 the middle, 1 the end.
/// `align` can also be Stretch.
public component Stack { uint direction; float gap; float align = -1; float justify; }
/// Values of Stack.direction.
public const uint Vertical = 0, Horizontal = 1;
/// Stack.align value that makes each child fill the line's width.
public const float Stretch = -1;

/// Takes a share of the line's free space, proportional to `weight`, and ignores the size of its own content. On a root
/// widget, fills the target.
public component Grow { float weight; }
/// Places the widget at an offset from its parent's top left, outside the parent's Stack.
public component Position { float2 offset; }

/// Makes the content scroll in its Stack's direction (vertical without one), by the wheel or a scroll bar. The bar is visible
/// when the content doesn't fit. Set Box.minSize or Grow, because the widget isn't sized to its content. `offset` can be set;
/// Layout computes `maxOffset` and clamps `offset` to it.
public component Scroll { float offset; float maxOffset; }

/// Hides the widget and everything in it.
public tag Hidden;
/// Receives pointer input: hover, and Clicked events.
public tag Control;
/// Draws the control in the selected colours.
public tag Selected;
/// The widget is drawn by its own look instead of WidgetLook. It gets a DrawRect even without a background or text.
public tag CustomDraw;

/// Base prefab of all widgets. Draws a background and text.
public prefab Widget { Box; Style; text.Text(size: 14); DrawRect; DrawOrder; }
public prefab Column : Widget { Stack(Vertical); }
public prefab Row : Widget { Stack(Horizontal); }
public prefab Label : Widget { }
/// A column that scrolls.
public prefab List : Column { Scroll; Grow(1); }
public prefab Button : Widget { Control; Box(float2(0, 24), 8); Style(ThemeButton, ThemeText, 4); text.Text(size: 14, align: text.TextCentre); }

/// A pointer button was pressed and released on the same control. `buttons`: 1 left, 2 right, 4 middle.
public event Clicked { Entity widget; uint buttons; }

/// The pointer's interaction with the widgets. `clicked` has the same information as this frame's Clicked event. Use it in a
/// system that runs once, for example to set a singleton's field, which a per-widget system can't do.
public singleton PointerState {
    Entity hovered;     // the control under the pointer
    Entity active;      // the control a button went down on, until every button is up
    Entity clicked;     // the control clicked this frame
    uint buttons;       // the buttons of that click
    Entity dragged;     // the Scroll whose thumb is being dragged
    float grabOffset;   // where along the thumb it was grabbed
    uint topControl;    // the highest order of a control under the pointer; 0 is none
    uint topWidget;     // the highest order of any drawn widget under the pointer
}

/// The visible widgets, indexed by Box.order - 1.
pool Buffer widgetsByOrder[1] { type: Entity, rows: 65536 };
/// The root widgets.
pool Buffer rootCount[1] { type: uint, rows: 1 };
pool Buffer roots[1] { type: Entity, rows: 256 };

/// Updates PointerState and scrolling, and emits Clicked events. Uses the positions from the last Layout.
public void HandleInput() { FindWidgetUnderPointer(); HandlePointer(); }

/// Computes the size, position and colours of every widget.
public void Layout() { text.Layout(); FindRoots(); LayoutTrees(); }

void FindWidgetUnderPointer(Entity e, in Box b, in DrawRect r, Pointer p, PointerState state)
{
    if (b.order == 0 || any(p.position < max(b.rect.xy, b.clip.xy)) || any(p.position >= min(b.rect.xy + b.rect.zw, b.clip.zw))) return;
    if (has<Control>(e)) state.topControl = max(state.topControl, b.order);
    if (r.rect.z > 0) state.topWidget = max(state.topWidget, b.order);
}

void HandlePointer(Pointer p, PointerState state, Theme theme)
{
    updateTheme(theme);
    Entity hovered = ENTITY_NONE, active = state.active, top = ENTITY_NONE;
    if (state.topControl != 0) hovered = widgetsByOrder.slot(0)[state.topControl - 1];
    if (state.topWidget != 0) top = widgetsByOrder.slot(0)[state.topWidget - 1];
    state.topControl = 0;
    state.topWidget = 0;
    if (!has<Box>(hovered)) hovered = ENTITY_NONE;
    if (!has<Box>(active)) active = ENTITY_NONE;
    bool wasActive = active.id != ENTITY_NONE.id;
    if (p.wheel != 0) scrollByWheel(top, float(p.wheel));
    if (!wasActive && (p.pressed & 1) != 0 && startThumbDrag(top, p.position, state.grabOffset)) state.dragged = top;
    if ((p.held & 1) == 0 || !has<Scroll>(state.dragged)) state.dragged = ENTITY_NONE;
    bool dragging = state.dragged.id != ENTITY_NONE.id;
    if (dragging) { dragThumb(state.dragged, p.position, state.grabOffset); hovered = ENTITY_NONE; }
    state.clicked = ENTITY_NONE;
    state.buttons = 0;
    if (wasActive && p.released != 0 && active.id == hovered.id) {
        state.clicked = active;
        state.buttons = p.released;
        cmd.Emit(Clicked(active, p.released));
    }
    if (!wasActive && p.pressed != 0) active = hovered;
    if (p.held == 0) active = ENTITY_NONE;
    state.hovered = hovered;
    state.active = active;
}

/// Scroll distance per wheel step, scroll bar width and minimum thumb length, in pixels.
const float WheelStep = 48, BarWidth = 10, MinThumbLength = 24;

/// Scrolls the innermost scrollable widget that contains `e`.
void scrollByWheel(Entity e, float notches)
{
    for (; has<Box>(e); e = parentOf(e)) {
        if (!has<Scroll>(e) || get<Scroll>(e).maxOffset <= 0) continue;
        Scroll* s = at<Scroll>(e);
        s->offset = clamp(s->offset - notches * WheelStep, 0, s->maxOffset);
        return;
    }
}

/// Unpacks Box.thumb to left, top, width, height. The width is 0 when there is no scroll bar.
float4 unpackThumb(uint2 thumb) { return float4(thumb.x & 0xFFFF, thumb.x >> 16, thumb.y & 0xFFFF, thumb.y >> 16); }

uint stackDirection(Entity e) { return has<Stack>(e) ? get<Stack>(e).direction : Vertical; }

/// Returns whether `point` is on the widget's scroll bar. Sets `grab` to the position along the thumb, or to the thumb's
/// middle if the point is on the bar but not on the thumb.
bool startThumbDrag(Entity e, float2 point, inout float grab)
{
    if (!has<Scroll>(e)) return false;
    Box b = get<Box>(e);
    uint direction = stackDirection(e);
    float4 bar = unpackThumb(b.thumb);
    float2 from = swapAxes(direction, point - b.rect.xy - bar.xy), thumb = swapAxes(direction, bar.zw);
    if (thumb.x <= 0 || from.y < 0) return false;
    grab = from.x >= 0 && from.x < thumb.x ? from.x : 0.5 * thumb.x;
    return true;
}

void dragThumb(Entity e, float2 point, float grab)
{
    Box b = get<Box>(e);
    uint direction = stackDirection(e);
    float track = swapAxes(direction, b.rect.zw).x - 2 * b.padding - swapAxes(direction, unpackThumb(b.thumb).zw).x;
    float start = swapAxes(direction, point - b.rect.xy).x - b.padding - grab;
    Scroll* s = at<Scroll>(e);
    s->offset = track > 0 ? saturate(start / track) * s->maxOffset : 0;
}

/// Collects the roots: visible widgets whose parent isn't a widget. Also clears every DrawRect; LayoutTrees sets the visible ones.
void FindRoots(Entity e, ref Box b, ref DrawRect r)
{
    b.order = 0;
    r.rect = float4(0, 0, 0, 0);
    if (has<Hidden>(e) || has<Box>(parentOf(e))) return;
    uint n;
    InterlockedAdd(rootCount.slot(0)[0], 1, n);
    if (n < MaxRoots) roots.slot(0)[n] = e;
}

/// Working data of a visible widget during layout. Rows are grouped by tree depth, and a parent's children are consecutive.
struct LayoutRow {
    Entity widget;
    uint firstChild;    // row of its first child
    uint children;
    uint treeSize;      // widgets in its tree, including itself
    uint order;
    uint hasStack;
    uint direction;
    uint hasPosition;
    uint hasScroll;
    float scrollOffset;
    float maxScroll;
    float gap;
    float align;
    float justify;
    float weight;
    float padding;
    float2 desiredSize; // from its content
    float2 position;
    float4 rect;
    float4 clip;
    uint2 thumb;
};
pool Buffer layoutRows[1] { type: LayoutRow, rows: 65536 };

/// Lays out all trees in one workgroup, one depth level at a time and one widget per thread. The first pass goes down and
/// collects the widgets, the second goes up and measures them, the third goes down and places them.
[Groups(1, 256)]
void LayoutTrees(uint group, uint thread, Theme theme, PointerState state)
{
    groupshared uint starts[64];
    groupshared uint next;

    LayoutRow* rows = layoutRows.slot(0);
    if (thread == 0) {
        uint n = min(rootCount.slot(0)[0], MaxRoots);
        rootCount.slot(0)[0] = 0;
        // FindRoots adds the roots in any order. Sort them by id so that overlapping trees keep the same draw order.
        for (uint i = 0; i < n; i++) {
            Entity e = roots.slot(0)[i];
            uint k = i;
            for (; k > 0 && rows[k - 1].widget.id > e.id; k--) rows[k].widget = rows[k - 1].widget;
            rows[k].widget = e;
        }
        starts[0] = 0;
        starts[1] = n;
        next = n;
    }
    AllMemoryBarrierWithGroupSync();

    uint levels = 0;
    while (levels < MaxDepth && starts[levels] < starts[levels + 1]) {
        for (uint i = starts[levels] + thread; i < starts[levels + 1]; i += 256) {
            uint children = readWidget(rows[i]), first;
            InterlockedAdd(next, children, first);
            rows[i].firstChild = first;
            rows[i].children = first + children <= MaxWidgets ? children : 0;
            addChildRows(rows, i);
        }
        AllMemoryBarrierWithGroupSync();
        if (thread == 0) starts[levels + 2] = min(next, MaxWidgets);
        AllMemoryBarrierWithGroupSync();
        levels++;
    }

    for (uint level = levels; level > 0; level--) {
        for (uint i = starts[level - 1] + thread; i < starts[level]; i += 256) measureWidget(rows, i);
        AllMemoryBarrierWithGroupSync();
    }

    if (thread == 0) {
        uint order = 1;
        for (uint i = 0; i < starts[1]; i++) {
            rows[i].rect = rows[i].weight > 0 ? float4(0, 0, screenSize) : float4(rows[i].position, rows[i].desiredSize);
            rows[i].clip = float4(0, 0, screenSize);
            rows[i].order = order;
            order += rows[i].treeSize;
        }
    }
    AllMemoryBarrierWithGroupSync();
    for (uint level = 0; level < levels; level++) {
        for (uint i = starts[level] + thread; i < starts[level + 1]; i += 256) {
            placeChildren(rows, i);
            writeWidget(rows[i], theme, state);
        }
        AllMemoryBarrierWithGroupSync();
    }
}

/// Reads a widget's components into its row. Returns the number of visible children.
uint readWidget(inout LayoutRow row)
{
    Entity e = row.widget;
    Box b = get<Box>(e);
    row.padding = b.padding;
    row.desiredSize = b.minSize;
    row.treeSize = 1;
    row.direction = Vertical;
    row.hasStack = has<Stack>(e) ? 1 : 0;
    if (row.hasStack != 0) {
        Stack s = get<Stack>(e);
        row.direction = s.direction;
        row.gap = s.gap;
        row.align = s.align;
        row.justify = s.justify;
    }
    row.weight = has<Grow>(e) ? get<Grow>(e).weight : 0;
    row.hasScroll = has<Scroll>(e) ? 1 : 0;
    row.scrollOffset = row.hasScroll != 0 ? get<Scroll>(e).offset : 0;
    row.hasPosition = has<Position>(e) ? 1 : 0;
    row.position = float2(0, 0);
    if (row.hasPosition != 0) row.position = get<Position>(e).offset;
    if (has<text.Text>(e)) {
        text.Text t = get<text.Text>(e);
        if (t.count != 0) row.desiredSize = max(row.desiredSize, ceil(float2(t.width, text.textHeight(t.size))) + float2(2 * b.padding, 0));
    }
    uint shown = 0;
    for (uint i = 0; i < childCount(e); i++) if (isVisible(childAt(e, i))) shown++;
    return shown;
}

bool isVisible(Entity e) { return has<Box>(e) && !has<Hidden>(e); }

void addChildRows(LayoutRow* rows, uint i)
{
    Entity e = rows[i].widget;
    uint to = rows[i].firstChild;
    if (rows[i].children == 0) return;
    for (uint k = 0; k < childCount(e); k++) {
        Entity child = childAt(e, k);
        if (isVisible(child)) rows[to++].widget = child;
    }
}

/// Converts between (x, y) and (along, across) the stack direction. The conversion is the same both ways.
float2 swapAxes(uint direction, float2 v) { return direction == Horizontal ? v : v.yx; }

/// Computes a widget's desired size from its children: the sum along the stack direction, the maximum across it.
void measureWidget(LayoutRow* rows, uint i)
{
    LayoutRow row = rows[i];
    float2 most = float2(0, 0), line = float2(0, 0);
    uint inLine = 0;
    for (uint k = row.firstChild; k < row.firstChild + row.children; k++) {
        row.treeSize += rows[k].treeSize;
        if (rows[k].hasPosition != 0) { most = max(most, rows[k].position + rows[k].desiredSize); continue; }
        if (row.hasStack == 0) { most = max(most, rows[k].desiredSize); continue; }
        float2 child = swapAxes(row.direction, rows[k].desiredSize);
        line = float2(line.x + child.x + (inLine++ == 0 ? 0 : row.gap), max(line.y, child.y));
    }
    float2 inside = swapAxes(row.direction, max(most, swapAxes(row.direction, line)) + 2 * row.padding);
    if (row.hasScroll != 0) inside = float2(0, inside.y + max(BarWidth - row.padding, 0));
    if (row.children != 0) rows[i].desiredSize = max(row.desiredSize, swapAxes(row.direction, inside));
    rows[i].treeSize = row.treeSize;
}

/// Sets the rect (in whole pixels), clip and draw order of a widget's children. The content of a Scroll keeps its full length,
/// is moved by the scroll offset, and is clipped to the area inside the padding and the bar.
void placeChildren(LayoutRow* rows, uint i)
{
    LayoutRow row = rows[i];
    float2 room = swapAxes(row.direction, max(row.rect.zw - 2 * row.padding, float2(0, 0)));
    float used = 0, totalWeight = 0, contentLength = 0;
    uint inLine = 0;
    for (uint k = row.firstChild; k < row.firstChild + row.children; k++) {
        float desired = swapAxes(row.direction, rows[k].desiredSize).x;
        if (rows[k].hasPosition != 0) { contentLength = max(contentLength, swapAxes(row.direction, rows[k].position).x + desired - row.padding); continue; }
        if (row.hasStack == 0) { contentLength = max(contentLength, desired); continue; }
        if (inLine++ != 0) used += row.gap;
        totalWeight += rows[k].weight;
        if (rows[k].weight <= 0) used += desired;
    }
    float freeSpace = max(room.x - used, 0), next = totalWeight > 0 ? 0 : freeSpace * row.justify;

    float2 from = row.rect.xy + row.padding;
    float4 clip = float4(max(row.clip.xy, row.rect.xy), min(row.clip.zw, row.rect.xy + row.rect.zw));
    float2 scrolled = float2(0, 0);
    rows[i].maxScroll = 0;
    rows[i].thumb = uint2(0, 0);
    if (row.hasScroll != 0) {
        float maxScroll = max(max(used, contentLength) - room.x, 0), offset = round(clamp(row.scrollOffset, 0, maxScroll));
        if (maxScroll > 0) {
            room.y = max(room.y - max(BarWidth - row.padding, 0), 0);
            float thumb = min(max(room.x * room.x / (room.x + maxScroll), MinThumbLength), room.x);
            float edge = swapAxes(row.direction, row.rect.zw).y - BarWidth + 2;
            uint2 start = uint2(max(round(swapAxes(row.direction, float2(row.padding + (room.x - thumb) * offset / maxScroll, edge))), 0));
            uint2 size = uint2(round(swapAxes(row.direction, float2(thumb, BarWidth - 4))));
            rows[i].thumb = uint2(start.x | start.y << 16, size.x | size.y << 16);
        }
        rows[i].scrollOffset = clamp(row.scrollOffset, 0, maxScroll);
        rows[i].maxScroll = maxScroll;
        scrolled = swapAxes(row.direction, float2(offset, 0));
        clip = float4(max(clip.xy, from), min(clip.zw, from + swapAxes(row.direction, room)));
        if (row.hasStack == 0) room.x += maxScroll;
    }

    uint order = row.order + 1;
    for (uint k = row.firstChild; k < row.firstChild + row.children; k++) {
        float4 rect;
        if (rows[k].hasPosition != 0) rect = float4(row.rect.xy + rows[k].position, rows[k].desiredSize);
        else if (row.hasStack == 0) rect = float4(from, swapAxes(row.direction, room));
        else {
            float2 child = swapAxes(row.direction, rows[k].desiredSize);
            if (rows[k].weight > 0) child.x = freeSpace * rows[k].weight / totalWeight;
            float2 start = float2(next, 0);
            if (row.align < 0) child.y = room.y;
            else start.y = (room.y - child.y) * row.align;
            next += child.x + row.gap;
            float2 near = round(start), far = round(start + child);
            rect = float4(from + swapAxes(row.direction, near), swapAxes(row.direction, far - near));
        }
        rect.xy -= scrolled;
        rows[k].rect = rect;
        rows[k].clip = clip;
        rows[k].order = order;
        order += rows[k].treeSize;
    }
}

/// Writes the layout results to the widget's components, and its colours, which for a control depend on the pointer.
void writeWidget(LayoutRow row, Theme theme, PointerState state)
{
    Entity e = row.widget;
    Box* box = at<Box>(e);
    box->order = row.order;
    box->rect = row.rect;
    box->clip = row.clip;
    box->thumb = row.thumb;
    if (row.hasScroll != 0) { at<Scroll>(e)->offset = row.scrollOffset; at<Scroll>(e)->maxOffset = row.maxScroll; }
    if (row.order <= MaxWidgets) widgetsByOrder.slot(0)[row.order - 1] = e;
    if (has<DrawOrder>(e)) at<DrawOrder>(e)->order = WidgetOrder + row.order;

    bool hasText = has<text.Text>(e) && at<text.Text>(e)->count != 0, hasBar = row.thumb.y != 0;
    if (has<Style>(e)) {
        Style s = get<Style>(e);
        uint background = s.background, textColour = s.textColour;
        if (has<Control>(e)) {
            bool active = state.active.id == e.id, hovered = state.hovered.id == e.id;
            if (has<Selected>(e)) { background = hovered ? ThemePressed : ThemeSelected; textColour = ThemeTextSelected; }
            else if (active && hovered) background = ThemePressed;
            else if (hovered) background = ThemeHover;
        }
        if (background < ThemeColours) box->background = half4(theme.colours[background]);
        if ((hasText || hasBar) && textColour < ThemeColours) at<text.Text>(e)->colour = theme.colours[textColour];
    }
    if (!has<DrawRect>(e) || !(hasText || hasBar || box->background.a > 0 || has<CustomDraw>(e))) return;
    at<DrawRect>(e)->rect = row.rect;
    at<DrawRect>(e)->cut = row.clip;
}

/// Coverage (0..1) of a rounded box at `offset` pixels from its centre.
float boxCoverage(float2 offset, float2 size, float radius)
{
    radius = min(radius, 0.5 * min(size.x, size.y));
    float2 out = abs(offset) - 0.5 * size + radius;
    return saturate(0.5 - (length(max(out, float2(0, 0))) + min(max(out.x, out.y), 0) - radius));
}

/// Draws the background, the scroll bar thumb and the text.
colour WidgetLook(Entity e, in Box b, in Style s, in text.Text t, Widget, !CustomDraw, Pixel px)
{
    float4 background = float4(b.background);
    background.a *= boxCoverage(px.local, b.rect.zw, s.cornerRadius);
    // The scroll bar is at the right or bottom edge, so only pixels there read the thumb.
    bool nearBar = any(px.local > 0.5 * b.rect.zw - BarWidth);
    if (t.count == 0 && !nearBar) return background;
    float2 pixel = 0.5 * b.rect.zw + px.local;
    float coverage = 0;
    if (nearBar) {
        float4 thumb = unpackThumb(at<Box>(e)->thumb);
        if (thumb.z > 0) coverage = 0.4 * boxCoverage(pixel - thumb.xy - 0.5 * thumb.zw, thumb.zw, 8);
    }
    float4 textRect = float4(b.rect.xy + float2(b.padding, 0), b.rect.zw - float2(2 * b.padding, 0));
    if (t.count != 0) coverage = max(coverage, text.textCoverage(at<text.Text>(e), textRect, b.rect.xy + pixel));
    coverage *= t.colour.a;
    float a = coverage + background.a * (1 - coverage);
    return float4((t.colour.rgb * coverage + background.rgb * background.a * (1 - coverage)) / max(a, 1e-4), a);
}
