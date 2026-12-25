module ide.design;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.tree as tree;
using ui.icons as icons;
using ui.theme;
using ide.game_panel as gamePanel;
using ide.headings as headings;
using ide.canvas_view;
using ide.canvas_view as view;

// The UI section: the widgets of the open file's scenes, put together by hand. The panel at the left has what can be added,
// what can be done to the selected widget, and the scenes as a tree; the one at the right its properties (ide.properties); the canvas over the game (ide.canvas_view zooms it) shows every
// container's edge and is where widgets are pressed, dragged into each other, resized and nudged with the arrow keys. What is
// dragged goes to the edges and middles of what is around it, else to the grid; with Alt held, to the pixel. The scenes are edited live: each act goes to the
// host (`ideDesignAsk`), which does it to its scenes, shown here as `ideDesignRows` (the tree), and to the running game,
// which goes on and says where it laid each widget out (`ideDesignWidgets`). The source is written when it is saved.
//
// A widget names its row in the tree. Rows are in pre-order, so what is inside a row is the `size` rows from it.

/// The panel's tree among the world's (ui.tree's TreeView.which).
const uint DesignTree = 6;
public const uint NoRow = 0xFFFFFFFF;

/// A widget of the game: its rect on the game's target, its row, how many rows it is with what is inside, its parent's row
/// (NoRow at a scene's top), and Container… flags.
struct DesignWidget { float4 rect; uint row; uint size; uint parent; uint flags; };
/// It can hold widgets; it lines them up; from left to right; it is placed by a Position.
const uint Container = 1, Stacked = 2, Horizontal = 4, Free = 8;

inbox tree.TreeItem ideDesignRows[256];
/// In draw order, the lowest first.
inbox DesignWidget ideDesignWidgets[256];
/// What the last act came to, or what the compiler says: 64 characters, as many as a Text holds, four a uint, low byte first.
inbox uint4 ideDesignNote[4];
const uint TextOnly = 0xFFFFFFFF;
/// The game on screen is about to start again, as it hasn't what the scenes have; the open file has no scene.
const uint Busy = 1, NoScene = 2;

/// (rows taken + 1, 1 while the section shows, acts so far, 0), then the last 16 acts, two rows each: (number from 1, act, row,
/// the rows' number), (what is added, the parent's row or the sides moved (1 right, 2 bottom, 4 left, 8 top), the row it goes before or NoRow, x and y as asuint),
/// then the characters of the last text set.
outbox uint4 ideDesignAsk[37];

/// The acts, numbered as the host's DesignAct.
const uint Select = 1, Add = 2, Drop = 3, Resize = 4, SelectParent = 5, MoveUp = 6, MoveDown = 7, Copy = 8, Delete = 9, NewScreen = 10,
    AddAt = 11, NudgeTo = 14;
/// A property of the selected widget set (ide.properties): its row | which of its numbers << 16, the number the rows had, and
/// (the value, 1 when the edit is done). For a text the value is what askText sends.
public const uint SetProp = 12, SetText = 13;
/// What is being dragged.
const uint Moving = 1, Sizing = 2, Adding = 3;
/// A dropped or resized widget's edges go to multiples of this, in the game's pixels.
const float Grid = 8;
/// Half a grip's side, in the IDE's pixels.
const float Grip = 5;
/// An edge or a middle this near another's goes to it, in the IDE's pixels.
const float SnapReach = 6;
const float NoGuide = -1e9;
/// The sides each grip moves: the corners, then the edges. The left and the top only move on a widget placed by a Position.
static const uint Grips[8] = { 3, 6, 9, 12, 1, 2, 4, 8 };
/// An edge shorter than this has no grip of its own, in the IDE's pixels.
const float GripRoom = 36;

