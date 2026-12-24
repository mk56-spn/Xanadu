module ui.ui2d;
using engine.turn;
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
// their parent, and later siblings (with their children) draw over earlier ones. A Popup is drawn over everything else.

/// Limits: visible widgets, nesting depth, and widget trees.
const uint MaxWidgets = 65536, MaxDepth = 62, MaxRoots = 256;
/// A widget's DrawOrder is this plus its Box.order, so widgets draw over everything with a lower DrawOrder.
public const uint WidgetOrder = 65536;

/// A widget's size and padding, and the results of Layout. Every pixel reads it, so it is kept to 64 bytes.
public component Box {
    float2 minSize;     // minimum size in pixels
    half2 padding;      // space between the edge and the content: at the sides, and at the top and bottom. One number sets both
    uint order;         // draw order among widgets, from 1; 0 if it isn't visible
    float4 rect;        // left, top, width, height on the target
    float4 clip;        // left, top, right, bottom of the visible area
    half4 background;   // background colour
    uint2 thumb;        // scroll bar thumb relative to rect: left | top << 16, width | height << 16
}

/// Background and text colours (Theme… indices from ui.theme) and corner radius in pixels.
public component Style { uint background = 255; uint textColour = 7; float cornerRadius; }

/// A line inside the widget's edge, on the sides given (Left | Bottom, …). With all four it follows Style.cornerRadius.
public component Border { uint colour = ThemeHairline; uint sides = AllSides; float width = 1; }
/// Values of Border.sides.
public const uint Left = 1, Top = 2, Right = 4, Bottom = 8, AllSides = 15;

/// A soft shadow around the widget, `drop` pixels below it. It may reach past the widget's parents.
public component Shadow { float blur = 24; float drop = 8; float opacity = 0.3; }

/// Places the children in a line. `align` is across the line, `justify` along it: 0 is the start, 0.5 the middle, 1 the end.
/// `align` can also be Stretch. With `columns` it is a grid instead: rows of that many equal cells, each as large as the largest
/// child, with `gap` both ways. Stretch makes the cells share the width.
public component Stack { uint direction; float gap; float align = -1; float justify; uint columns; }
/// Values of Stack.direction.
public const uint Vertical = 0, Horizontal = 1;
/// Stack.align value that makes each child fill the line's width.
public const float Stretch = -1;

/// Takes a share of the line's free space, proportional to `weight`, and ignores the size of its own content. On a root
/// widget, fills the target.
public component Grow { float weight; }
/// Places the widget at an offset from its parent's top left, outside the parent's Stack. `anchor` measures from elsewhere: how
/// far across and down the parent, and the same point of the widget, so (0.5, 0.5) is the middle on the middle and (1, 1) the
/// right bottom corner in the parent's. A root widget's parent is the target.
public component Position { float2 offset; float2 anchor; }

/// The size of what a widget draws itself, in pixels: it is no smaller than that and its padding. Its own system keeps it,
/// before Layout, as ui.words does for rich text.
public component Content { float2 size; }

/// Makes the content scroll in its Stack's direction (vertical without one), by the wheel, a scroll bar, or Page Up, Page Down, Home
/// and End while the pointer is over it. With Shift the wheel and the keys scroll a horizontal one. The bar is visible
/// when the content doesn't fit. Set Box.minSize or Grow, because the widget isn't sized to its content. `offset` can be set;
/// Layout computes `maxOffset` and clamps `offset` to it.
public component Scroll { float offset; float maxOffset; }

/// A widget that is visible only while it is open, above all other widgets and not clipped by its parents. It is placed beside
/// its parent widget, or at `point`, and moved to stay on the target. It can be a child of any widget, also of one inside
/// another popup, which then stays open with it. openPopup opens it. A press outside it or Escape closes it. Give it a
/// background, because only a drawn popup keeps the pointer from what is below it.
public component Popup { uint side; float2 point; }
/// Values of Popup.side: below the parent (above it if there is no room), right of the parent (or left of it), or at `point`.
public const uint Below = 0, RightOf = 1, AtPoint = 2;

/// Moves a widget and everything in it when drawn. Layout never sees it. It may leave its parent's box: only what scrolls
/// around it cuts it.
/// Clips under nested poses are exact for the innermost posed ancestor; above that they use the box round the turned clip.
/// The widget and what is in it need a DrawTurn, which every Widget has.
public component Pose { float2 move; float scale = 1; float turn; float2 skew; float2 pivot = float2(0.5, 0.5); }

/// Whether a pose changes anything. One at rest costs its widget nothing.
bool moves(Pose p) { return p.scale != 1 || p.turn != 0 || any(p.move != 0) || any(p.skew != 0); }

/// How a posed widget with that rect is drawn, inside what turns it already.
DrawTurn poseTurn(Pose p, float4 rect)
{
    float2 middle = rect.xy + rect.zw * p.pivot;
    float2 right = float2(cos(p.turn), sin(p.turn)) * p.scale, down = float2(-right.y, right.x);
    DrawTurn t = {};
    t.turned = 1;
    t.axes = float4(right + down * p.skew.y, right * p.skew.x + down);
    t.move = middle + p.move - (t.axes.xy * middle.x + t.axes.zw * middle.y);
    return t;
}

/// The pointer in the space of a widget's own Box.rect, as last drawn: where it is on a widget that a Pose moved or turned.
public float2 pointerFor(Entity e) { return isTurned(e) ? unturnPoint(get<DrawTurn>(e), Pointer.position) : Pointer.position; }

/// What a reaction asks of its widget: `when (ui.hovered) { … }`.
public bool hovered(Entity e) { return PointerState.hovered == e; }
public bool pressed(Entity e) { return PointerState.active == e; }
public bool focused(Entity e) { return Focus.widget == e; }
public bool selected(Entity e) { return has<Selected>(e); }

