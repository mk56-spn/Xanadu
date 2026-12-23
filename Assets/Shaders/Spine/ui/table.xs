module ui.table;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.theme;

// Virtualised table of typed columns, with optional paging over a larger host list. Only VisRows row widgets exist, each
// holding VisCols cells, between two spacers sized to the rows above and below. Column 0 stays pinned while Shift+wheel
// scrolls the remaining columns horizontally.
//
//     void Start() { Built.tbl = table.addTable(Panel); }
//     // fill table.setColumn / setWord / setLit, then table.setData(Built.tbl, cols, stride, rows, first, total, hex)
//     void Frame() { ui.HandleInput(); table.HandleInput(); table.Update(); ui.Layout(); }

public const uint MaxCols = 64, MaxWords = 65536, MaxLitWords = 2048;
const uint VisRows = 48, VisCols = 12;
const uint NoRow = 0xFFFFFFFF;

/// Column kinds.
public const uint KindUint = 0, KindInt = 1, KindFloat = 2, KindBool = 3, KindEntity = 4;

/// A column descriptor matching the host's TableColumn layout: name (32 chars, four per uint, low byte first), kind, lanes
/// (1–4; entity 1 or 2 with generation), word offset within a row, and width in pixels.
public struct TableColumn {
    uint4 name0;
    uint4 name1;
    uint kind;
    uint lanes;
    uint word;
    float width;
};

/// A table's state, stored on its scrolling List entity.
public component TableView {
    uint cols;
    uint stride = 1;
    uint rowCount;          // rows present in `words`
    uint first;             // global index of row 0 in `words` (for paged tables)
    uint total;             // total rows across the whole list
    float rowHeight = 20;
    float textSize = 12;
    uint hex;               // 1: format uint/int/entity in hexadecimal
    uint top;               // first visible global row
    uint fits;              // rows that fit in the viewport
    uint leftCol;           // columns skipped after pinned column 0
    uint visCols;           // number of columns currently shown (including column 0)
    uint colMap[12];        // column index shown in each visible column slot
    uint selected;          // selected global row, or NoRow
    Entity header;
    Entity before;
    Entity after;
}

component RowSlot { uint slot; uint row; }

/// A row was clicked: the table entity, global row index, and its first entity column's id (0xFFFFFFFF if none).
public event TableSelect { Entity table; uint row; uint entityId; }

pool Buffer columns { type: TableColumn, rows: MaxCols };
pool Buffer words { type: uint, rows: MaxWords };
pool Buffer lit { type: uint, rows: MaxLitWords };

prefab TableBox : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); }
prefab HeaderRow : ui.Row { ui.Box(float2(0, 22), 0); ui.Stack(ui.Horizontal, 8, 0.5); ui.Style(ThemeInset, ThemeTextDim, 0); }
prefab HeaderCell : ui.Label { ui.Hidden; ui.ClipText; ui.Box(float2(64, 18), 0); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 12); }
prefab TableList : ui.List { TableView; ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Box(float2(0, 0), 0); ui.Style(ThemeClear, ThemeText, 0); }
prefab Spacer : ui.Widget { ui.Box(float2(0, 0)); }
prefab RowWidget : ui.Row {
    RowSlot; ui.Hidden; ui.Control; ui.Stack(ui.Horizontal, 8, 0.5); ui.Box(float2(0, 20), 0);
    ui.Style(ThemeNone, ThemeNone, 0);
}
prefab CellLabel : ui.Label {
    ui.Hidden; ui.ClipText; ui.Box(float2(64, 18), 0); ui.Style(ThemeNone, ThemeNone, 0);
    text.Text(size: 12, face: text.Mono);
}

/// Creates a table inside `parent`, returning its TableView list entity.
public Entity addTable(Entity parent, float rowHeight = 20, float textSize = 12)
{
    Entity box = cmd.SpawnChild(parent, TableBox);
    Entity header = cmd.SpawnChild(box, HeaderRow, ui.Box(float2(0, max(rowHeight + 2, 20)), 0));
    for (uint c = 0; c < VisCols; c++) cmd.SpawnChild(header, HeaderCell, text.Text(size: textSize));
    Entity list = cmd.SpawnChild(box, TableList);
    Entity before = cmd.SpawnChild(list, Spacer);
    for (uint r = 0; r < VisRows; r++) {
        Entity row = cmd.SpawnChild(list, RowWidget, RowSlot(slot: r, row: NoRow), ui.Box(float2(0, rowHeight), 0));
        for (uint c = 0; c < VisCols; c++) cmd.SpawnChild(row, CellLabel, text.Text(size: textSize, face: text.Mono));
    }
    Entity after = cmd.SpawnChild(list, Spacer);
    cmd.Add(list, TableView(rowHeight: rowHeight, textSize: textSize, selected: NoRow, header: header, before: before, after: after));
    return list;
}