public singleton DesignPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 6, ui.Stretch); }
/// What can be added, by group, over the scene's tree.
singleton Palette : ui.List { ui.Grow(2.2); ui.Stack(ui.Vertical, 4, ui.Stretch); }
prefab GroupName : ui.Label { ui.Box(float2(0, 22), half2(2, 0)); ui.Style(ThemeNone, ThemeTextDim, 0); }
prefab GroupGrid : ui.Column { ui.Stack(ui.Vertical, 4, ui.Stretch, 0, 2); }
prefab AddButton : ui.Button { Act; ui.ClipText; ui.Box(float2(0, 28), half2(30, 0)); }
/// Over the tree: what can be done to the selected widget. Its title is the name of the button under the pointer.
singleton TreeHead : headings.PanelHead { }
singleton TreeTitle : ui.Label { ui.Grow(1); ui.ClipText; ui.Box(float2(0, 24), 0); ui.Style(ThemeNone, ThemeTextBright, 0); text.Text(size: 13, face: text.SansSemibold); }
prefab ActButton : ui.Button { Act; ui.Box(float2(26, 26)); ui.Style(ThemeClear, ThemeText, 4); }
/// Under the game: what the last act came to, and whether anything is unsaved.
singleton Foot : ui.Row { ui.Hidden; ui.Box(float2(0, 28), 0); ui.Stack(ui.Horizontal, 16, 0.5); }
singleton Note : ui.Label { ui.Grow(1); ui.ClipText; ui.Box(float2(0, 24), 0); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 15); }
/// Where the selected widget, or the one being dragged, is in its container, and its size.
singleton Measure : ui.Label { ui.Box(float2(210, 0), 0); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 14, align: text.TextRight); }
singleton Unsaved : ui.Label { ui.Box(float2(130, 0), 0); ui.Style(ThemeNone, ThemeWarn, 0); text.Text(size: 15, align: text.TextRight); }

/// What a button does (a click on Add puts it into the selected container, a drag where it is dropped on the canvas), and for Add, what it adds (the host's ScenePalette, from 0).
component Act { uint act; uint what; }

singleton Design {
    Entity rows;            // the tree
    uint shows;
    uint taken;             // the last rows' number taken + 1
    uint copy;              // 1 in the frame new rows are copied
    uint acts;              // acts so far
    uint dragging;          // Moving, Sizing, Adding, or 0
    uint moved;             // 1 once the drag has gone far enough to be one
    uint row;               // the dragged widget's row; for Adding, what is added
    uint sides;             // Sizing: 1 the right, 2 the bottom, 4 the left, 8 the top
    float2 guides;          // the lines the ghost was put on: one down at x, one across at y; NoGuide for none
    uint hover;             // the widget a press would select, a place in ideDesignWidgets, or NoRow
    uint reveals;           // the row chosen in the tree + 1, until the canvas shows it
    float4 from;            // the dragged widget's rect when it was pressed
    float2 pressedAt;       // where, on the game's target
    float4 ghost;           // where it goes
    uint target;            // the container under the pointer, a place in ideDesignWidgets, or NoRow
    uint before;            // the row it goes before in there, or NoRow for last
    float4 mark;            // the line shown where it goes in
    uint settling;          // frames the ghost stays after the drop, until the game says where the widget is now
}

/// What can be added, in the order of the host's ScenePalette, and the group each is in.
struct AddRow { uint group; icons.Shape shape; Characters words; };
const uint Widgets = 23, Groups = 4;
static const AddRow Added[23] = {
    { 0, icons.Shape.Column, "Column" }, { 0, icons.Shape.Row, "Row" }, { 0, icons.Shape.Grid, "Grid" }, { 0, icons.Shape.Scroll, "Scroll list" },
    { 0, icons.Shape.Card, "Card" }, { 0, icons.Shape.Spacer, "Spacer" }, { 0, icons.Shape.Divider, "Divider" },
    { 1, icons.Shape.Heading, "Heading" }, { 1, icons.Shape.Letter, "Label" },
    { 2, icons.Shape.Button, "Button" }, { 2, icons.Shape.Button, "Primary" }, { 2, icons.Shape.Checkbox, "Checkbox" }, { 2, icons.Shape.Radio, "Radio" },
    { 2, icons.Shape.Switch, "Switch" }, { 2, icons.Shape.Slider, "Slider" }, { 2, icons.Shape.Field, "Text field" }, { 2, icons.Shape.Number, "Number" },
    { 2, icons.Shape.Dropdown, "Dropdown" }, { 2, icons.Shape.Progress, "Progress" }, { 1, icons.Shape.Star, "Icon" },
    { 3, icons.Shape.Tabs, "Tabs" }, { 3, icons.Shape.Sliders, "Setting" }, { 3, icons.Shape.Dialog, "Dialog" }
};
struct GroupRow { Characters words; };
static const GroupRow GroupNames[4] = { { "Layout" }, { "Text" }, { "Controls" }, { "Ready-made" } };