/// Hides the widget and everything in it.
public tag Hidden;
/// Receives pointer input: hover, and Clicked events.
public tag Control;
/// Draws the control in the selected colours.
public tag Selected;
/// Can have the keyboard focus. A press gives it the focus, and Tab and Shift+Tab move the focus between these widgets in
/// tree order. Enter and Space click the focused control.
public tag Focusable;
/// With Focusable: a click gives it the focus instead of a press, and not if the pointer was dragged in between.
public tag FocusOnClick;
/// With Focusable: handles the keyboard itself while it has the focus, so Enter and Space don't click it. Only Tab still
/// moves the focus.
public tag HandlesKeys;
/// The wheel over the widget doesn't scroll what the widget is in: its own system uses Pointer.wheel.
public tag HandlesWheel;
/// The widget isn't sized to its text. Text that doesn't fit is cut off.
public tag ClipText;
/// The widget is drawn by its own look instead of WidgetLook. It gets a DrawRect even without a background or text.
public tag CustomDraw;
/// With CustomDraw: a skin such as ui.aero draws the widget, instead of the look its own module has for it.
public tag Skinned;

/// Base prefab of all widgets. Draws a background and text.
public prefab Widget { Box; Style; text.Text(size: 14); DrawRect; DrawTurn; DrawOrder; }
public prefab Column : Widget { Stack(Vertical); }
public prefab Row : Widget { Stack(Horizontal); }
public prefab Label : Widget { }
/// A column that scrolls.
public prefab List : Column { Scroll; Grow(1); }
public prefab PopupColumn : Column { Popup; Box(float2(0, 0), 4); Style(ThemeRaised, ThemeText, 6); }
/// Give a button its words with buttonText: `prefab SaveButton : ui.Button { ui.buttonText("Save"); }`.
public prefab Button : Widget { Control; Focusable; Box(float2(0, 24), 8); Style(ThemeButton, ThemeText, 4); text.Text(size: 14, align: text.TextCentre); }

/// The text of a button. For a prefab, a singleton or cmd.Spawn.
/// A row of a table of buttons or menu items: what one asks for and its words. A panel that adds its buttons in a loop over a
/// table compiles many times faster than one that adds each by a line of its own.
public struct Named { uint verb; Characters words; };

public text.Text buttonText(Characters words, float size = 14) { return text.makeText(words, size, text.TextCentre); }

/// A pointer button was pressed and released on the same control. `buttons`: 1 left, 2 right, 4 middle.
public event Clicked { Entity widget; uint buttons; }

/// The pointer's interaction with the widgets. `clicked` has the same information as this frame's Clicked event.
public singleton PointerState {
    Entity hovered;     // the control under the pointer
    Entity top;         // the top drawn widget under the pointer (respects popups, clips and poses)
    Entity active;      // the control a button went down on, until every button is up
    Entity clicked;     // the control clicked this frame
    uint buttons;       // the buttons of that click
    Entity pressed;     // the drawn widget a button went down on this frame, unless that press closed a popup
    Entity dragged;     // the Scroll whose thumb is being dragged
    float grabOffset;   // where along the thumb it was grabbed
    uint topControl;    // the highest order of a control under the pointer; 0 is none
    uint topWidget;     // the highest order of any drawn widget under the pointer
    float2 pressedAt;   // where the button went down
    uint wasDragged;    // 1 once the pointer has moved more than DragDistance from there
}

/// The widget that has the keyboard focus. Set it with setFocus and clearFocus.
public singleton Focus {
    Entity widget;      // ENTITY_NONE if no widget has the focus
    uint byKeyboard;    // 1 if Tab gave it the focus; the outline is drawn then, except around a HandlesKeys widget
    uint typing;        // 1 while the widget handles the keyboard (HandlesKeys). Skip the game's own keys then.
}

/// The outline around the focused widget.
singleton FocusOutline { DrawRect; DrawTurn; DrawOrder; }

public void setFocus(Entity widget) { Focus.widget = widget; Focus.byKeyboard = 0; Focus.typing = has<HandlesKeys>(widget) ? 1 : 0; }
public void clearFocus() { setFocus(ENTITY_NONE); }

/// The open popups. Each belongs to a widget inside the one before it and is drawn above it.
public singleton PopupState {
    Entity top;         // the popup that gets this frame's keys: the top one when the frame began, or ENTITY_NONE
    uint count;
    Entity opened[8];
}
public const uint MaxPopups = 8;

/// The visible widgets, indexed by Box.order - 1.
pool Buffer widgetsByOrder { type: Entity, rows: MaxWidgets };
pool Buffer widgetCount { type: uint, rows: 1 };
/// The root widgets.
pool Buffer rootCount { type: uint, rows: 1 };
pool Buffer roots { type: Entity, rows: MaxRoots };

/// Updates PointerState, Focus and scrolling, and emits Clicked events. Uses the positions from the last Layout.
public void HandleInput() { FindWidgetUnderPointer(); HandlePointerAndKeys(); }

/// Computes the size, position and colours of every widget.
public void Layout() { text.Layout(); FindRoots(); LayoutTrees(); }

[LastFrame] void FindWidgetUnderPointer(Entity e, in Box b, in DrawRect r)
{
    if (b.order == 0) return;
    float2 p = pointOn(e, Pointer.position);
    if (any(p < max(b.rect.xy, b.clip.xy)) || any(p >= min(b.rect.xy + b.rect.zw, b.clip.zw))) return;
    if (has<Control>(e)) PointerState.topControl = max(PointerState.topControl, b.order);
    if (r.rect.z > 0) PointerState.topWidget = max(PointerState.topWidget, b.order);
}