/// Pool setters for filling the table.
public void setColumn(uint i, TableColumn col) { if (i < MaxCols) columns[i] = col; }
public void setWord(uint i, uint w) { if (i < MaxWords) words[i] = w; }
public void setLit(uint i, uint bits) { if (i < MaxLitWords) lit[i] = bits; }

/// Updates table metadata after writing columns/words/lit.
public void setData(Entity table, uint cols, uint stride, uint rowCount, uint first, uint total, bool hex)
{
    if (!has<TableView>(table)) return;
    TableView* t = at<TableView>(table);
    t->cols = min(cols, MaxCols);
    t->stride = max(stride, 1);
    t->rowCount = rowCount;
    t->first = first;
    t->total = total;
    t->hex = hex ? 1 : 0;
}

/// Reads the column descriptor or a word from the current page.
public TableColumn columnOf(uint i) { return columns[min(i, MaxCols - 1)]; }
public uint wordAt(uint i) { return words[min(i, MaxWords - 1)]; }

/// Current top global row and how many rows fit the viewport.
public uint topRow(Entity table) { return has<TableView>(table) ? get<TableView>(table).top : 0; }
public uint visibleRows(Entity table) { return has<TableView>(table) ? get<TableView>(table).fits : 0; }

/// Scrolls vertically to `row` or horizontally to skip `col` columns after column 0.
public void scrollTo(Entity table, uint row)
{
    if (!has<TableView>(table)) return;
    TableView t = get<TableView>(table);
    uint maxTop = t.total > t.fits ? t.total - t.fits : 0;
    at<ui.Scroll>(table)->offset = float(min(row, maxTop)) * max(t.rowHeight, 1);
}

public void scrollAcross(Entity table, uint col)
{
    if (!has<TableView>(table)) return;
    TableView* t = at<TableView>(table);
    t->leftCol = t->cols > 1 ? min(col, t->cols - 2) : 0;
}

/// Handles row selection clicks and Shift+wheel horizontal scrolling. Call it after ui.HandleInput.
public void HandleInput() { HandleRowClicks(); HandleHorizontalWheel(); }

/// Computes visible columns and spacers, and binds headers and visible rows. Call it before ui.Layout.
public void Update() { ComputeView(); BindHeaders(); BindRows(); }

void HandleRowClicks(Entity e, in RowSlot r, ui.Clicked[] clicks)
{
    if (r.row == NoRow || (clicks[0].buttons & 1) == 0) return;
    Entity list = parentOf(e);
    if (!has<TableView>(list)) return;
    TableView* t = at<TableView>(list);
    t->selected = r.row;
    uint entId = NoRow;
    if (r.row >= t->first && r.row < t->first + t->rowCount) {
        uint local = r.row - t->first;
        for (uint c = 0; c < t->cols; c++) {
            TableColumn col = columns[c];
            if (col.kind == KindEntity) {
                entId = words[min(local * t->stride + col.word, MaxWords - 1)];
                break;
            }
        }
    }
    cmd.Emit(TableSelect(list, r.row, entId));
}

void HandleHorizontalWheel(Entity list, ref TableView t, in ui.Box b)
{
    if (Pointer.wheel == 0 || !(keyHeld(KeyLeftShift) || keyHeld(KeyRightShift))) return;
    float2 p = Pointer.position;
    if (p.x < b.rect.x || p.x > b.rect.x + b.rect.z || p.y < b.rect.y || p.y > b.rect.y + b.rect.w) return;
    int maxLeft = t.cols > 2 ? int(t.cols) - 2 : 0;
    t.leftCol = uint(clamp(int(t.leftCol) - Pointer.wheel, 0, maxLeft));
}

void ComputeView(Entity list, ref TableView t, in ui.Box b, in ui.Scroll s)
{
    float rowH = max(t.rowHeight, 1);
    float height = max(b.rect.w, 0);
    uint fits = min(uint(max(floor(height / rowH), 0)), VisRows);
    uint top = uint(max(floor(s.offset / rowH), 0));
    uint maxTop = t.total > fits ? t.total - fits : 0;
    if (top > maxTop) top = maxTop;
    t.top = top;
    t.fits = fits;

    uint shown = t.total > top ? min(t.total - top, VisRows) : 0;
    at<ui.Box>(t.before)->minSize = float2(0, float(top) * rowH);
    uint below = t.total > top + shown ? t.total - top - shown : 0;
    at<ui.Box>(t.after)->minSize = float2(0, float(below) * rowH);

    // Column 0 stays pinned; columns starting at 1 + leftCol fill the remaining width.
    float room = max(b.rect.z - 8, 1);
    uint vis = 0;
    float used = 0;
    uint cols = min(t.cols, MaxCols);
    if (cols > 0) {
        t.colMap[0] = 0;
        used = max(columns[0].width, 40);
        vis = 1;
        uint maxLeft = cols > 2 ? cols - 2 : 0;
        t.leftCol = min(t.leftCol, maxLeft);
        for (uint c = 1 + t.leftCol; c < cols && vis < VisCols; c++) {
            float w = max(columns[c].width, 40);
            if (vis > 1 && used + 24 > room) break;
            t.colMap[vis++] = c;
            used += w + 8;
        }
    }
    t.visCols = vis;
}