struct ActRow { uint act; icons.Shape shape; Characters words; };
const uint Acts = 6;
static const ActRow ActButtons[6] = {
    { SelectParent, icons.Shape.ArrowOut, "Select the parent" }, { MoveUp, icons.Shape.ArrowUp, "Move up" }, { MoveDown, icons.Shape.ArrowDown, "Move down" },
    { Copy, icons.Shape.Duplicate, "Duplicate" }, { Delete, icons.Shape.Trash, "Delete" }, { NewScreen, icons.Shape.Plus, "New screen" }
};

void Start() { Build(); }

void Build()
{
    Entity head = cmd.SpawnChild(DesignPanel, headings.PanelHead);
    headings.addTitle(head, "Add");
    cmd.AddChild(DesignPanel, Palette);
    for (uint g = 0; g < Groups; g++) {
        cmd.SpawnChild(Palette, GroupName, text.makeText(GroupNames[g].words, 13));
        Entity grid = cmd.SpawnChild(Palette, GroupGrid);
        for (uint w = 0; w < Widgets; w++) {
            if (Added[w].group != g) continue;
            Entity button = cmd.SpawnChild(grid, AddButton, Act(Add, w), text.makeText(Added[w].words, 14));
            cmd.SpawnChild(button, icons.IconView, icons.Icon(Added[w].shape, 16, ThemeText), ui.Position(float2(8, 0), float2(0, 0.5)));
        }
    }
    cmd.AddChild(DesignPanel, TreeHead);
    cmd.AddChild(TreeHead, TreeTitle);
    for (uint a = 0; a < Acts; a++) {
        Entity button = cmd.SpawnChild(TreeHead, ActButton, Act(ActButtons[a].act, 0));
        cmd.SpawnChild(button, icons.IconView, icons.Icon(ActButtons[a].shape, 16, ThemeText), ui.Position(float2(0, 0), float2(0.5, 0.5)));
    }
    Design.rows = tree.addTree(DesignPanel, DesignTree);
    cmd.AddChild(gamePanel.GameArea, Foot);
    cmd.AddChild(Foot, Note);
    cmd.AddChild(Foot, Unsaved);
    cmd.AddChild(Foot, Measure);
    cmd.AddChild(Foot, ZoomBar);
}

/// Shows or hides the section's canvas over the game.
public void show(bool shows)
{
    Design.shows = shows ? 1 : 0;
    view.show(shows);
    cmd.Set(Foot, ui.Hidden, !shows);
}

/// Copies new rows from the host into the tree. Call it before tree.HandleInput.
public void TakeData()
{
    TakeHeader();
    if (Design.copy != 0) { CopyRows(); CountRows(); }
}

void TakeHeader()
{
    Design.copy = 0;
    if (ideDesignAt.count < 2) return;
    uint4 at = ideDesignAt[0];
    if (at.x + 1 == Design.taken || ideDesignRows.count < at.y) return;
    Design.taken = at.x + 1;
    Design.copy = 1;
}

[Threads(256)]
void CopyRows(uint i) { if (i < ideDesignRows.count) tree.setItem(DesignTree, i, ideDesignRows[i]); }

void CountRows() { tree.itemsChanged(Design.rows, ideDesignAt[0].y); }

/// Turns presses in the panel and on the canvas into acts. Call it after tree.HandleInput.
public void HandleInput() { HearTree(); HearButtons(); view.HandleInput(); Press(); Drag(); Release(); Nudge(); LookAround(); }

public void ask(uint act, uint row, uint a = 0, uint b = NoRow, float2 at = float2(0, 0))
{
    uint n = Design.acts++;
    ideDesignAsk[1 + 2 * (n % 16)] = uint4(n + 1, act, row, Design.taken - 1);
    ideDesignAsk[2 + 2 * (n % 16)] = uint4(a, b, asuint(at.x), asuint(at.y));
}

public void askText(uint row, uint number, uint done, text.Text* t)
{
    for (uint i = 0; i < 4; i++) ideDesignAsk[33 + i] = t.chars[i];
    ask(SetText, NoRow, row, number, float2(0, float(done)));
}

uint selectedRow() { return ideDesignAt.count < 2 ? NoRow : ideDesignAt[1].x; }

void HearTree(tree.TreeChosen c)
{
    if (c.tree != Design.rows || (c.buttons & 1) == 0) return;
    ask(Select, c.item);
    Design.reveals = c.item + 1;
}

