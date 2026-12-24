module ide.design;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.tree as tree;
using ui.theme;
using ide.game_panel as gamePanel;
using ide.headings as headings;

// The UI section: the widgets of the open file's scenes, put together by hand. The panel at the left has what can be added,
// what can be done to the selected widget, and the scenes as a tree; the canvas over the game shows every container's edge
// and is where widgets are pressed, dragged into each other and resized. The scenes are edited live: each act goes to the
// host (`ideDesignAsk`), which does it to its scenes, shown here as `ideDesignRows` (the tree), and to the running game,
// which goes on and says where it laid each widget out (`ideDesignWidgets`). The source is written when it is saved.
//
// A widget names its row in the tree. Rows are in pre-order, so what is inside a row is the `size` rows from it.

/// The panel's tree among the world's (ui.tree's TreeView.which).
const uint DesignTree = 6;
const uint NoRow = 0xFFFFFFFF;

/// A widget of the game: its rect on the game's target, its row, how many rows it is with what is inside, its parent's row
/// (NoRow at a scene's top), and Container… flags.
struct DesignWidget { float4 rect; uint row; uint size; uint parent; uint flags; };
/// It can hold widgets; it lines them up; from left to right; it is placed by a Position.
const uint Container = 1, Stacked = 2, Horizontal = 4, Free = 8;

inbox tree.TreeItem ideDesignRows[256];
/// In draw order, the lowest first.
inbox DesignWidget ideDesignWidgets[256];
/// (the rows' number, rows, widgets, Busy | NoScene), (the selected row, the target's size, how many edits aren't saved, TextOnly for the code's own).
inbox uint4 ideDesignAt[2];
/// What the last act came to, or what the compiler says: 64 characters, as many as a Text holds, four a uint, low byte first.
inbox uint4 ideDesignNote[4];
const uint TextOnly = 0xFFFFFFFF;
/// The game on screen is about to start again, as it hasn't what the scenes have; the open file has no scene.
const uint Busy = 1, NoScene = 2;

/// (rows taken + 1, 1 while the section shows, acts so far, 0), then the last 16 acts, two rows each: (number from 1, act, row,
/// the rows' number), (what is added, the parent's row or the sides moved, the row it goes before or NoRow, x and y as asuint).
outbox uint4 ideDesignAsk[33];

/// The acts, numbered as the host's DesignAct.
const uint Select = 1, Add = 2, Drop = 3, Resize = 4, SelectParent = 5, MoveUp = 6, MoveDown = 7, Copy = 8, Delete = 9, NewScreen = 10,
    AddAt = 11;
/// What is being dragged.
const uint Moving = 1, Sizing = 2, Adding = 3;
/// A dropped or resized widget's edges go to multiples of this, in the game's pixels.
const float Grid = 8;
/// Half a grip's side, in the IDE's pixels.
const float Grip = 5;

public singleton DesignPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 6, ui.Stretch); }
singleton Canvas : ui.Widget { ui.Hidden; ui.Control; ui.CustomDraw; ui.Position; }
/// Under the game: what the last act came to, and whether anything is unsaved.
singleton Foot : ui.Row { ui.Hidden; ui.Box(float2(0, 28), 0); ui.Stack(ui.Horizontal, 16, ui.Stretch); }
singleton Note : ui.Label { ui.Grow(1); ui.ClipText; ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 15); }
singleton Unsaved : ui.Label { ui.Box(float2(170, 0), 0); ui.Style(ThemeNone, ThemeWarn, 0); text.Text(size: 15, align: text.TextRight); }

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
    uint sides;             // Sizing: 1 the width, 2 the height
    float4 from;            // the dragged widget's rect when it was pressed
    float2 pressedAt;       // where, on the game's target
    float4 ghost;           // where it goes
    uint target;            // the container under the pointer, a place in ideDesignWidgets, or NoRow
    uint before;            // the row it goes before in there, or NoRow for last
    float4 mark;            // the line shown where it goes in
    uint settling;          // frames the ghost stays after the drop, until the game says where the widget is now
}

struct Named { uint act; uint what; Characters words; };
static const Named Buttons[10] = {
    { Add, 0, "Column" }, { Add, 1, "Row" }, { Add, 2, "Button" }, { Add, 3, "Label" },
    { SelectParent, 0, "Parent" }, { MoveUp, 0, "Up" }, { MoveDown, 0, "Down" },
    { Copy, 0, "Duplicate" }, { Delete, 0, "Delete" }, { NewScreen, 0, "New screen" }
};

