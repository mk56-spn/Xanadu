module ui.ui2d;
use engine.input;
use engine.text as text;
use ui.theme;

// Widgets: entities in the entity tree, laid out, pressed and drawn.
//
//     singleton Menu : ui.Column { }
//     prefab PlayButton : ui.Button { }
//     void Start() { Build(); }
//     void Frame() { ui.React(); Play(); ui.Layout(); }
//     void Play(PlayButton, ui.Pressed[] presses) { … }
//
// A widget is as big as its words, or as what is in it, and at least its Box's size. A Stack lays its children in a line in
// the tree's order; with none, each child fills the widget. What doesn't fit a widget is cut at its edge. A child paints over
// its parent, and a later sibling, with all that is in it, over an earlier one.

/// How many widgets show at once, how deep they nest, and how many trees of them there are.
const uint MostWidgets = 65536u, Deepest = 62u, MostRoots = 256u;
/// A widget's DrawOrder: this and its place in the painting order, so a game's own looks are under every widget.
public const uint WidgetOrder = 65536u;

/// What a widget asks for, then where Layout put it. Every pixel reads it, so it is kept to 64 bytes.
public component Box {
    float2 size;        // at least this big, in pixels
    float pad;          // room between its edge and what is in it
    uint order;         // its place in the painting order, from 1; 0 while it doesn't show
    float4 at;          // left, top, width, height on the target
    float4 cut;         // left, top, right, bottom: what the widgets around it leave of it
    half4 fill;         // the colour under its words
    uint2 thumb;        // its scroll bar's thumb from its top left, in whole pixels: left | top << 16, width | height << 16
}

/// What a widget is painted with: the theme's colours (ui.theme's Theme*), and how round its corners are.
public component Style { uint fill = 255u; uint ink = 7u; float round; }

/// Lays its children in a line.
public component Stack { uint way; float gap; float across = -1.0; float along; }
/// Stack's way.
public const uint Down = 0u, Across = 1u;
/// Stack's across and along: where children sit in the room around them, 0 its start to 1 its end (0.5 in the middle). Across
/// may be Stretch: each child fills the line's width.
public const float Stretch = -1.0;

/// Takes a share of the room its line has left, by weight, however big what is in it is. A root that grows fills the target.
public component Grow { float share; }
/// Sits here from its parent's top left, out of its parent's line.
public component Place { float2 from; }

/// Holds more than it shows: what is in it moves along its Stack's way (Down without one) by the wheel, or by the bar that
/// shows while not all of it fits. Give it a size or let it Grow, for it doesn't grow with what is in it. <to> may be set:
/// Layout keeps it from 0 to <reach>, which it works out.
public component Scroll { float to; float reach; }

/// Not shown, nor anything in it.
public tag Hidden;
/// Feels the pointer: it is the one Pointed names while the pointer is over it, and it is pressed.
public tag Control;
/// Chosen, or on: painted lit.
public tag Picked;
/// Drawn by a look of its own: it has a DrawRect whether or not it has a fill or words.
public tag Drawn;

/// Any widget: it paints its fill and its words.
public prefab Widget { Box; Style; text.Text(size: 14.0); DrawRect; DrawOrder; }
public prefab Column : Widget { Stack(Down); }
public prefab Row : Widget { Stack(Across); }
public prefab Label : Widget { }
/// A column that scrolls.
public prefab List : Column { Scroll; Grow(1.0); }
public prefab Button : Widget { Control; Box(float2(0.0, 24.0), 8.0); Style(ThemeButton, ThemeText, 4.0); text.Text(size: 14.0, align: text.TextCentre); }

/// A press let go on the control it began on: the buttons let go (1 left, 2 right, 4 middle).
public event Pressed { Entity widget; uint buttons; }

/// The control under the pointer, and the one a button went down on until every button is up. A game whose `over` is a
/// widget leaves that pointer to it. `pressed` is this frame's Pressed, if there is one: for a system that runs once and
/// answers any press, where one over the pressed widgets could not set a singleton's field.
public singleton Pointed {
    Entity over;
    Entity held;
    Entity pressed;
    uint buttons;       // those let go in this frame's press
    Entity dragged;     // the Scroll whose bar the pointer holds, and where along the thumb
    float grab;
    uint topmost;       // the highest order of a control the pointer is over; 0 is none
    uint seen;          // the same, of any widget that is drawn
}

/// The widgets on the target, by their order (the first is at 0).
pool Buffer painted[1] { type: Entity, rows: 65536 };
/// How many trees there are, then their roots.
pool Buffer rootCount[1] { type: uint, rows: 1 };
pool Buffer roots[1] { type: Entity, rows: 256 };