/// A click on a button. One that ends a drag to the canvas isn't a click on it.
void HearButtons()
{
    Entity clicked = ui.PointerState.clicked;
    if ((ui.PointerState.buttons & 1) == 0 || !has<Act>(clicked)) return;
    Act act = get<Act>(clicked);
    ask(act.act, selectedRow(), act.what);
}

bool inside(float4 rect, float2 at) { return all(at >= rect.xy) && all(at < rect.xy + rect.zw); }

/// The place of the topmost widget at `at` with all of `flags`, outside the rows `without` … `without + size`; NoRow for none.
uint widgetAt(float2 at, uint flags, uint without, uint size)
{
    uint found = NoRow;
    for (uint i = 0; i < min(ideDesignWidgets.count, 256); i++) {
        DesignWidget w = ideDesignWidgets[i];
        if ((w.flags & flags) == flags && w.row - without >= size && inside(w.rect, at)) found = i;
    }
    return found;
}

uint widgetOf(uint row)
{
    for (uint i = 0; i < min(ideDesignWidgets.count, 256); i++) if (ideDesignWidgets[i].row == row) return i;
    return NoRow;
}

/// Where the grip that moves `sides` is on a rect.
float2 gripPlace(float4 rect, uint sides)
{
    return rect.xy + rect.zw * float2((sides & 1) != 0 ? 1 : (sides & 4) != 0 ? 0 : 0.5, (sides & 2) != 0 ? 1 : (sides & 8) != 0 ? 0 : 0.5);
}

/// Whether a widget so large on the canvas, in the IDE's pixels, has the grip that moves `sides`.
bool hasGrip(uint sides, uint flags, float2 size)
{
    if ((sides & 12) != 0 && ((flags & Free) == 0 || any(size < GripRoom))) return false;
    return (sides & 5) == 0 ? size.x >= GripRoom : (sides & 10) == 0 ? size.y >= GripRoom : true;
}

/// Which sides the grip of `w` at `at` (the IDE's pixels) moves, 0 for no grip.
uint gripAt(DesignWidget w, float2 at)
{
    float2 size = w.rect.zw * canvasView().z;
    for (uint g = 0; g < 8; g++)
        if (hasGrip(Grips[g], w.flags, size) && all(abs(at - onCanvas(gripPlace(w.rect, Grips[g]))) <= Grip + 2)) return Grips[g];
    return 0;
}

/// A press on the canvas selects the topmost widget there and may start a drag of it, or of the selected one's edge. A press
/// on a button that adds may start a drag of what it adds.
void Press()
{
    if (Design.settling != 0) Design.settling = (ideDesignAt[0].w & Busy) != 0 ? max(Design.settling, 30) : Design.settling - 1;
    if (Design.shows == 0 || ideDesignAt.count < 2 || (Pointer.pressed & 1) == 0 || View.panning != 0) return;
    Entity active = ui.PointerState.active;
    float2 at = onGame(Pointer.position);
    if (active != Canvas) {
        if (!has<Act>(active) || get<Act>(active).act != Add) return;
        Design.dragging = Adding;
        Design.row = get<Act>(active).what;
        float2 size = Design.row < 5 ? float2(240, 120) : float2(160, 36);
        Design.from = float4(at - 0.5 * size, size);
    } else {
        uint selected = widgetOf(selectedRow());
        uint sides = selected == NoRow ? 0 : gripAt(ideDesignWidgets[selected], Pointer.position);
        uint hit = sides != 0 ? selected : widgetAt(at, 0, NoRow, 0);
        if (hit == NoRow) { ask(Select, NoRow); return; }
        DesignWidget w = ideDesignWidgets[hit];
        if (sides == 0) ask(Select, w.row);
        Design.dragging = sides != 0 ? Sizing : Moving;
        Design.row = w.row;
        Design.sides = sides;
        Design.from = w.rect;
    }
    Design.moved = 0;
    Design.settling = 0;
    Design.pressedAt = at;
    Design.ghost = Design.from;
    Design.target = NoRow;
    Design.guides = float2(NoGuide, NoGuide);
}

float2 snapped(float2 v) { return round(v / Grid) * Grid; }