/// How many of the open popups, counted from the first, it takes to reach the one that contains `e`. 0 if none does.
public uint popupLevel(Entity e)
{
    for (; PopupState.count != 0 && has<Box>(e); e = parentOf(e))
        for (uint k = 0; k < PopupState.count && has<Popup>(e); k++) if (PopupState.opened[k] == e) return k + 1;
    return 0;
}

/// Opens a popup, and closes those that don't contain its parent. Call it between HandleInput and Layout.
public void openPopup(Entity popup, uint side)
{
    at<Popup>(popup)->side = side;
    PopupState.count = min(popupLevel(parentOf(popup)), MaxPopups - 1);
    PopupState.opened[PopupState.count++] = popup;
}

/// Opens a popup with its corner at a point of the target.
public void openPopup(Entity popup, float2 point)
{
    at<Popup>(popup)->point = point;
    openPopup(popup, AtPoint);
}

/// Closes the popups above the first `count`.
public void closePopups(uint count) { PopupState.count = min(PopupState.count, count); }

/// Closes popups that the last Layout didn't place, because they or their parents are hidden or deleted.
void closeMissingPopups()
{
    for (uint k = 0; k < PopupState.count; k++)
        if (!has<Popup>(PopupState.opened[k]) || get<Box>(PopupState.opened[k]).order == 0) PopupState.count = k;
}

/// Whether the focused widget gets this frame's keys. A popup takes them from every widget outside it.
public bool focusHasKeys()
{
    Entity e = Focus.widget;
    while (PopupState.top != ENTITY_NONE && has<Box>(e) && e != PopupState.top) e = parentOf(e);
    return has<Box>(e);
}

/// How far the pointer moves from a press, in pixels, before it counts as a drag.
const float DragDistance = 3;

void HandlePointerAndKeys()
{
    updateTheme();
    Entity hovered = ENTITY_NONE, active = PointerState.active, top = ENTITY_NONE;
    if (PointerState.topControl != 0) hovered = widgetsByOrder[PointerState.topControl - 1];
    if (PointerState.topWidget != 0) top = widgetsByOrder[PointerState.topWidget - 1];
    PointerState.topControl = 0;
    PointerState.topWidget = 0;
    if (!has<Box>(hovered)) hovered = ENTITY_NONE;
    if (!has<Box>(active)) active = ENTITY_NONE;
    bool wasActive = active != ENTITY_NONE;

    closeMissingPopups();
    PopupState.top = PopupState.count != 0 ? PopupState.opened[PopupState.count - 1] : ENTITY_NONE;
    uint level = popupLevel(top);
    if (level != 0 && has<Box>(hovered) && get<Box>(hovered).order < get<Box>(PopupState.opened[level - 1]).order) hovered = ENTITY_NONE;
    if (level != 0 || PopupState.count == 0) scrollByInput(top);
    // A press that closes a popup does nothing else.
    bool closes = Pointer.pressed != 0 && level < PopupState.count;
    if (closes) closePopups(level);
    else if (PopupState.count != 0 && keyPressed(KeyEscape)) closePopups(PopupState.count - 1);
    PointerState.pressed = Pointer.pressed != 0 && !closes ? top : ENTITY_NONE;
    PointerState.top = top;

    if (!wasActive && !closes && (Pointer.pressed & 1) != 0 && startThumbDrag(top, pointerFor(top), PointerState.grabOffset)) PointerState.dragged = top;
    if ((Pointer.held & 1) == 0 || !has<Scroll>(PointerState.dragged)) PointerState.dragged = ENTITY_NONE;
    bool dragging = PointerState.dragged != ENTITY_NONE;
    if (dragging) { dragThumb(PointerState.dragged, pointerFor(PointerState.dragged), PointerState.grabOffset); hovered = ENTITY_NONE; }
    PointerState.clicked = ENTITY_NONE;
    PointerState.buttons = 0;
    if (wasActive && Pointer.released != 0 && active == hovered) {
        PointerState.clicked = active;
        PointerState.buttons = Pointer.released;
        cmd.Emit(Clicked(active, Pointer.released));
    }
    if (!wasActive && !closes && Pointer.pressed != 0) {
        active = hovered;
        PointerState.pressedAt = Pointer.position;
        PointerState.wasDragged = 0;
        // A press in a popup on something that can't have the focus, such as a menu's item, leaves the focus where it is.
        bool focuses = has<Focusable>(hovered);
        if (!dragging && !has<FocusOnClick>(hovered) && (focuses || level == 0)) setFocus(focuses ? hovered : ENTITY_NONE);
    }
    if (any(abs(Pointer.position - PointerState.pressedAt) > DragDistance)) PointerState.wasDragged = 1;
    if (has<FocusOnClick>(PointerState.clicked) && PointerState.wasDragged == 0) setFocus(PointerState.clicked);
    if (Pointer.held == 0) active = ENTITY_NONE;
    PointerState.hovered = hovered;
    PointerState.active = active;

    if (!has<Focusable>(Focus.widget) || get<Box>(Focus.widget).order == 0) clearFocus();
    if (keyTyped(KeyTab)) moveFocus(keyHeld(KeyLeftShift) || keyHeld(KeyRightShift));
    else if (Focus.typing == 0 && has<Control>(Focus.widget) && focusHasKeys() && PointerState.clicked == ENTITY_NONE && (keyPressed(KeyReturn) || keyPressed(KeySpace))) {
        PointerState.clicked = Focus.widget;
        PointerState.buttons = 1;
        cmd.Emit(Clicked(Focus.widget, 1));
    }
}