void BindHeaders(in TableView t)
{
    Entity header = t.header;
    for (uint s = 0; s < VisCols; s++) {
        Entity cell = childAt(header, s);
        bool show = s < t.visCols;
        cmd.Set(cell, ui.Hidden, !show);
        if (!show) continue;
        TableColumn col = columns[t.colMap[s]];
        at<ui.Box>(cell)->minSize = float2(max(col.width, 40), max(t.rowHeight - 2, 16));
        text.Text* label = at<text.Text>(cell);
        text.textClear(*label);
        if (s == 0 && t.leftCol > 0) text.textAddChar(*label, '<');
        addPacked(*label, col.name0);
        addPacked(*label, col.name1);
        label->size = t.textSize;
        label->colour = Theme.colours[ThemeTextDim];
    }
}

void BindRows(Entity row, ref RowSlot r)
{
    Entity list = parentOf(row);
    if (!has<TableView>(list)) return;
    TableView t = get<TableView>(list);
    uint global = t.top + r.slot;
    bool shows = r.slot < min(t.fits + 1, VisRows) && global < t.total;
    r.row = shows ? global : NoRow;
    cmd.Set(row, ui.Hidden, !shows);
    if (!shows) return;

    bool inPage = global >= t.first && global < t.first + t.rowCount;
    uint local = inPage ? global - t.first : 0;
    bool isLit = inPage && local < MaxLitWords * 32 && ((lit[local >> 5] >> (local & 31)) & 1) != 0;
    bool isSel = global == t.selected;
    bool hov = ui.PointerState.hovered == row;
    float4 bg = isSel ? Theme.colours[ThemeSelectedRow]
        : hov ? Theme.colours[ThemeHover]
        : isLit ? lerp(Theme.colours[ThemeSurface], Theme.colours[ThemeAccent], 0.16)
        : (global & 1) == 0 ? float4(0) : Theme.colours[ThemeInset];
    at<ui.Box>(row)->background = half4(bg);

    for (uint s = 0; s < VisCols; s++) {
        Entity cell = childAt(row, s);
        bool show = s < t.visCols;
        cmd.Set(cell, ui.Hidden, !show);
        if (!show) continue;
        TableColumn col = columns[t.colMap[s]];
        at<ui.Box>(cell)->minSize = float2(max(col.width, 40), max(t.rowHeight - 2, 16));
        text.Text* label = at<text.Text>(cell);
        text.textClear(*label);
        label->size = t.textSize;
        label->face = text.Mono;
        label->colour = Theme.colours[isSel ? ThemeTextSelected : isLit ? ThemeAccent : ThemeText];
        if (!inPage) continue;
        uint lanes = clamp(col.lanes, 1, 4);
        for (uint l = 0; l < lanes; l++) {
            if (l > 0) text.textAdd(*label, " ");
            uint w = words[min(local * t.stride + col.word + l, MaxWords - 1)];
            formatWord(*label, col.kind, w, t.hex != 0);
        }
    }
}

void formatWord(inout text.Text t, uint kind, uint w, bool hex)
{
    if (kind == KindFloat) text.textAddFixed(t, asfloat(w), 3);
    else if (kind == KindBool) text.textAdd(t, w != 0 ? "true" : "false");
    else if (hex && (kind == KindUint || kind == KindInt || kind == KindEntity)) addHex(t, w);
    else if (kind == KindInt) text.textAdd(t, asint(w));
    else text.textAdd(t, w);
}

void addHex(inout text.Text t, uint v)
{
    text.textAdd(t, "0x");
    bool started = false;
    for (int s = 28; s >= 0; s -= 4) {
        uint d = (v >> uint(s)) & 15;
        if (d == 0 && !started && s != 0) continue;
        started = true;
        text.textAddChar(t, d < 10 ? '0' + d : 'a' + (d - 10));
    }
}

void addPacked(inout text.Text t, uint4 q)
{
    for (uint i = 0; i < 16; i++) {
        uint c = (q[i >> 2] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}