/// Brings `by` to the nearest way from a place of `r` to an edge or middle of `other`, each way on its own, if it is nearer than `reach`.
/// `first` to `last` are the places of `r` that count: 0 its left or top, 1 its middle, 2 its right or bottom.
void snapTo(float4 other, float4 r, float2 first, float2 last, inout float2 reach, inout float2 by, inout float2 guides)
{
    for (uint o = 0; o < 3; o++) {
        float2 line = other.xy + 0.5 * float(o) * other.zw;
        for (float p = 0; p < 3; p++) {
            float2 off = line - r.xy - 0.5 * p * r.zw;
            if (p >= first.x && p <= last.x && abs(off.x) < reach.x) { reach.x = abs(off.x); by.x = off.x; guides.x = line.x; }
            if (p >= first.y && p <= last.y && abs(off.y) < reach.y) { reach.y = abs(off.y); by.y = off.y; guides.y = line.y; }
        }
    }
}

/// How far to move the places `first` to `last` of `r`, in the container of row `parent` (NoRow: the screen), to put them on
/// a line of what is around, or else on the grid from `origin`. The rows `own` … `own + size` aren't around. Sets Design.guides.
float2 snapBy(float4 r, float2 origin, uint parent, uint own, uint size, float2 first, float2 last)
{
    float2 place = r.xy + 0.5 * first * r.zw, by = snapped(place - origin) + origin - place, guides = float2(NoGuide, NoGuide);
    Design.guides = guides;
    if (keyHeld(KeyLeftAlt) || keyHeld(KeyRightAlt)) return round(place) - place;
    float near = SnapReach / canvasView().z;
    float2 reach = float2(near, near);
    if (parent == NoRow) snapTo(float4(0, 0, gameSize()), r, first, last, reach, by, guides);
    for (uint i = 0; i < min(ideDesignWidgets.count, 256); i++) {
        DesignWidget w = ideDesignWidgets[i];
        if ((w.parent == parent || w.row == parent) && w.row - own >= size) snapTo(w.rect, r, first, last, reach, by, guides);
    }
    Design.guides = guides;
    return by;
}

/// The dragged edges follow the pointer; the ones across from them stay.
void size(float2 by)
{
    uint sides = Design.sides, own = widgetOf(Design.row);
    bool2 left = bool2((sides & 4) != 0, (sides & 8) != 0), right = bool2((sides & 1) != 0, (sides & 2) != 0);
    float2 low = Design.from.xy, high = low + Design.from.zw;
    low += select(left, by, float2(0, 0));
    high += select(right, by, float2(0, 0));
    float2 edge = select(left, float2(0, 0), float2(2, 2));
    float2 on = snapBy(float4(low, high - low), select(left, high, low), own == NoRow ? NoRow : ideDesignWidgets[own].parent, Design.row, own == NoRow ? 1 : ideDesignWidgets[own].size, edge, edge);
    low = select(left, min(low + on, high - Grid), low);
    high = select(right, max(high + on, low + Grid), high);
    if (!left.x && !right.x) Design.guides.x = NoGuide;
    if (!left.y && !right.y) Design.guides.y = NoGuide;
    Design.ghost = float4(low, round(high - low));
}

/// The ghost follows the pointer, and the container under it opens a place. Escape lets go of it where it was.
void Drag()
{
    if (Design.dragging == 0) return;
    if (keyPressed(KeyEscape)) { Design.dragging = 0; Design.moved = 0; return; }
    float2 at = onGame(Pointer.position), by = at - Design.pressedAt;
    if (ui.PointerState.wasDragged != 0) Design.moved = 1;
    if (Design.moved == 0) return;
    if (Design.dragging == Sizing) { size(by); return; }
    bool adding = Design.dragging == Adding;
    uint own = adding ? NoRow : widgetOf(Design.row), rows = own == NoRow ? 0 : ideDesignWidgets[own].size;
    Design.target = inside(Canvas.Box.rect, Pointer.position) ? widgetAt(at, Container, own == NoRow ? NoRow : Design.row, rows) : NoRow;
    float2 origin = Design.target == NoRow ? float2(0, 0) : ideDesignWidgets[Design.target].rect.xy;
    float4 ghost = float4(Design.from.xy + by, Design.from.zw);
    float2 on = snapBy(ghost, origin, Design.target == NoRow ? NoRow : ideDesignWidgets[Design.target].row, own == NoRow ? NoRow : Design.row, rows, float2(0, 0), float2(2, 2));
    Design.ghost.xy = round(ghost.xy + on);
    findPlace(own, rows, at);
    // In a line it goes where the mark is, not to a line of what is around.
    if (Design.mark.z > 0) Design.guides = float2(NoGuide, NoGuide);
}