/// Gives the focus to the next or previous Focusable widget in draw order, and scrolls it into view. While a popup is open, only
/// its own widgets can get the focus.
void moveFocus(bool backward)
{
    uint n = widgetCount[0], at = has<Box>(Focus.widget) ? get<Box>(Focus.widget).order - 1 : backward ? 0 : n - 1;
    for (uint i = 0; i < n; i++) {
        at = (at + (backward ? n - 1 : 1)) % n;
        Entity e = widgetsByOrder[at];
        if (!has<Focusable>(e) || popupLevel(e) < PopupState.count) continue;
        setFocus(e);
        Focus.byKeyboard = 1;
        scrollIntoView(e);
        return;
    }
}

/// Scrolls every Scroll that contains the widget so that the widget is visible. Uses the positions from the last Layout.
public void scrollIntoView(Entity widget)
{
    float4 rect = get<Box>(widget).rect;
    for (Entity e = parentOf(widget); has<Box>(e); e = parentOf(e)) {
        if (!has<Scroll>(e) || get<Scroll>(e).maxOffset <= 0) continue;
        Box b = get<Box>(e);
        uint direction = stackDirection(e);
        float length = swapAxes(direction, rect.zw).x, padding = swapAxes(direction, float2(b.padding)).x, room = swapAxes(direction, b.rect.zw).x - 2 * padding;
        float start = swapAxes(direction, rect.xy - b.rect.xy).x - padding;
        Scroll* s = at<Scroll>(e);
        float old = s->offset, moved = start < 0 ? start : max(min(start + length - room, start), 0);
        s->offset = clamp(old + moved, 0, s->maxOffset);
        rect.xy -= swapAxes(direction, float2(s->offset - old, 0));
    }
}

/// Scroll distance per wheel step, the share of its length a page key scrolls, scroll bar width and minimum thumb length, in pixels.
const float WheelStep = 48, PageShare = 0.9, BarWidth = 10, MinThumbLength = 24;

/// Scrolls what `e`, the widget under the pointer, is in: by the wheel, or by keys unless the focused widget takes them (a field, a tree).
void scrollByInput(Entity e)
{
    bool sideways = keyHeld(KeyLeftShift) || keyHeld(KeyRightShift);
    if (Pointer.wheel != 0) scroll(e, -float(Pointer.wheel) * WheelStep, 0, sideways);
    if (Focus.typing != 0 || (has<Focusable>(Focus.widget) && !has<Control>(Focus.widget))) return;
    float pages = (keyTyped(KeyPageDown) ? PageShare : 0) - (keyTyped(KeyPageUp) ? PageShare : 0);
    if (keyPressed(KeyEnd)) pages = 1e6;
    if (keyPressed(KeyHome)) pages = -1e6;
    if (pages != 0) scroll(e, 0, pages, sideways);
}

/// Scrolls the innermost scrollable widget that contains `e`, but none outside the popup that `e` is in, by `pixels` and by `pages` of
/// its own length. `sideways` passes over those that don't scroll horizontally.
void scroll(Entity e, float pixels, float pages, bool sideways)
{
    for (; has<Box>(e); e = has<Popup>(e) ? ENTITY_NONE : parentOf(e)) {
        if (has<HandlesWheel>(e)) return;
        if (!has<Scroll>(e) || get<Scroll>(e).maxOffset <= 0 || (sideways && stackDirection(e) != Horizontal)) continue;
        Scroll* s = at<Scroll>(e);
        s->offset = clamp(s->offset + pixels + pages * swapAxes(stackDirection(e), get<Box>(e).rect.zw).x, 0, s->maxOffset);
        return;
    }
}

/// Unpacks Box.thumb to left, top, width, height. The width is 0 when there is no scroll bar.
public float4 unpackThumb(uint2 thumb) { return float4(thumb.x & 0xFFFF, thumb.x >> 16, thumb.y & 0xFFFF, thumb.y >> 16); }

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
    float padding = swapAxes(direction, float2(b.padding)).x;
    float track = swapAxes(direction, b.rect.zw).x - 2 * padding - swapAxes(direction, unpackThumb(b.thumb).zw).x;
    float start = swapAxes(direction, point - b.rect.xy).x - padding - grab;
    Scroll* s = at<Scroll>(e);
    s->offset = track > 0 ? saturate(start / track) * s->maxOffset : 0;
}

/// Collects the roots: visible widgets, except popups, whose parent isn't a widget. Also clears every DrawRect; LayoutTrees sets the visible ones.
void FindRoots(Entity e, ref Box b, ref DrawRect r)
{
    b.order = 0;
    r.rect = float4(0, 0, 0, 0);
    if (has<Hidden>(e) || has<Box>(parentOf(e)) || has<Popup>(e)) return;
    uint n;
    InterlockedAdd(rootCount[0], 1, n);
    if (n < MaxRoots) roots[n] = e;
}

const float Unclipped = 1000000;    // farther than anything is

/// Working data of a visible widget during layout. Rows are grouped by tree depth, and a parent's children are consecutive.
struct LayoutRow {
    Entity widget;
    uint firstChild;    // row of its first child
    uint children;
    uint popups;        // open popups that belong to it; their rows follow its children's
    uint treeSize;      // widgets in its tree, including itself but not its popups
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
    uint columns;       // of a grid; 0 for a line
    float2 padding;
    float2 desiredSize; // from its content
    float2 position;
    float2 anchor;
    float4 rect;
    float4 clip;
    float4 scrollClip;  // what scrolls around it leaves visible, all that cuts a posed widget
    uint2 thumb;
    uint hasPose;
    uint turnedBy;      // the row of the innermost posed widget it is in, or is, plus 1; 0 without one
};
pool Buffer layoutRows { type: LayoutRow, rows: MaxWidgets };