/// Pointer and keys have become presses on the widgets, where the last Layout put them.
public void React() { FindTopmost(); TakePointer(); }

/// Every widget has its size, its place and its colours, and what is hidden is off the target.
public void Layout() { text.Layout(); FindRoots(); LayTrees(); }

void FindTopmost(Entity e, in Box b, in DrawRect r, Pointer p, Pointed pointed)
{
    if (b.order == 0u || any(p.at < max(b.at.xy, b.cut.xy)) || any(p.at >= min(b.at.xy + b.at.zw, b.cut.zw))) return;
    if (has<Control>(e)) pointed.topmost = max(pointed.topmost, b.order);
    if (r.rect.z > 0.0) pointed.seen = max(pointed.seen, b.order);
}

void TakePointer(Pointer p, Pointed pointed, Theme theme)
{
    takeTheme(theme);
    Entity over = ENTITY_NONE, held = pointed.held, seen = ENTITY_NONE;
    if (pointed.topmost != 0u) over = painted.slot(0u)[pointed.topmost - 1u];
    if (pointed.seen != 0u) seen = painted.slot(0u)[pointed.seen - 1u];
    pointed.topmost = 0u;
    pointed.seen = 0u;
    if (!has<Box>(over)) over = ENTITY_NONE;
    if (!has<Box>(held)) held = ENTITY_NONE;
    bool holding = held.id != ENTITY_NONE.id;
    if (p.wheel != 0) turnWheel(seen, float(p.wheel));
    if (!holding && (p.pressed & 1u) != 0u && grabBar(seen, p.at, pointed.grab)) pointed.dragged = seen;
    if ((p.held & 1u) == 0u || !has<Scroll>(pointed.dragged)) pointed.dragged = ENTITY_NONE;
    bool dragging = pointed.dragged.id != ENTITY_NONE.id;
    if (dragging) { dragBar(pointed.dragged, p.at, pointed.grab); over = ENTITY_NONE; }
    pointed.pressed = ENTITY_NONE;
    pointed.buttons = 0u;
    if (holding && p.released != 0u && held.id == over.id) {
        pointed.pressed = held;
        pointed.buttons = p.released;
        cmd.Emit(Pressed(held, p.released));
    }
    if (!holding && p.pressed != 0u) held = over;
    if (p.held == 0u) held = ENTITY_NONE;
    pointed.over = over;
    pointed.held = held;
}

/// How far a notch of the wheel goes, how wide a bar is along its widget's far edge, and the shortest its thumb gets, in pixels.
const float WheelStep = 48.0, BarWidth = 10.0, ShortestThumb = 24.0;

/// The innermost Scroll around a widget that has somewhere to go moves.
void turnWheel(Entity e, float notches)
{
    for (; has<Box>(e); e = parentOf(e)) {
        if (!has<Scroll>(e) || get<Scroll>(e).reach <= 0.0) continue;
        Scroll* s = at<Scroll>(e);
        s->to = clamp(s->to - notches * WheelStep, 0.0, s->reach);
        return;
    }
}

/// A scroll bar's thumb from its widget's top left: left, top, width, height; no width while all of it fits.
float4 thumbOf(uint2 thumb) { return float4(thumb.x & 0xFFFFu, thumb.x >> 16, thumb.y & 0xFFFFu, thumb.y >> 16); }

uint wayOf(Entity e) { return has<Stack>(e) ? get<Stack>(e).way : Down; }

/// Whether a point is on a widget's scroll bar, and how far along the thumb it holds it: its middle, when it is off the thumb.
bool grabBar(Entity e, float2 point, inout float grab)
{
    if (!has<Scroll>(e)) return false;
    Box b = get<Box>(e);
    uint way = wayOf(e);
    float4 bar = thumbOf(b.thumb);
    float2 from = turned(way, point - b.at.xy - bar.xy), thumb = turned(way, bar.zw);
    if (thumb.x <= 0.0 || from.y < 0.0) return false;
    grab = from.x >= 0.0 && from.x < thumb.x ? from.x : 0.5 * thumb.x;
    return true;
}

void dragBar(Entity e, float2 point, float grab)
{
    Box b = get<Box>(e);
    uint way = wayOf(e);
    float track = turned(way, b.at.zw).x - 2.0 * b.pad - turned(way, thumbOf(b.thumb).zw).x;
    float start = turned(way, point - b.at.xy).x - b.pad - grab;
    Scroll* s = at<Scroll>(e);
    s->to = track > 0.0 ? saturate(start / track) * s->reach : 0.0;
}