/// Where in the target's line the dragged widget goes: before the first child whose middle is past the pointer.
void findPlace(uint own, uint size, float2 at)
{
    Design.before = NoRow;
    Design.mark = float4(0, 0, 0, 0);
    if (Design.target == NoRow) return;
    DesignWidget into = ideDesignWidgets[Design.target];
    bool stays = own != NoRow && ideDesignWidgets[own].parent == into.row && (ideDesignWidgets[own].flags & Free) != 0;
    if ((into.flags & Stacked) == 0 || stays) return;
    bool across = (into.flags & Horizontal) != 0;
    float nearest = 1e9, last = across ? into.rect.x : into.rect.y, edge = last, end = -1e9;
    for (uint i = 0; i < min(ideDesignWidgets.count, 256); i++) {
        DesignWidget w = ideDesignWidgets[i];
        if (w.parent != into.row || (w.flags & Free) != 0 || own != NoRow && w.row == ideDesignWidgets[own].row) continue;
        float low = across ? w.rect.x : w.rect.y, length = across ? w.rect.z : w.rect.w, middle = low + 0.5 * length;
        end = max(end, low + length);
        if (middle > (across ? at.x : at.y) && middle < nearest) { nearest = middle; edge = low; Design.before = w.row; }
    }
    float along = Design.before != NoRow ? edge - 4 : end > -1e8 ? end + 4 : last + 8;
    Design.mark = across ? float4(along - 2, into.rect.y + 4, 4, into.rect.w - 8) : float4(into.rect.x + 4, along - 2, into.rect.z - 8, 4);
}

void Release()
{
    if (Design.dragging == 0 || (Pointer.held & 1) != 0) return;
    uint dragging = Design.dragging, parent = Design.target == NoRow ? NoRow : ideDesignWidgets[Design.target].row;
    Design.dragging = 0;
    if (Design.moved == 0) return;
    float2 origin = Design.target == NoRow ? float2(0, 0) : ideDesignWidgets[Design.target].rect.xy;
    if (dragging == Sizing) ask(Resize, Design.row, Design.sides, NoRow, Design.ghost.zw);
    else if (!inside(Canvas.Box.rect, Pointer.position)) return;
    else if (dragging == Adding) ask(AddAt, parent, Design.row, Design.before, Design.ghost.xy - origin);
    else ask(Drop, Design.row, parent, Design.before, Design.ghost.xy - origin);
    Design.settling = 30;
}

/// The arrow keys move the selected widget a pixel, with Shift a step of the grid, or along its line. Escape selects what it is in.
void Nudge()
{
    if (Design.shows == 0 || Design.dragging != 0 || ui.Focus.widget != Canvas || keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl)) return;
    uint at = widgetOf(selectedRow());
    if (at == NoRow) return;
    DesignWidget w = ideDesignWidgets[at];
    if (keyPressed(KeyEscape) && w.parent != NoRow) { ask(SelectParent, w.row); return; }
    float2 by = float2((keyTyped(KeyRight) ? 1 : 0) - (keyTyped(KeyLeft) ? 1 : 0), (keyTyped(KeyDown) ? 1 : 0) - (keyTyped(KeyUp) ? 1 : 0));
    if (all(by == 0)) return;
    uint around = w.parent == NoRow ? NoRow : widgetOf(w.parent);
    if ((w.flags & Free) == 0) {
        float along = around != NoRow && (ideDesignWidgets[around].flags & Horizontal) != 0 ? by.x : by.y;
        if (along != 0) ask(along < 0 ? MoveUp : MoveDown, w.row);
        return;
    }
    // The game says where it is a few frames later: until then the next step is from the ghost.
    if (Design.settling == 0 || Design.moved == 0 || Design.row != w.row) Design.ghost = w.rect;
    Design.ghost.xy += by * (keyHeld(KeyLeftShift) || keyHeld(KeyRightShift) ? Grid : 1);
    Design.row = w.row;
    Design.moved = 1;
    Design.settling = 30;
    Design.guides = float2(NoGuide, NoGuide);
    ask(NudgeTo, w.row, w.parent, NoRow, Design.ghost.xy - (around == NoRow ? float2(0, 0) : ideDesignWidgets[around].rect.xy));
}