/// Lays out all trees in one workgroup, one depth level at a time and one widget per thread. The first pass goes down and
/// collects the widgets, the second goes up and measures them, the third goes down and places them. An open popup is laid out
/// as a tree of its own, but placed right after its parent, whose position it needs.
[Groups(1, 256)]
void LayoutTrees(uint group, uint thread)
{
    groupshared uint starts[64];
    groupshared uint next;
    groupshared uint popupRows[8];
    groupshared uint popupParents[8];   // entity ids

    LayoutRow* rows = layoutRows;
    if (thread == 0) {
        uint n = min(rootCount[0], MaxRoots);
        rootCount[0] = 0;
        // FindRoots adds the roots in any order. Sort them by id so that overlapping trees keep the same draw order.
        for (uint i = 0; i < n; i++) {
            Entity e = roots[i];
            uint k = i;
            for (; k > 0 && rows[k - 1].widget.id > e.id; k--) rows[k].widget = rows[k - 1].widget;
            rows[k].widget = e;
        }
        for (uint k = 0; k < PopupState.count; k++) {
            Entity e = PopupState.opened[k];
            bool hidden = !has<Box>(e) || has<Hidden>(e);
            popupRows[k] = ~0;
            popupParents[k] = hidden ? ~0 : parentOf(e).id;
            if (!hidden && k == 0 && !has<Box>(parentOf(e))) { popupRows[k] = n; rows[n++].widget = e; }
        }
        starts[0] = 0;
        starts[1] = n;
        next = n;
    }
    AllMemoryBarrierWithGroupSync();

    uint levels = 0;
    while (levels < MaxDepth && starts[levels] < starts[levels + 1]) {
        for (uint i = starts[levels] + thread; i < starts[levels + 1]; i += 256) {
            uint children = readWidget(rows[i]), opened = 0, first;
            for (uint k = 0; k < PopupState.count; k++) if (popupParents[k] == rows[i].widget.id) opened++;
            InterlockedAdd(next, children + opened, first);
            bool fits = first + children + opened <= MaxWidgets;
            rows[i].firstChild = first;
            rows[i].children = fits ? children : 0;
            rows[i].popups = fits ? opened : 0;
            addChildRows(rows, i);
            first += children;
            for (uint k = 0; k < PopupState.count && rows[i].popups != 0; k++)
                if (popupParents[k] == rows[i].widget.id) { popupRows[k] = first; rows[first++].widget = PopupState.opened[k]; }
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
            if (has<Popup>(rows[i].widget)) rows[i].rect = popupRect(rows[i], float4(0, 0, 0, 0));
            else rows[i].rect = rows[i].weight > 0 ? float4(0, 0, screenSize) : float4(rows[i].position + round(rows[i].anchor * (screenSize - rows[i].desiredSize)), rows[i].desiredSize);
            rows[i].clip = rows[i].scrollClip = float4(0, 0, screenSize);
            rows[i].turnedBy = 0;
            rows[i].order = order;
            order += rows[i].treeSize;
        }
        for (uint k = 0; k < PopupState.count; k++) {
            uint i = popupRows[k];
            if (i == ~0 || i < starts[1]) continue;
            rows[i].clip = rows[i].scrollClip = float4(0, 0, screenSize);
            rows[i].turnedBy = 0;
            rows[i].order = order;
            order += rows[i].treeSize;
        }
        widgetCount[0] = min(order - 1, MaxWidgets);
        FocusOutline.DrawRect.rect = float4(0, 0, 0, 0);
    }
    AllMemoryBarrierWithGroupSync();
    for (uint level = 0; level < levels; level++) {
        for (uint i = starts[level] + thread; i < starts[level + 1]; i += 256) {
            placeChildren(rows, i);
            for (uint k = rows[i].firstChild + rows[i].children, end = k + rows[i].popups; k < end; k++) rows[k].rect = popupRect(rows[k], drawnRect(rows, rows[i]));
            writeWidget(rows, i);
            if (Focus.byKeyboard != 0 && Focus.typing == 0 && rows[i].widget == Focus.widget) placeOutline(rows, i);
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
    row.columns = 0;
    row.hasStack = has<Stack>(e) ? 1 : 0;
    row.hasPose = has<Pose>(e) && has<DrawTurn>(e) && moves(get<Pose>(e)) ? 1 : 0;
    if (row.hasStack != 0) {
        Stack s = get<Stack>(e);
        row.direction = s.direction;
        row.gap = s.gap;
        row.align = s.align;
        row.justify = s.justify;
        row.columns = s.columns;
        if (s.columns != 0) row.direction = Vertical;
    }
    row.weight = has<Grow>(e) ? get<Grow>(e).weight : 0;
    row.hasScroll = has<Scroll>(e) ? 1 : 0;
    row.scrollOffset = row.hasScroll != 0 ? get<Scroll>(e).offset : 0;
    row.hasPosition = has<Position>(e) ? 1 : 0;
    Position place = {};
    if (row.hasPosition != 0) place = get<Position>(e);
    row.position = place.offset;
    row.anchor = place.anchor;
    if (has<text.Text>(e)) {
        text.Text t = get<text.Text>(e);
        if (t.count != 0 && !has<ClipText>(e)) row.desiredSize = max(row.desiredSize, ceil(float2(t.width, text.textHeight(t.size))) + float2(2 * b.padding.x, 0));
    }
    if (has<Content>(e)) row.desiredSize = max(row.desiredSize, ceil(get<Content>(e).size) + 2 * row.padding);
    uint shown = 0;
    for (uint i = 0; i < childCount(e); i++) if (isVisible(childAt(e, i))) shown++;
    return shown;
}

bool isVisible(Entity e) { return has<Box>(e) && !has<Hidden>(e) && !has<Popup>(e); }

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

/// The size of a grid of `count` cells of this size.
float2 gridSize(LayoutRow row, float2 cell, uint count)
{
    float2 cells = float2(min(count, row.columns), (count + row.columns - 1) / row.columns);
    return cells * cell + max(cells - 1, 0) * row.gap;
}

/// Computes a widget's desired size from its children: the sum along the stack direction, the maximum across it.
void measureWidget(LayoutRow* rows, uint i)
{
    LayoutRow row = rows[i];
    float2 most = float2(0, 0), line = float2(0, 0);
    uint inLine = 0;
    for (uint k = row.firstChild; k < row.firstChild + row.children; k++) {
        row.treeSize += rows[k].treeSize;
        if (rows[k].hasPosition != 0) { most = max(most, select(rows[k].anchor == 0, rows[k].position, float2(0, 0)) + rows[k].desiredSize); continue; }
        if (row.hasStack == 0) { most = max(most, rows[k].desiredSize); continue; }
        if (row.columns != 0) { line = max(line, rows[k].desiredSize); inLine++; continue; }
        float2 child = swapAxes(row.direction, rows[k].desiredSize);
        line = float2(line.x + child.x + (inLine++ == 0 ? 0 : row.gap), max(line.y, child.y));
    }
    if (row.columns != 0) line = swapAxes(Vertical, gridSize(row, line, inLine));
    float2 inside = swapAxes(row.direction, max(most, swapAxes(row.direction, line)) + 2 * row.padding);
    if (row.hasScroll != 0) inside = float2(0, inside.y + max(BarWidth - swapAxes(row.direction, row.padding).y, 0));
    if (row.children != 0) rows[i].desiredSize = max(row.desiredSize, swapAxes(row.direction, inside));
    rows[i].treeSize = row.treeSize;
}

/// Sets the rect (in whole pixels), clip and draw order of a widget's children. The content of a Scroll keeps its full length,
/// is moved by the scroll offset, and is clipped to the area inside the padding and the bar.
void placeChildren(LayoutRow* rows, uint i)
{
    LayoutRow row = rows[i];
    float2 room = swapAxes(row.direction, max(row.rect.zw - 2 * row.padding, float2(0, 0))), padding = swapAxes(row.direction, row.padding);
    float used = 0, totalWeight = 0, contentLength = 0;
    float2 cell = float2(0, 0);
    uint inLine = 0;
    for (uint k = row.firstChild; k < row.firstChild + row.children; k++) {
        float desired = swapAxes(row.direction, rows[k].desiredSize).x;
        if (rows[k].hasPosition != 0) { contentLength = max(contentLength, swapAxes(row.direction, rows[k].position).x + desired - padding.x); continue; }
        if (row.hasStack == 0) { contentLength = max(contentLength, desired); continue; }
        if (row.columns != 0) { cell = max(cell, rows[k].desiredSize); inLine++; continue; }
        if (inLine++ != 0) used += row.gap;
        totalWeight += rows[k].weight;
        if (rows[k].weight <= 0) used += desired;
    }
    if (row.columns != 0) used = gridSize(row, cell, inLine).y;
    float freeSpace = max(room.x - used, 0), next = totalWeight > 0 ? 0 : freeSpace * row.justify;

    float2 from = row.rect.xy + row.padding;
    float4 clip = float4(max(row.clip.xy, row.rect.xy), min(row.clip.zw, row.rect.xy + row.rect.zw));
    float4 scrollClip = row.scrollClip;
    uint turnedBy = row.turnedBy;
    if (row.hasPose != 0) {
        DrawTurn own = poseTurn(get<Pose>(row.widget), row.rect);
        own.outside = row.scrollClip;
        if (turnedBy != 0) {
            DrawTurn around = get<DrawTurn>(rows[turnedBy - 1].widget);
            float4 within = turnBounds(around, row.scrollClip);
            own.outside = float4(max(around.outside.xy, within.xy), min(around.outside.zw, within.zw));
            own.move = turnPoint(around, own.move);
            own.axes = float4(around.axes.xy * own.axes.x + around.axes.zw * own.axes.y, around.axes.xy * own.axes.z + around.axes.zw * own.axes.w);
        }
        *at<DrawTurn>(row.widget) = own;
        turnedBy = i + 1;
        rows[i].turnedBy = turnedBy;
        // Its own space starts here: what cut it so far cuts it as `outside`.
        clip = float4(row.rect.xy, row.rect.xy + row.rect.zw);
        rows[i].clip = clip;
        scrollClip = float4(-Unclipped, -Unclipped, Unclipped, Unclipped);
    }
    float2 scrolled = float2(0, 0);
    rows[i].maxScroll = 0;
    rows[i].thumb = uint2(0, 0);
    if (row.hasScroll != 0) {
        float maxScroll = max(max(used, contentLength) - room.x, 0), offset = round(clamp(row.scrollOffset, 0, maxScroll));
        if (maxScroll > 0) {
            room.y = max(room.y - max(BarWidth - padding.y, 0), 0);
            float thumb = min(max(room.x * room.x / (room.x + maxScroll), MinThumbLength), room.x);
            float edge = swapAxes(row.direction, row.rect.zw).y - BarWidth + 2;
            uint2 start = uint2(max(round(swapAxes(row.direction, float2(padding.x + (room.x - thumb) * offset / maxScroll, edge))), 0));
            uint2 size = uint2(round(swapAxes(row.direction, float2(thumb, BarWidth - 4))));
            rows[i].thumb = uint2(start.x | start.y << 16, size.x | size.y << 16);
        }
        rows[i].scrollOffset = clamp(row.scrollOffset, 0, maxScroll);
        rows[i].maxScroll = maxScroll;
        scrolled = swapAxes(row.direction, float2(offset, 0));
        float2 end = from + swapAxes(row.direction, room);
        clip = float4(max(clip.xy, from), min(clip.zw, end));
        scrollClip = float4(max(scrollClip.xy, from), min(scrollClip.zw, end));
        if (row.hasStack == 0) room.x += maxScroll;
    }

    // A grid's cells share the width when they stretch, and stand together at `align` when they don't.
    float2 corner = float2(0, next);
    if (row.columns != 0 && row.align < 0) cell.x = max((room.y - (row.columns - 1) * row.gap) / row.columns, 0);
    else if (row.columns != 0) corner.x = (room.y - gridSize(row, cell, inLine).x) * row.align;
    uint order = row.order + 1, placed = 0;
    for (uint k = row.firstChild; k < row.firstChild + row.children; k++) {
        float4 rect;
        if (rows[k].hasPosition != 0) rect = float4(row.rect.xy + rows[k].position + round(rows[k].anchor * (row.rect.zw - rows[k].desiredSize)), rows[k].desiredSize);
        else if (row.hasStack == 0) rect = float4(from, swapAxes(row.direction, room));
        else if (row.columns != 0) {
            float2 near = corner + float2(placed % row.columns, placed / row.columns) * (cell + row.gap), far = round(near + cell);
            placed++;
            rect = float4(from + round(near), far - round(near));
        } else {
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
        rows[k].scrollClip = scrollClip;
        rows[k].turnedBy = turnedBy;
        rows[k].order = order;
        order += rows[k].treeSize;
    }
}

/// Pixels between a popup and the widget above or below it.
const float PopupGap = 2;

/// A popup's rect, for a parent at `parent`. It goes to the other side of the parent if it fits only there, and is then moved
/// and cut to stay on the target. Below a widget, it is at least as wide as the widget.
float4 popupRect(LayoutRow row, float4 parent)
{
    Popup p = get<Popup>(row.widget);
    float2 size = row.desiredSize, at = p.point;
    if (p.side == Below) {
        size.x = max(size.x, parent.z);
        float above = parent.y - PopupGap - size.y;
        at = parent.xy + float2(0, parent.w + PopupGap);
        if (at.y + size.y > screenSize.y && above >= 0) at.y = above;
    } else if (p.side == RightOf) {
        float left = parent.x - row.padding.x - size.x;
        at = parent.xy + float2(parent.z + row.padding.x, -row.padding.y);
        if (at.x + size.x > screenSize.x && left >= 0) at.x = left;
    }
    size = min(size, screenSize);
    return round(float4(clamp(at, float2(0, 0), screenSize - size), size));
}

/// A widget's rect as it is on the target: the box round it when it is turned.
float4 drawnRect(LayoutRow* rows, LayoutRow row)
{
    if (row.turnedBy == 0) return row.rect;
    float4 box = turnBounds(get<DrawTurn>(rows[row.turnedBy - 1].widget), float4(row.rect.xy, row.rect.xy + row.rect.zw));
    return float4(box.xy, box.zw - box.xy);
}

/// Turns what is drawn for a row as the row's posed widget is.
void writeTurn(Entity e, LayoutRow* rows, LayoutRow row)
{
    if (row.turnedBy == 0) { if (at<DrawTurn>(e)->turned != 0) at<DrawTurn>(e)->turned = 0; }
    else if (rows[row.turnedBy - 1].widget != e) *at<DrawTurn>(e) = get<DrawTurn>(rows[row.turnedBy - 1].widget);
}

/// Writes the layout results to the widget's components, and its colours, which for a control depend on the pointer.
void writeWidget(LayoutRow* rows, uint i)
{
    LayoutRow row = rows[i];
    Entity e = row.widget;
    Box* box = at<Box>(e);
    box->order = row.order;
    box->rect = row.rect;
    box->clip = row.clip;
    box->thumb = row.thumb;
    if (row.hasScroll != 0) { at<Scroll>(e)->offset = row.scrollOffset; at<Scroll>(e)->maxOffset = row.maxScroll; }
    if (row.order <= MaxWidgets) widgetsByOrder[row.order - 1] = e;
    if (has<DrawOrder>(e)) at<DrawOrder>(e)->order = WidgetOrder + row.order;

    bool hasText = has<text.Text>(e) && at<text.Text>(e)->count != 0, hasBar = row.thumb.y != 0;
    if (has<Style>(e)) {
        Style s = get<Style>(e);
        uint background = s.background, textColour = s.textColour;
        if (has<Control>(e) && !has<HandlesKeys>(e)) {
            bool active = PointerState.active == e, hovered = PointerState.hovered == e;
            if (has<Selected>(e)) { background = hovered ? ThemePressed : ThemeSelected; textColour = ThemeTextSelected; }
            else if (background == ThemePrimary) { }
            else if (active && hovered) background = ThemePressed;
            else if (hovered || row.popups != 0) background = ThemeHover;
        }
        if (background == ThemeClear || background == ThemeNone && has<Control>(e)) box->background = half4(0);
        if (background < ThemeColours) box->background = half4(Theme.colours[background]);
        if ((hasText || hasBar) && textColour < ThemeColours) at<text.Text>(e)->colour = Theme.colours[textColour];
    }
    if (has<DrawTurn>(e)) writeTurn(e, rows, row);
    if (!has<DrawRect>(e) || !(hasText || hasBar || box->background.a > 0 || has<CustomDraw>(e) || has<Border>(e))) return;
    // A shadow is drawn by the widget's own look, so its rect is larger by the shadow on every side.
    float around = has<Shadow>(e) ? get<Shadow>(e).blur + get<Shadow>(e).drop : 0;
    at<DrawRect>(e)->rect = float4(row.rect.xy - around, row.rect.zw + 2 * around);
    at<DrawRect>(e)->cut = float4(row.clip.xy - around, row.clip.zw + around);
}

/// Puts the outline around a widget: OutlineWidth outside its edge, and drawn just after the widget itself.
void placeOutline(LayoutRow* rows, uint i)
{
    LayoutRow row = rows[i];
    FocusOutline.DrawTurn.turned = 0;
    if (row.turnedBy != 0) FocusOutline.DrawTurn = get<DrawTurn>(rows[row.turnedBy - 1].widget);
    FocusOutline.DrawRect.rect = float4(row.rect.xy - OutlineWidth, row.rect.zw + 2 * OutlineWidth);
    FocusOutline.DrawRect.cut = float4(row.clip.xy - OutlineWidth, row.clip.zw + OutlineWidth);
    FocusOutline.DrawOrder.order = WidgetOrder + row.order + 1;
}

const float OutlineWidth = 2;

colour FocusOutlineLook(in DrawRect r, FocusOutline, Pixel px)
{
    float4 c = Theme.colours[ThemeAccent];
    c.a *= boxCoverage(px.local, r.rect.zw, 6) - boxCoverage(px.local, r.rect.zw - 2 * OutlineWidth, 4);
    return c;
}

/// Coverage (0..1) of a rounded box at `offset` pixels from its centre.
public float boxCoverage(float2 offset, float2 size, float radius)
{
    radius = min(radius, 0.5 * min(size.x, size.y));
    float2 out = abs(offset) - 0.5 * size + radius;
    return saturate(0.5 - (length(max(out, float2(0, 0))) + min(max(out.x, out.y), 0) - radius));
}

/// `top` drawn over `under`.
public float4 over(float4 top, float4 under)
{
    float a = top.a + under.a * (1 - top.a);
    return float4((top.rgb * top.a + under.rgb * under.a * (1 - top.a)) / max(a, 1e-4), a);
}

/// How much of a pixel a border covers, at `offset` pixels from the widget's centre.
public float borderCoverage(Border border, float2 offset, float2 size, float radius)
{
    if (border.sides == AllSides) return boxCoverage(offset, size, radius) - boxCoverage(offset, size - 2 * border.width, max(radius - border.width, 0));
    float2 low = 0.5 * size + offset, high = 0.5 * size - offset;
    bool4 sides = bool4((border.sides & Left) != 0 && low.x < border.width, (border.sides & Top) != 0 && low.y < border.width,
        (border.sides & Right) != 0 && high.x < border.width, (border.sides & Bottom) != 0 && high.y < border.width);
    return any(sides) ? boxCoverage(offset, size, radius) : 0;
}

/// The colour of a shadow under a rounded box, at `offset` pixels from the box's centre.
public float4 shadowColour(Shadow shadow, float2 offset, float2 size, float radius)
{
    float2 out = abs(offset - float2(0, shadow.drop)) - 0.5 * size + radius;
    float away = length(max(out, float2(0, 0))) + min(max(out.x, out.y), 0) - radius, near = saturate(0.5 - 0.5 * away / shadow.blur);
    return float4(0, 0, 0, shadow.opacity * near * near * (3 - 2 * near));
}

/// The background, the scroll bar thumb and the text, at `offset` pixels from the widget's centre.
float4 widgetColour(Entity e, Box b, float radius, text.Text* t, float2 offset)
{
    float4 background = float4(b.background);
    background.a *= boxCoverage(offset, b.rect.zw, radius);
    // The scroll bar is at the right or bottom edge, so only pixels there read the thumb.
    bool nearBar = any(offset > 0.5 * b.rect.zw - BarWidth);
    if (t.count == 0 && !nearBar) return background;
    float2 pixel = 0.5 * b.rect.zw + offset;
    float coverage = 0;
    if (nearBar) {
        float4 thumb = unpackThumb(at<Box>(e)->thumb);
        if (thumb.z > 0) coverage = 0.4 * boxCoverage(pixel - thumb.xy - 0.5 * thumb.zw, thumb.zw, 8);
    }
    float4 textRect = float4(b.rect.xy + float2(b.padding.x, 0), b.rect.zw - float2(2 * b.padding.x, 0));
    if (t.count != 0) coverage = max(coverage, text.textCoverage(t, textRect, b.rect.xy + pixel));
    return over(float4(t.colour.rgb, t.colour.a * coverage), background);
}

/// A widget with neither a border nor a shadow, which is most of them.
colour WidgetLook(Entity e, in Box b, in Style s, in text.Text t, Widget, !CustomDraw, !Border, !Shadow, Pixel px)
{
    return widgetColour(e, b, s.cornerRadius, t, px.local);
}

colour BorderedLook(Entity e, in Box b, in Style s, in text.Text t, in Border border, Widget, !CustomDraw, !Shadow, Pixel px)
{
    float4 line = Theme.colours[border.colour];
    line.a *= borderCoverage(border, px.local, b.rect.zw, s.cornerRadius);
    return over(line, widgetColour(e, b, s.cornerRadius, t, px.local));
}

colour ShadowedLook(Entity e, in Box b, in Style s, in text.Text t, in Shadow shadow, Widget, !CustomDraw, Pixel px)
{
    float4 c = over(widgetColour(e, b, s.cornerRadius, t, px.local), shadowColour(shadow, px.local, b.rect.zw, s.cornerRadius));
    if (!has<Border>(e)) return c;
    Border border = get<Border>(e);
    float4 line = Theme.colours[border.colour];
    line.a *= borderCoverage(border, px.local, b.rect.zw, s.cornerRadius);
    return over(line, c);
}