/// A tree's root is a shown widget whose parent is no widget. Every widget is off the target until LayTrees reaches it.
void FindRoots(Entity e, ref Box b, ref DrawRect r)
{
    b.order = 0u;
    r.rect = float4(0.0, 0.0, 0.0, 0.0);
    if (has<Hidden>(e) || has<Box>(parentOf(e))) return;
    uint n;
    InterlockedAdd(rootCount.slot(0u)[0], 1u, n);
    if (n < MostRoots) roots.slot(0u)[n] = e;
}

/// A widget while it is laid out: a row a widget, a level of the trees after another, a parent's children side by side.
struct Laid {
    Entity widget;
    uint first;         // its children's rows
    uint count;
    uint nodes;         // widgets in its tree, itself too
    uint order;
    uint stacked;       // whether it has a Stack
    uint way;
    uint placed;        // whether it has a Place
    uint scrolls;       // whether it has a Scroll
    float to;           // its Scroll's
    float reach;
    float gap;
    float across;
    float along;
    float share;
    float pad;
    float2 wants;       // its size from what is in it
    float2 from;
    float4 at;
    float4 cut;
    uint2 thumb;
};
pool Buffer laid[1] { type: Laid, rows: 65536 };

/// The trees are walked a level at a time by one workgroup, a thread a widget: down to find who is in them, up for what each
/// wants, down again to place, colour and number them.
[Groups(1, 256)]
void LayTrees(uint group, uint thread, Theme theme, Pointed pointed)
{
    groupshared uint starts[64];
    groupshared uint next;

    Laid* rows = laid.slot(0u);
    if (thread == 0u) {
        uint n = min(rootCount.slot(0u)[0], MostRoots);
        rootCount.slot(0u)[0] = 0u;
        // The roots come in any order: by id, so trees over each other keep theirs.
        for (uint i = 0u; i < n; i++) {
            Entity e = roots.slot(0u)[i];
            uint k = i;
            for (; k > 0u && rows[k - 1u].widget.id > e.id; k--) rows[k].widget = rows[k - 1u].widget;
            rows[k].widget = e;
        }
        starts[0] = 0u;
        starts[1] = n;
        next = n;
    }
    AllMemoryBarrierWithGroupSync();

    uint levels = 0u;
    while (levels < Deepest && starts[levels] < starts[levels + 1u]) {
        for (uint i = starts[levels] + thread; i < starts[levels + 1u]; i += 256u) {
            uint children = openWidget(rows[i]), first;
            InterlockedAdd(next, children, first);
            rows[i].first = first;
            rows[i].count = first + children <= MostWidgets ? children : 0u;
            fillRun(rows, i);
        }
        AllMemoryBarrierWithGroupSync();
        if (thread == 0u) starts[levels + 2u] = min(next, MostWidgets);
        AllMemoryBarrierWithGroupSync();
        levels++;
    }

    for (uint level = levels; level > 0u; level--) {
        for (uint i = starts[level - 1u] + thread; i < starts[level]; i += 256u) measure(rows, i);
        AllMemoryBarrierWithGroupSync();
    }

    if (thread == 0u) {
        uint order = 1u;
        for (uint i = 0u; i < starts[1]; i++) {
            rows[i].at = rows[i].share > 0.0 ? float4(0.0, 0.0, screenSize) : float4(rows[i].from, rows[i].wants);
            rows[i].cut = float4(0.0, 0.0, screenSize);
            rows[i].order = order;
            order += rows[i].nodes;
        }
    }
    AllMemoryBarrierWithGroupSync();
    for (uint level = 0u; level < levels; level++) {
        for (uint i = starts[level] + thread; i < starts[level + 1u]; i += 256u) {
            arrange(rows, i);
            settle(rows[i], theme, pointed);
        }
        AllMemoryBarrierWithGroupSync();
    }
}

/// Reads a widget into its row; how many of its children show.
uint openWidget(inout Laid row)
{
    Entity e = row.widget;
    Box b = get<Box>(e);
    row.pad = b.pad;
    row.wants = b.size;
    row.nodes = 1u;
    row.way = Down;
    row.stacked = has<Stack>(e) ? 1u : 0u;
    if (row.stacked != 0u) {
        Stack s = get<Stack>(e);
        row.way = s.way;
        row.gap = s.gap;
        row.across = s.across;
        row.along = s.along;
    }
    row.share = has<Grow>(e) ? get<Grow>(e).share : 0.0;
    row.scrolls = has<Scroll>(e) ? 1u : 0u;
    row.to = row.scrolls != 0u ? get<Scroll>(e).to : 0.0;
    row.placed = has<Place>(e) ? 1u : 0u;
    row.from = float2(0.0, 0.0);
    if (row.placed != 0u) row.from = get<Place>(e).from;
    if (has<text.Text>(e)) {
        text.Text t = get<text.Text>(e);
        if (t.count != 0u) row.wants = max(row.wants, ceil(float2(t.width, text.textHeight(t.size))) + float2(2.0 * b.pad, 0.0));
    }
    uint shown = 0u;
    for (uint i = 0u; i < childCount(e); i++) if (shows(childAt(e, i))) shown++;
    return shown;
}