/// What a press would select, where the selected widget is, and the one chosen in the tree brought into sight.
void LookAround()
{
    uint selected = widgetOf(selectedRow());
    View.selected = selected == NoRow ? float4(0, 0, 0, 0) : ideDesignWidgets[selected].rect;
    Design.hover = ui.PointerState.hovered == Canvas && Design.dragging == 0 && View.panning == 0 ? widgetAt(onGame(Pointer.position), 0, NoRow, 0) : NoRow;
    if (Design.reveals == 0 || selected == NoRow || selectedRow() + 1 != Design.reveals) return;
    Design.reveals = 0;
    reveal(View.selected);
}

bool showsGhost() { return Design.moved != 0 && (Design.dragging != 0 || Design.settling != 0); }

/// The canvas covers the game, and the note says what the host sent. Call it before ui.Layout.
public void Update() { view.Update(); UpdateButtons(); UpdateTitle(); UpdateNote(); UpdateMeasure(); UpdateUnsaved(); }

void UpdateMeasure()
{
    text.textClear(Measure.Text);
    uint at = widgetOf(selectedRow());
    bool ghost = showsGhost();
    if (at == NoRow && !ghost) return;
    float4 r = ghost ? Design.ghost : ideDesignWidgets[at].rect;
    uint into = ghost && Design.dragging != Sizing && Design.dragging != 0 ? Design.target
        : at != NoRow && ideDesignWidgets[at].parent != NoRow ? widgetOf(ideDesignWidgets[at].parent) : NoRow;
    if (into != NoRow) r.xy -= ideDesignWidgets[into].rect.xy;
    text.textAdd(Measure.Text, int(round(r.x)));
    text.textAdd(Measure.Text, ", ");
    text.textAdd(Measure.Text, int(round(r.y)));
    text.textAdd(Measure.Text, "   ");
    text.textAdd(Measure.Text, int(round(r.z)));
    text.textAdd(Measure.Text, " × ");
    text.textAdd(Measure.Text, int(round(r.w)));
}

void UpdateTitle()
{
    Entity hovered = ui.PointerState.hovered;
    text.textClear(TreeTitle.Text);
    if (has<ActButton>(hovered))
        for (uint a = 0; a < Acts; a++) if (ActButtons[a].act == get<Act>(hovered).act) { text.textAdd(TreeTitle.Text, ActButtons[a].words); return; }
    text.textAdd(TreeTitle.Text, "Scene");
}