void Start() { Build(); }

void Build()
{
    Entity head = cmd.SpawnChild(DesignPanel, headings.PanelHead);
    headings.addTitle(head, "Add");
    Entity bar = ENTITY_NONE;
    for (uint b = 0; b < 10; b++) {
        // Two buttons that add on a line, then the three about its place, and the three about the widget itself.
        if (b == 0 || b == 2 || b == 4 || b == 7) bar = cmd.SpawnChild(DesignPanel, ui.Row, ui.Stack(ui.Horizontal, 6, ui.Stretch));
        bool adds = b < 4;
        cmd.SpawnChild(bar, ui.Button, Act(Buttons[b].act, Buttons[b].what), ui.Grow(1), ui.Box(float2(0, adds ? 36 : 26), 2),
            ui.Style(adds ? ThemeButton : ThemeClear, ThemeText, 4), ui.buttonText(Buttons[b].words, adds ? 15 : 13));
    }
    Design.rows = tree.addTree(DesignPanel, DesignTree);
    cmd.AddChild(gamePanel.Viewport, Canvas);
    cmd.AddChild(gamePanel.GameArea, Foot);
    cmd.AddChild(Foot, Note);
    cmd.AddChild(Foot, Unsaved);
}

/// Shows or hides the section's canvas over the game.
public void show(bool shows)
{
    Design.shows = shows ? 1 : 0;
    cmd.Set(Canvas, ui.Hidden, !shows);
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
public void HandleInput() { HearTree(); HearButtons(); Press(); Drag(); Release(); }

void ask(uint act, uint row, uint a = 0, uint b = NoRow, float2 at = float2(0, 0))
{
    uint n = Design.acts++;
    ideDesignAsk[1 + 2 * (n % 16)] = uint4(n + 1, act, row, Design.taken - 1);
    ideDesignAsk[2 + 2 * (n % 16)] = uint4(a, b, asuint(at.x), asuint(at.y));
}

uint selectedRow() { return ideDesignAt.count < 2 ? NoRow : ideDesignAt[1].x; }

void HearTree(tree.TreeChosen c) { if (c.tree == Design.rows && (c.buttons & 1) != 0) ask(Select, c.item); }

/// A click on a button. One that ends a drag to the canvas isn't a click on it.
void HearButtons()
{
    Entity clicked = ui.PointerState.clicked;
    if ((ui.PointerState.buttons & 1) == 0 || !has<Act>(clicked)) return;
    Act act = get<Act>(clicked);
    ask(act.act, selectedRow(), act.what);
}

/// The game's target in the IDE's pixels: its left top, and the pixels a pixel of the game takes.
float3 canvasView()
{
    float4 r = Canvas.Box.rect;
    return float3(r.xy, r.z / max(float(ideDesignAt[1].y), 1));
}

float2 onGame(float2 at) { float3 view = canvasView(); return (at - view.xy) / max(view.z, 1e-4); }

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

/// Which sides of `rect` the grip at `at` (the IDE's pixels) moves: 1 its right, 2 its bottom, 0 for no grip.
uint gripAt(float4 rect, float2 at)
{
    float3 view = canvasView();
    float2 low = view.xy + rect.xy * view.z, high = low + rect.zw * view.z, middle = 0.5 * (low + high);
    if (all(abs(at - high) <= Grip + 2)) return 3;
    if (all(abs(at - float2(high.x, middle.y)) <= Grip + 2)) return 1;
    return all(abs(at - float2(middle.x, high.y)) <= Grip + 2) ? 2 : 0;
}

/// A press on the canvas selects the topmost widget there and may start a drag of it, or of the selected one's edge. A press
/// on a button that adds may start a drag of what it adds.
void Press()
{
    if (Design.settling != 0) Design.settling = (ideDesignAt[0].w & Busy) != 0 ? max(Design.settling, 30) : Design.settling - 1;
    if (Design.shows == 0 || ideDesignAt.count < 2 || (Pointer.pressed & 1) == 0) return;
    Entity active = ui.PointerState.active;
    float2 at = onGame(Pointer.position);
    if (active != Canvas) {
        if (!has<Act>(active) || get<Act>(active).act != Add) return;
        Design.dragging = Adding;
        Design.row = get<Act>(active).what;
        Design.from = float4(at - float2(120, 60), 240, 120);
    } else {
        uint selected = widgetOf(selectedRow());
        uint sides = selected == NoRow ? 0 : gripAt(ideDesignWidgets[selected].rect, Pointer.position);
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
}

float2 snapped(float2 v) { return round(v / Grid) * Grid; }

/// The ghost follows the pointer, and the container under it opens a place.
void Drag()
{
    if (Design.dragging == 0) return;
    float2 at = onGame(Pointer.position), by = at - Design.pressedAt;
    if (ui.PointerState.wasDragged != 0) Design.moved = 1;
    if (Design.moved == 0) return;
    if (Design.dragging == Sizing) {
        float2 size = max(snapped(Design.from.zw + by), Grid);
        if ((Design.sides & 1) != 0) Design.ghost.z = size.x;
        if ((Design.sides & 2) != 0) Design.ghost.w = size.y;
        return;
    }
    bool adding = Design.dragging == Adding;
    uint own = adding ? NoRow : widgetOf(Design.row), size = own == NoRow ? 0 : ideDesignWidgets[own].size;
    Design.target = inside(Canvas.Box.rect, Pointer.position) ? widgetAt(at, Container, own == NoRow ? NoRow : Design.row, size) : NoRow;
    float2 origin = Design.target == NoRow ? float2(0, 0) : ideDesignWidgets[Design.target].rect.xy;
    Design.ghost.xy = origin + snapped(Design.from.xy + by - origin);
    findPlace(own, size, at);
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

/// The canvas covers the game, and the note says what the host sent. Call it before ui.Layout.
public void Update() { FitCanvas(); UpdateButtons(); UpdateNote(); UpdateUnsaved(); }

void FitCanvas() { Canvas.Box.minSize = gamePanel.Viewport.Box.rect.zw; }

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

/// A button that has nothing to act on is dimmed.
void UpdateButtons(in Act act, ref ui.Style style)
{
    bool scene = ideDesignAt.count > 1 && (ideDesignAt[0].w & NoScene) == 0, can = act.act == NewScreen || scene && (act.act == Add || selectedRow() != NoRow);
    style.textColour = can ? act.act == Add ? ThemeTextBright : ThemeText : ThemeTextMuted;
}

/// Tells the host whether the section shows and which rows were taken. Call it after ui.Layout.
public void Report() { ideDesignAsk[0] = uint4(Design.taken, Design.shows, Design.acts, 0); }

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

/// Every container's edge, light as most games are darker than the IDE, the selected widget's with its grips, and a drag's ghost, target and place.
colour CanvasLook(in ui.Box b, Canvas, Pixel px)
{
    if (ideDesignAt.count < 2) discard;
    float scale = b.rect.z / max(float(ideDesignAt[1].y), 1);
    float2 at = (px.local + 0.5 * b.rect.zw) / scale;
    float3 accent = Theme.colours[ThemeAccent].rgb, quiet = float3(0.75, 0.85, 1), good = Theme.colours[ThemeGood].rgb;
    float4 c = float4(0, 0, 0, 0);
    bool drags = Design.moved != 0 && (Design.dragging != 0 || Design.settling != 0);
    uint selected = selectedRow();
    for (uint i = 0; i < min(ideDesignWidgets.count, 256); i++) {
        DesignWidget w = ideDesignWidgets[i];
        if (w.row == selected || !inside(float4(w.rect.xy - 2, w.rect.zw + 4), at)) continue;
        c = blended(c, quiet, ((w.flags & Container) != 0 ? 0.5 : 0.2) * edgeCoverage(w.rect, at, scale, 1));
    }
    for (uint k = 0; k < min(ideDesignWidgets.count, 256); k++) {
        DesignWidget w = ideDesignWidgets[k];
        if (w.row != selected) continue;
        c = blended(c, accent, edgeCoverage(w.rect, at, scale, 2));
        float2 high = w.rect.xy + w.rect.zw, middle = w.rect.xy + 0.5 * w.rect.zw;
        float2 grips[3] = { high, float2(high.x, middle.y), float2(middle.x, high.y) };
        for (uint g = 0; g < 3 && !drags; g++) {
            c = blended(c, accent, ui.boxCoverage((at - grips[g]) * scale, 2 * Grip, 2));
            c = blended(c, quiet, ui.boxCoverage((at - grips[g]) * scale, 2 * Grip - 4, 1));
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
    return blended(c, accent, edgeCoverage(Design.ghost, at, scale, 1));
}