bool shows(Entity e) { return has<Box>(e) && !has<Hidden>(e); }

void fillRun(Laid* rows, uint i)
{
    Entity e = rows[i].widget;
    uint to = rows[i].first;
    if (rows[i].count == 0u) return;
    for (uint k = 0u; k < childCount(e); k++) {
        Entity child = childAt(e, k);
        if (shows(child)) rows[to++].widget = child;
    }
}

/// A size along and across a line, or a line's as a size: the same swap both ways.
float2 turned(uint way, float2 v) { return way == Across ? v : v.yx; }

/// What a widget wants, from what its children want: along a line their sum, across it the most.
void measure(Laid* rows, uint i)
{
    Laid row = rows[i];
    float2 most = float2(0.0, 0.0), line = float2(0.0, 0.0);
    uint inLine = 0u;
    for (uint k = row.first; k < row.first + row.count; k++) {
        row.nodes += rows[k].nodes;
        if (rows[k].placed != 0u) { most = max(most, rows[k].from + rows[k].wants); continue; }
        if (row.stacked == 0u) { most = max(most, rows[k].wants); continue; }
        float2 child = turned(row.way, rows[k].wants);
        line = float2(line.x + child.x + (inLine++ == 0u ? 0.0 : row.gap), max(line.y, child.y));
    }
    float2 inside = turned(row.way, max(most, turned(row.way, line)) + 2.0 * row.pad);
    if (row.scrolls != 0u) inside = float2(0.0, inside.y + max(BarWidth - row.pad, 0.0));
    if (row.count != 0u) rows[i].wants = max(row.wants, turned(row.way, inside));
    rows[i].nodes = row.nodes;
}

/// Places a widget's children in it, on whole pixels, and numbers them in painting order. What is in a Scroll is as long as it
/// wants, moved back by how far it is scrolled, and cut inside its pad and its bar.
void arrange(Laid* rows, uint i)
{
    Laid row = rows[i];
    float2 room = turned(row.way, max(row.at.zw - 2.0 * row.pad, float2(0.0, 0.0)));
    float used = 0.0, shares = 0.0, longest = 0.0;
    uint inLine = 0u;
    for (uint k = row.first; k < row.first + row.count; k++) {
        float wants = turned(row.way, rows[k].wants).x;
        if (rows[k].placed != 0u) { longest = max(longest, turned(row.way, rows[k].from).x + wants - row.pad); continue; }
        if (row.stacked == 0u) { longest = max(longest, wants); continue; }
        if (inLine++ != 0u) used += row.gap;
        shares += rows[k].share;
        if (rows[k].share <= 0.0) used += wants;
    }
    float left = max(room.x - used, 0.0), place = shares > 0.0 ? 0.0 : left * row.along;

    float2 from = row.at.xy + row.pad;
    float4 cut = float4(max(row.cut.xy, row.at.xy), min(row.cut.zw, row.at.xy + row.at.zw));
    float2 moved = float2(0.0, 0.0);
    rows[i].reach = 0.0;
    rows[i].thumb = uint2(0u, 0u);
    if (row.scrolls != 0u) {
        float reach = max(max(used, longest) - room.x, 0.0), to = round(clamp(row.to, 0.0, reach));
        if (reach > 0.0) {
            room.y = max(room.y - max(BarWidth - row.pad, 0.0), 0.0);
            float thumb = min(max(room.x * room.x / (room.x + reach), ShortestThumb), room.x);
            float edge = turned(row.way, row.at.zw).y - BarWidth + 2.0;
            uint2 start = uint2(max(round(turned(row.way, float2(row.pad + (room.x - thumb) * to / reach, edge))), 0.0));
            uint2 size = uint2(round(turned(row.way, float2(thumb, BarWidth - 4.0))));
            rows[i].thumb = uint2(start.x | start.y << 16, size.x | size.y << 16);
        }
        rows[i].to = clamp(row.to, 0.0, reach);
        rows[i].reach = reach;
        moved = turned(row.way, float2(to, 0.0));
        cut = float4(max(cut.xy, from), min(cut.zw, from + turned(row.way, room)));
        if (row.stacked == 0u) room.x += reach;
    }

    uint order = row.order + 1u;
    for (uint k = row.first; k < row.first + row.count; k++) {
        float4 at;
        if (rows[k].placed != 0u) at = float4(row.at.xy + rows[k].from, rows[k].wants);
        else if (row.stacked == 0u) at = float4(from, turned(row.way, room));
        else {
            float2 child = turned(row.way, rows[k].wants);
            if (rows[k].share > 0.0) child.x = left * rows[k].share / shares;
            float2 start = float2(place, 0.0);
            if (row.across < 0.0) child.y = room.y;
            else start.y = (room.y - child.y) * row.across;
            place += child.x + row.gap;
            float2 near = round(start), far = round(start + child);
            at = float4(from + turned(row.way, near), turned(row.way, far - near));
        }
        at.xy -= moved;
        rows[k].at = at;
        rows[k].cut = cut;
        rows[k].order = order;
        order += rows[k].nodes;
    }
}