void UpdateNote()
{
    text.textClear(Note.Text);
    if (ideDesignNote.count < 4) return;
    for (uint i = 0; i < 64; i++) {
        uint c = (ideDesignNote[i >> 4][(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        text.textAddChar(Note.Text, c);
    }
}

void UpdateUnsaved()
{
    text.textClear(Unsaved.Text);
    uint edits = ideDesignAt.count < 2 ? 0 : ideDesignAt[1].w;
    if (edits == 0) return;
    if (edits == TextOnly) { text.textAdd(Unsaved.Text, "Unsaved code"); return; }
    text.textAdd(Unsaved.Text, edits);
    text.textAdd(Unsaved.Text, edits == 1 ? " unsaved edit" : " unsaved edits");
}

/// A button that has nothing to act on is dimmed, its icon with it.
void UpdateButtons(Entity e, in Act act, ref ui.Style style)
{
    bool scene = ideDesignAt.count > 1 && (ideDesignAt[0].w & NoScene) == 0, can = act.act == NewScreen || scene && (act.act == Add || selectedRow() != NoRow);
    style.textColour = can ? act.act == Add ? ThemeTextBright : ThemeText : ThemeTextMuted;
    if (childCount(e) != 0) at<icons.Icon>(childAt(e, 0))->colour = can ? ThemeText : ThemeTextMuted;
}

/// Tells the host whether the section shows and which rows were taken. Call it after ui.Layout.
public void Report() { view.Report(); ReportAsks(); }

void ReportAsks() { ideDesignAsk[0] = uint4(Design.taken, Design.shows, Design.acts, 0); }

/// How much of a pixel at `at` (the game's pixels) an edge `width` of the IDE's pixels wide, inside `rect`, covers.
float edgeCoverage(float4 rect, float2 at, float scale, float width)
{
    float2 offset = (at - rect.xy - 0.5 * rect.zw) * scale, size = rect.zw * scale;
    return ui.boxCoverage(offset, size, 0) - ui.boxCoverage(offset, size - 2 * width, 0);
}

float4 blended(float4 under, float3 paint, float cover)
{
    float a = cover + under.a * (1 - cover);
    return a <= 0 ? float4(0, 0, 0, 0) : float4((paint * cover + under.rgb * under.a * (1 - cover)) / a, a);
}

/// Whether the IDE's pixel at `at` is the one a line at `line` goes through, both in the game's pixels.
bool onLine(float at, float line, float scale) { return floor(at * scale) == round(line * scale); }

/// Round the game's screen the page's inset, as a table it lies on. On it every container's edge, light as most games are
/// darker than the IDE, the widget under the pointer, the selected one with its grips, and a drag's ghost, target, place and guides.
colour CanvasLook(in ui.Box b, Canvas, Pixel px)
{
    if (ideDesignAt.count < 3 || (ideDesignAt[0].w & HasGame) == 0) discard;
    float3 seen = canvasView();
    float scale = seen.z;
    float2 at = (px.local + 0.5 * b.rect.zw + b.rect.xy - seen.xy) / scale;
    float4 screen = float4(0, 0, gameSize());
    bool off = !inside(screen, at);
    float3 accent = Theme.colours[ThemeAccent].rgb, good = Theme.colours[ThemeGood].rgb, light = float3(0.75, 0.85, 1);
    float3 quiet = off ? Theme.colours[ThemeTextMuted].rgb : light;
    float4 c = off ? float4(Theme.colours[ThemeInset].rgb, 1) : float4(0, 0, 0, 0);
    if (off) c = blended(c, Theme.colours[ThemeEdge].rgb, 0.5 * edgeCoverage(float4(-1 / scale, -1 / scale, screen.zw + 2 / scale), at, scale, 1));
    else if (scale >= 8) {
        // The game's pixels are far enough apart to see the lines between them.
        float2 between = abs(at - round(at)) * scale;
        c = blended(c, light, 0.12 * saturate(1 - min(between.x, between.y)));
    }
    bool drags = showsGhost();
    uint selected = selectedRow(), chosen = NoRow;
    for (uint i = 0; i < min(ideDesignWidgets.count, 256); i++) {
        DesignWidget w = ideDesignWidgets[i];
        if (w.row == selected) chosen = i;
        if (w.row == selected || !inside(float4(w.rect.xy - 2, w.rect.zw + 4), at)) continue;
        c = blended(c, quiet, ((w.flags & Container) != 0 ? 0.5 : 0.2) * edgeCoverage(w.rect, at, scale, 1));
    }
    if (Design.hover != NoRow && Design.hover != chosen && !drags) c = blended(c, accent, 0.8 * edgeCoverage(ideDesignWidgets[Design.hover].rect, at, scale, 1));
    if (chosen != NoRow) {
        DesignWidget w = ideDesignWidgets[chosen];
        c = blended(c, accent, edgeCoverage(w.rect, at, scale, 2));
        for (uint g = 0; g < 8 && !drags; g++) {
            if (!hasGrip(Grips[g], w.flags, w.rect.zw * scale)) continue;
            float2 from = (at - gripPlace(w.rect, Grips[g])) * scale;
            c = blended(c, accent, ui.boxCoverage(from, 2 * Grip, 2));
            c = blended(c, light, ui.boxCoverage(from, 2 * Grip - 4, 1));
        }
    }
    if (!drags) return c;
    if (Design.target != NoRow && Design.dragging != Sizing && Design.dragging != 0) {
        DesignWidget into = ideDesignWidgets[Design.target];
        if (inside(into.rect, at)) c = blended(c, good, 0.12);
        c = blended(c, good, edgeCoverage(into.rect, at, scale, 2));
        if (Design.mark.z > 0 && inside(Design.mark, at)) c = blended(c, good, 1);
    }
    if (inside(Design.ghost, at)) c = blended(c, accent, 0.18);
    c = blended(c, accent, edgeCoverage(Design.ghost, at, scale, 1));
    if (Design.dragging == 0) return c;
    if (!onLine(at.x, Design.guides.x, scale) && !onLine(at.y, Design.guides.y, scale)) return c;
    return blended(c, off ? good : lerp(good, light, 0.4), 1);
}