/// Writes where a widget is into its components, with its colours: a control's by what the pointer does to it.
void settle(Laid row, Theme theme, Pointed pointed)
{
    Entity e = row.widget;
    Box* box = at<Box>(e);
    box->order = row.order;
    box->at = row.at;
    box->cut = row.cut;
    box->thumb = row.thumb;
    if (row.scrolls != 0u) { at<Scroll>(e)->to = row.to; at<Scroll>(e)->reach = row.reach; }
    if (row.order <= MostWidgets) painted.slot(0u)[row.order - 1u] = e;
    if (has<DrawOrder>(e)) at<DrawOrder>(e)->order = WidgetOrder + row.order;

    bool words = has<text.Text>(e) && at<text.Text>(e)->count != 0u, bar = row.thumb.y != 0u;
    if (has<Style>(e)) {
        Style s = get<Style>(e);
        uint fill = s.fill, ink = s.ink;
        if (has<Control>(e)) {
            bool held = pointed.held.id == e.id, over = pointed.over.id == e.id;
            if (has<Picked>(e)) { fill = over ? ThemePressed : ThemeLit; ink = ThemeTextLit; }
            else if (held && over) fill = ThemePressed;
            else if (over) fill = ThemeHover;
        }
        if (fill < ThemeColours) box->fill = half4(theme.colours[fill]);
        if ((words || bar) && ink < ThemeColours) at<text.Text>(e)->colour = theme.colours[ink];
    }
    if (!has<DrawRect>(e) || !(words || bar || box->fill.a > 0.0 || has<Drawn>(e))) return;
    at<DrawRect>(e)->rect = row.at;
    at<DrawRect>(e)->cut = row.cut;
}

/// How much of a pixel a rounded box covers, from the pixel's place from the box's middle.
float covered(float2 from, float2 size, float round)
{
    round = min(round, 0.5 * min(size.x, size.y));
    float2 out = abs(from) - 0.5 * size + round;
    return saturate(0.5 - (length(max(out, float2(0.0, 0.0))) + min(max(out.x, out.y), 0.0) - round));
}

/// A widget's fill, its corners rounded, with its scroll bar's thumb in a faint ink, and its words on it.
colour WidgetLook(Entity e, in Box b, in Style s, in text.Text t, Widget, !Drawn, Pixel px)
{
    float4 under = float4(b.fill);
    under.a *= covered(px.local, b.at.zw, s.round);
    // Only a pixel along the far edges can be on a bar, so only it reads the thumb.
    bool edge = any(px.local > 0.5 * b.at.zw - BarWidth);
    if (t.count == 0u && !edge) return under;
    float2 from = 0.5 * b.at.zw + px.local;
    float ink = 0.0;
    if (edge) {
        float4 thumb = thumbOf(at<Box>(e)->thumb);
        if (thumb.z > 0.0) ink = 0.4 * covered(from - thumb.xy - 0.5 * thumb.zw, thumb.zw, 8.0);
    }
    float4 lines = float4(b.at.xy + float2(b.pad, 0.0), b.at.zw - float2(2.0 * b.pad, 0.0));
    if (t.count != 0u) ink = max(ink, text.textInk(at<text.Text>(e), lines, b.at.xy + from));
    ink *= t.colour.a;
    float a = ink + under.a * (1.0 - ink);
    return float4((t.colour.rgb * ink + under.rgb * under.a * (1.0 - ink)) / max(a, 1e-4), a);
}
