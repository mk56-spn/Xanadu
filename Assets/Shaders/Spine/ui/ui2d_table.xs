module ui.ui2d_table;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.text;

// Sortable, virtualised table of typed columns on ui2d. The app places a node wearing `TableRoot` (laid out like any
// other: a vertical container that stretches its children across), describes its columns in the `tableColumns` pool
// (each a name, a kind, how many lanes, the word of the row it starts at, a width), fills `tableWords` with its rows
// (TableRoot.stride words a row, row-major) and sets TableRoot.cols, stride and rowCount, bumping revision whenever
// any of it changes. Column kinds: uint, int, float, bool (each 1–4 lanes: a vector shows its lanes apart) and entity
// (its id; with 2 lanes its generation next). Rows can be lit (changed since last time, say): bit r of `tableLit` lights row r.
//
// Only TableVisRows row entities exist, of TableVisCols cells each: scrolling either way rebinds them to the window, so
// 100 000 rows of 64 columns cost no more than the visible ones. Sorting is a four-round 8-bit stable radix sort over (key, row index) pairs,
// on the GPU (multi-workgroup histogram, scan and scatter passes per round), keyed on a column's first lane; windowing
// and cell writing are GPU systems too, all gated on GPU state flags, so an unchanged table runs only its visible rows.
// A paged table (TableRoot.total > 0) holds a window of a longer list: its rowCount rows are rows `first`.. of `total`;
// the scroll runs over all of them, rows outside the window show blank, and it doesn't sort. The app reads where the
// table is (ui2dTableTop, ui2dTableFits) to send the window that holds them, and moves it (ui2dTableScrollTo).
//
// Header cells click to sort their column (ascending, then descending; TableRoot.sortCol TableNoSort keeps the rows'
// order); their right-edge handles drag to resize the column; rows click-select, shift-click selects a range and
// ctrl-click toggles one, raising TableSelect (its item: the row's first entity column). The wheel over the table
// scrolls it by rows, with Shift by columns while they don't all fit: the first column stays, the ones after it go past
// (a < on the first's name says some have). TableHex shows uint, int and entity cells in hexadecimal. Cells are mono (aligned columns), the
// header sans. One table a world.

public const uint TableMaxRows = 131072u;
public const uint TableMaxCols = 64u;
public const uint TableMaxWords = 1048576u;
const uint TableVisRows = 48u;
const uint TableVisCols = 12u;
const uint TableCells = 576u;                 // TableVisRows * TableVisCols
const uint TableNone = 0xFFFFFFFFu;
const float TableColPad = 8.0;

/// What a column holds.
public const uint TableUint = 0u, TableInt = 1u, TableFloat = 2u, TableBool = 3u, TableEntity = 4u;
/// TableRoot.sortCol keeping the rows' own order.
public const uint TableNoSort = 0xFFFFFFFFu;
/// TableRoot.flags: integers in hexadecimal.
public const uint TableHex = 1u;

// ui2d_table_state.state[] slots
const uint TableStSorting = 0u;
const uint TableStRows = 1u;
const uint TableStSortCol = 3u;
const uint TableStSortAsc = 4u;
const uint TableStBind = 5u;
const uint TableStBuilt = 6u;
const uint TableStHeaderDirty = 7u;
const uint TableStHovered = 10u;
const uint TableStSorted = 11u;     // 1 when the window reads through the sort
// uiTableView rows: the row at the top, how many fit, a ui2dTableScrollTo row + 1, the columns gone past after the first,
// the width the columns have (a float's bits)
const uint TableViewTop = 0u, TableViewFits = 1u, TableViewSeek = 2u, TableViewLeft = 3u, TableViewRoom = 4u;
/// The least of a column worth showing at the table's right edge.
const float TableSliver = 24.0;

/// A column: its name (32 characters, four a uint, low byte first, to the first 0), its kind (Table*), its lanes (1–4;
/// an entity's 1, or 2 with its generation), the word of the row its first lane is at, and its width in pixels.
public struct TableColumn {
    uint4 name0;
    uint4 name1;
    uint kind;
    uint lanes;
    uint word;
    float width;
};

/// The table: how many columns, words a row and rows it holds; for a paged one the window's first row and the rows in
/// all; row height, the cells' em, the sort, a revision the app bumps when anything changes, TableHex…, draw order.
public component TableRoot {
    uint cols = 0u;
    uint stride = 0u;
    uint rowCount = 0u;
    uint first = 0u;
    uint total = 0u;
    float rowHeight = 22.0;
    float em = 13.0;
    uint sortCol = 0xFFFFFFFFu;
    uint sortAsc = 1u;
    uint revision = 0u;
    uint flags = 0u;
    uint order = 10u;
}

public pool Buffer tableColumns[1] { type: TableColumn, rows: TableMaxCols };
public pool Buffer tableWords[1] { type: uint, rows: TableMaxWords };
public pool Buffer tableLit[1] { type: uint, rows: 4096 };   // TableMaxRows / 32

/// A visible row slot's current binding: its place among the rows (sorted), its row in tableWords, its entity.
component TableCellRow {
    uint slot;
    uint sorted;
    uint src;
    Entity item;
}
/// A header cell: the column it sorts.
component TableHeader { uint col; }
/// A column's right-edge drag handle.
component TableResize { uint col; }
/// Links a table UI node to its TableRoot entity.
link component TableOwner { Entity target; }

/// A selection changed: the clicked row (row) and its first entity column's entity (item), its sorted index, the kind
/// of click (1 plain, 2 shift range, 3 ctrl toggle) and how many rows are selected now.
public event TableSelect {
    Entity table;
    Entity row;
    Entity item;
    uint index;
    uint kind;
    uint count;
}

// ── The table's GPU state ───────────────────────────────────────────────────
system ui2d_table_state once
{
    list Entity tableE[1];
    list uint state[16];                  // TableSt*
    list uint seen[10];                   // last revision, rowCount, cols, sortCol, sortAsc, total, top, fits, left, room
    list Entity rows[TableVisRows];
    list Entity cells[TableCells];
    list Entity headers[TableVisCols];
    list Entity headerLabels[TableVisCols];
    list Entity separators[TableVisCols];
    list Entity headerRow[1];
    list uint2 sortA[TableMaxRows];       // (key, row index) pairs through the radix sort
    list uint2 sortB[TableMaxRows];
    list uint counts[TableMaxRows];       // 256 * blocks of 256 for the radix sort
}

// Selection state, in pools so the public helpers (plain functions) can read and request it like the pointer does:
// sel[0] runCount, 1 anchor, 2 pending kind, 3 pending sorted index, 4 pending, 5 selected count; pending ids: table,
// row (0xFFFFFFFF for none), item (0xFFFFFFFF for none).
pool Buffer uiTableSel[1] { type: uint, rows: 8 };
pool Buffer uiTableSelRuns[1] { type: uint2, rows: 64 };
pool Buffer uiTablePending[1] { type: uint, rows: 4 };
pool Buffer uiTableView[1] { type: uint, rows: 5 };

/// Requests a selection like a row click at sorted index `index`: `kind` is 1 plain, 2 shift range from the anchor,
/// 3 ctrl toggle. The selection itself is applied on the next update and raises TableSelect.
public void ui2dTableSelect(Entity table, uint index, uint kind)
{
    uiTableSel[2] = kind;
    uiTableSel[3] = index;
    uiTableSel[4] = 1u;
    uiTablePending[0] = table.id;
    uiTablePending[1] = TableNone;
    uiTablePending[2] = TableNone;
}

/// How many rows are selected now.
public uint ui2dTableSelected() { return uiTableSel[5]; }
/// The row at the top of the table, and how many rows fit it.
public uint ui2dTableTop() { return uiTableView[TableViewTop]; }
public uint ui2dTableFits() { return uiTableView[TableViewFits]; }
/// Scrolls the table to put row `row` at the top (kept in reach) on the next update.
public void ui2dTableScrollTo(uint row) { uiTableView[TableViewSeek] = row + 1u; }
/// Scrolls the table sideways past `columns` of the columns after the first (kept in reach) on the next update.
public void ui2dTableScrollAcross(uint columns) { uiTableView[TableViewLeft] = columns; }

// ── Small helpers ───────────────────────────────────────────────────────────
Entity tableNoEntity() { Entity n = { TableNone, 0u }; return n; }
/// The width column `col` of `cols` shows at: 0 when gone past or beyond the table's edge, cut short at the edge.
float tableShownWidth(uint col, uint cols)
{
    uint left = uiTableView[TableViewLeft];
    if (col >= cols || (col != 0u && col <= left)) return 0.0;
    float room = asfloat(uiTableView[TableViewRoom]);
    for (uint c = 0u; c < col; c++) if (c == 0u || c > left) room -= tableColumns[c].width;
    float w = min(tableColumns[col].width, room);
    return w >= TableSliver ? w : 0.0;
}
/// The column in a row's cell `slot`: the first stays in the first, the rest follow from past those gone by.
uint tableColAt(uint slot) { return slot == 0u ? 0u : slot + uiTableView[TableViewLeft]; }
float tableWidthsSum(uint cols)
{
    float w = 0.0;
    for (uint s = 0u; s < TableVisCols; s++) w += tableShownWidth(tableColAt(s), cols);
    return w;
}
/// The most columns worth going past: the fewest that let the last one fit in `room` and in the cells a row has, never
/// the last itself.
uint tableMostLeft(uint cols, float room)
{
    uint n = min(cols, TableMaxCols);
    if (n < 3u) return 0u;
    float w = tableColumns[0].width + tableColumns[n - 1u].width;
    uint left = n - 2u;
    while (left > 0u && n - left < TableVisCols && w + tableColumns[left].width <= room) { w += tableColumns[left].width; left--; }
    return left;
}
uint tableFloatKey(float v)
{
    uint u = asuint(v);
    return (u & 0x80000000u) != 0u ? ~u : (u | 0x80000000u);
}
uint tableSortKey(uint src, uint stride, uint col, uint asc)
{
    TableColumn c = tableColumns[min(col, TableMaxCols - 1u)];
    uint v = tableWords[min(src * stride + c.word, TableMaxWords - 1u)];
    uint k = v;
    if (c.kind == TableInt) k = v ^ 0x80000000u;
    else if (c.kind == TableFloat) k = tableFloatKey(asfloat(v));
    return asc != 0u ? k : ~k;
}
uint tableDigit(uint key, uint round) { return (key >> (round * 8u)) & 0xFFu; }
bool tableIsLit(uint src) { return ((tableLit[min(src >> 5u, 4095u)] >> (src & 31u)) & 1u) != 0u; }

/// A float in at most `room` characters: fixed with up to three decimals, scientific past that.
void tableFloat(inout TextLine t, float v)
{
    if (isnan(v)) { textPut(t, 110u); textPut(t, 97u); textPut(t, 110u); return; }
    if (isinf(v)) { if (v < 0.0) textPut(t, 45u); textPut(t, 105u); textPut(t, 110u); textPut(t, 102u); return; }
    float a = abs(v);
    if (a >= 1000000.0 || (a > 0.0 && a < 0.001)) {
        int e = int(floor(log10(a)));
        float m = v / pow(10.0, float(e));
        if (abs(m) >= 9.9995) { m /= 10.0; e += 1; }
        textFixed(t, m, 3u);
        textPut(t, 101u);
        if (e < 0) textPut(t, 45u);
        textUint(t, uint(abs(e)));
        return;
    }
    textFixed(t, v, a >= 10000.0 ? 1u : 3u);
}

/// One lane's value.
void tableLane(inout TextLine t, uint kind, uint v, bool hex)
{
    if (kind == TableBool) { if (v != 0u) { textPut(t, 116u); textPut(t, 114u); textPut(t, 117u); textPut(t, 101u); } else { textPut(t, 102u); textPut(t, 97u); textPut(t, 108u); textPut(t, 115u); textPut(t, 101u); } return; }
    if (kind == TableFloat) { tableFloat(t, asfloat(v)); return; }
    if (hex) { textPut(t, 48u); textPut(t, 120u); textHex(t, v, 8u); return; }
    if (kind == TableInt && (v & 0x80000000u) != 0u) { textPut(t, 45u); textUint(t, ~v + 1u); return; }
    textUint(t, v);
}

/// A cell: its column's lanes of row `src`, cut to what fits `width` (a ~ where it was cut).
void tableCell(inout TextLine t, TableColumn c, uint src, uint stride, bool hex, float width)
{
    uint at = src * stride + c.word;
    if (c.kind == TableEntity) {
        uint id = tableWords[min(at, TableMaxWords - 1u)];
        if (id == TableNone) { textPut(t, 110u); textPut(t, 111u); textPut(t, 110u); textPut(t, 101u); }
        else { textPut(t, 35u); if (hex) textHex(t, id, 8u); else textUint(t, id); }
    } else {
        uint lanes = clamp(c.lanes, 1u, 4u);
        for (uint k = 0u; k < lanes; k++) {
            if (k > 0u) { textPut(t, 44u); textPut(t, 32u); }
            tableLane(t, c.kind, tableWords[min(at + k, TableMaxWords - 1u)], hex);
        }
    }
    uint room = uint(max(width - 2.0 * TableColPad, 0.0) / max(textWidth(1u, t.size), 1.0));
    if (t.count > room && room > 0u) {
        t.count = room - 1u;
        uint i = t.count;
        t.chars[i >> 4u][(i >> 2u) & 3u] &= ~(0xFFFFFFFFu << ((i & 3u) * 8u));
        for (uint j = (i >> 2u) + 1u; j < 32u; j++) t.chars[j >> 2u][j & 3u] = 0u;
        textPut(t, 126u);
    }
}

/// A column's name, its first `most` characters.
void tableName(inout TextLine t, TableColumn c, uint most)
{
    for (uint i = 0u; i < most; i++) {
        uint4 w = i < 16u ? c.name0 : c.name1;
        uint ch = (w[(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu;
        if (ch == 0u) return;
        textPut(t, ch);
    }
}

// ── Building ────────────────────────────────────────────────────────────────
// Once, for the table's node: the header (each column's cell, its name and its drag handle) and the row slots.
system ui2d_table_build
    each entity e (in TableRoot t)
{
    if (ui2d_table_state.state[TableStBuilt] != 0u) return;
    ui2d_table_state.state[TableStBuilt] = 1u;
    ui2d_table_state.state[TableStHeaderDirty] = 1u;
    ui2d_table_state.state[TableStBind] = 1u;
    ui2d_table_state.tableE[0] = e;
    ui2d_table_state.seen[0] = TableNone;
    uint rank = get<UiNode>(e).paintRank;
    uint order = t.order;

    let hrow = spawn;
    add child hrow to e;
    add UiNode(box: uiCentred(float2(16.0, t.rowHeight + 4.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: rank + 1u, flags: UiFlagClips) to hrow;
    add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to hrow;
    ui2d_table_state.headerRow[0] = hrow;

    for (uint col = 0u; col < TableVisCols; col++) {
        let cell = spawn;
        add child cell to hrow;
        add UiNode(box: uiCentred(float2(80.0, t.rowHeight + 4.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: rank + 2u, flags: UiFlagTakesInput | UiFlagHidden) to cell;
        add UiFill(colour: uiColour(UiThemeButton), radius: 0.0) to cell;
        add UiTakesInput to cell;
        add DrawOrder(order + 1u) to cell;
        add TableHeader(col: col) to cell;
        add TableOwner(target: e) to cell;
        ui2d_table_state.headers[col] = cell;

        let label = spawn;
        add child label to cell;
        add UiNode(box: uiCentred(float2(64.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to label;
        add UiAnchor(point: float2(0.0, 0.5), pivot: float2(0.0, 0.5), inset: float2(TableColPad, 0.0), flags: 1u, pad: 0.0) to label;
        add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeText)) to label;
        add DrawOrder(order + 3u) to label;
        ui2d_table_state.headerLabels[col] = label;

        let sep = spawn;
        add child sep to cell;
        add UiNode(box: uiCentred(float2(5.0, t.rowHeight + 4.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: rank + 3u, flags: UiFlagTakesInput) to sep;
        add UiAnchor(point: float2(1.0, 0.5), pivot: float2(1.0, 0.5), inset: float2(0.0, 0.0), flags: 1u, pad: 0.0) to sep;
        add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to sep;
        add UiTakesInput to sep;
        add DrawOrder(order + 2u) to sep;
        add TableResize(col: col) to sep;
        add TableOwner(target: e) to sep;
        ui2d_table_state.separators[col] = sep;
    }

    for (uint r = 0u; r < TableVisRows; r++) {
        let row = spawn;
        add child row to e;
        add UiNode(box: uiCentred(float2(16.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: rank + 4u, flags: UiFlagTakesInput | UiFlagHidden) to row;
        // Cells start where their column's name does.
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
            padding: TableColPad, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to row;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to row;
        add UiTakesInput to row;
        add DrawOrder(order + 1u) to row;
        add TableCellRow(slot: r, sorted: TableNone, src: 0u, item: tableNoEntity()) to row;
        add TableOwner(target: e) to row;
        ui2d_table_state.rows[r] = row;
        for (uint col = 0u; col < TableVisCols; col++) {
            let cell = spawn;
            add child cell to row;
            add UiNode(box: uiCentred(float2(80.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 0u, flags: UiFlagHidden) to cell;
            add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeText), mono: 1u) to cell;
            add DrawOrder(order + 3u) to cell;
            ui2d_table_state.cells[r * TableVisCols + col] = cell;
        }
    }
}

// ── Pointer, wheel and configuration ────────────────────────────────────────
// Whether the pointer is over the table this frame (its node, a row or a header cell: they take input).
system ui2d_table_hover
    after ui2d_widget_win
    each entity e (in UiNode n) with UiHovered
{
    if (has<TableRoot>(e) || has<TableCellRow>(e) || has<TableHeader>(e)) ui2d_table_state.state[TableStHovered] = 1u;
}

// How many rows fit, the wheel and a seek kept in reach, and whether the rows must be sorted or bound again.
public system ui2d_table_config
    after input_ingest, ui2d_table_hover
    once
{
    bool hovered = ui2d_table_state.state[TableStHovered] != 0u;
    ui2d_table_state.state[TableStHovered] = 0u;
    if (ui2d_table_state.state[TableStBuilt] == 0u) return;
    Entity te = ui2d_table_state.tableE[0];
    if (!has<TableRoot>(te) || !has<UiLaid>(te)) return;
    TableRoot t = get<TableRoot>(te);
    UiLaid l = get<UiLaid>(te);
    float rowH = max(t.rowHeight, 1.0);
    float room = (l.box.w - l.box.y) - (t.rowHeight + 4.0);
    uint fits = min(uint(max(room, 0.0) / rowH), TableVisRows);
    uiTableView[TableViewFits] = fits;

    uint rows = t.total > 0u ? t.total : min(t.rowCount, TableMaxRows);
    uint maxTop = rows > fits ? rows - fits : 0u;
    int top = int(uiTableView[TableViewTop]);
    int left = int(uiTableView[TableViewLeft]);
    uint input = input_ingest.state[0];
    if (hovered && input != 0u && has<Pointer>(input - 1u)) {
        Pointer p = get<Pointer>(input - 1u);
        bool sideways = false;
        if (has<KeyBits>(input - 1u)) {
            KeyBits k = get<KeyBits>(input - 1u);
            sideways = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift);
        }
        if (sideways) left -= p.wheel;
        else top -= p.wheel * 3;
    }
    float across = max((l.box.z - l.box.x) - 2.0 * TableColPad, 0.0);
    uiTableView[TableViewRoom] = asuint(across);
    uint mostLeft = tableMostLeft(t.cols, across);
    uint leftNow = uint(clamp(left, 0, int(mostLeft)));
    uiTableView[TableViewLeft] = leftNow;
    uint seek = uiTableView[TableViewSeek];
    if (seek != 0u) { top = int(seek - 1u); uiTableView[TableViewSeek] = 0u; }
    uint topNow = uint(clamp(top, 0, int(maxTop)));
    uiTableView[TableViewTop] = topNow;

    bool sorts = t.total == 0u && t.sortCol != TableNoSort && t.sortCol < t.cols;
    bool sortChanged = ui2d_table_state.seen[0] != t.revision || ui2d_table_state.seen[1] != t.rowCount
        || ui2d_table_state.seen[2] != t.cols || ui2d_table_state.seen[3] != t.sortCol || ui2d_table_state.seen[4] != t.sortAsc
        || ui2d_table_state.seen[5] != t.total;
    bool windowChanged = ui2d_table_state.seen[6] != topNow || ui2d_table_state.seen[7] != fits;
    if (sortChanged) {
        ui2d_table_state.seen[0] = t.revision;
        ui2d_table_state.seen[1] = t.rowCount;
        ui2d_table_state.seen[2] = t.cols;
        ui2d_table_state.seen[3] = t.sortCol;
        ui2d_table_state.seen[4] = t.sortAsc;
        ui2d_table_state.seen[5] = t.total;
        uint held = min(t.rowCount, TableMaxRows);
        ui2d_table_state.state[TableStRows] = held;
        ui2d_table_state.state[TableStSortCol] = t.sortCol;
        ui2d_table_state.state[TableStSortAsc] = t.sortAsc;
        ui2d_table_state.state[TableStSorted] = sorts ? 1u : 0u;
        ui2d_table_state.state[TableStSorting] = sorts && held > 0u ? 1u : 0u;
        ui2d_table_state.state[TableStBind] = 1u;
        ui2d_table_state.state[TableStHeaderDirty] = 1u;
    }
    if (ui2d_table_state.seen[8] != leftNow || ui2d_table_state.seen[9] != asuint(across)) {
        ui2d_table_state.seen[8] = leftNow;
        ui2d_table_state.seen[9] = asuint(across);
        ui2d_table_state.state[TableStBind] = 1u;
        ui2d_table_state.state[TableStHeaderDirty] = 1u;
    }
    if (windowChanged) {
        ui2d_table_state.seen[6] = topNow;
        ui2d_table_state.seen[7] = fits;
        ui2d_table_state.state[TableStBind] = 1u;
    }
}

// ── Sorting on the GPU ──────────────────────────────────────────────────────
// The rows' (key, index) pairs, only when the revision, row count, columns or column/direction changed.
system ui2d_table_init
    after ui2d_table_config
    when ui2d_table_state.state[TableStSorting] != 0u
    each i < ui2d_table_state.state[TableStRows]
{
    Entity te = ui2d_table_state.tableE[0];
    uint stride = get<TableRoot>(te).stride;
    ui2d_table_state.sortA[i] = uint2(tableSortKey(i, stride, ui2d_table_state.state[TableStSortCol], ui2d_table_state.state[TableStSortAsc]), i);
}

// Four 8-bit radix rounds, each a multi-workgroup histogram over blocks of 256 rows (counts stored block-major:
// counts[block * 256 + digit]), a one-group exclusive scan per digit down the blocks, and a stable multi-workgroup
// scatter ranked within each wave first. Even rounds sort the (key, row index) pairs from sortA into sortB and odd
// rounds sort back, so the sorted rows end in sortA.
system ui2d_table_radix_hist0
    after ui2d_table_init
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint bins0[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    bins0[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = tableDigit(ui2d_table_state.sortA[idx].x, 0u);
        uint prev;
        InterlockedAdd(bins0[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    ui2d_table_state.counts[block * 256u + lane] = bins0[lane];
}

system ui2d_table_radix_scan0
    after ui2d_table_radix_hist0
    when ui2d_table_state.state[TableStSorting] != 0u
    groups 1 of 256
{
    groupshared uint sums0[256];
    uint d = _gid.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += ui2d_table_state.counts[b * 256u + d];
    sums0[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? sums0[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        sums0[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = sums0[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = ui2d_table_state.counts[b * 256u + d];
        ui2d_table_state.counts[b * 256u + d] = base;
        base += c;
    }
}

system ui2d_table_radix_scatter0
    after ui2d_table_radix_scan0
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint digits0[256];
    groupshared uint warpBins0[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    uint2 pair = inside ? ui2d_table_state.sortA[idx] : uint2(0u, 0u);
    uint d = inside ? tableDigit(pair.x, 0u) : 256u;
    digits0[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) warpBins0[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(warpBins0[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (digits0[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += warpBins0[w * 256u + d];
    uint to = ui2d_table_state.counts[block * 256u + d] + rank;
    ui2d_table_state.sortB[to] = pair;
}

system ui2d_table_radix_hist1
    after ui2d_table_radix_scatter0
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint bins1[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    bins1[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = tableDigit(ui2d_table_state.sortB[idx].x, 1u);
        uint prev;
        InterlockedAdd(bins1[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    ui2d_table_state.counts[block * 256u + lane] = bins1[lane];
}

system ui2d_table_radix_scan1
    after ui2d_table_radix_hist1
    when ui2d_table_state.state[TableStSorting] != 0u
    groups 1 of 256
{
    groupshared uint sums1[256];
    uint d = _gid.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += ui2d_table_state.counts[b * 256u + d];
    sums1[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? sums1[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        sums1[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = sums1[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = ui2d_table_state.counts[b * 256u + d];
        ui2d_table_state.counts[b * 256u + d] = base;
        base += c;
    }
}

system ui2d_table_radix_scatter1
    after ui2d_table_radix_scan1
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint digits1[256];
    groupshared uint warpBins1[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    uint2 pair = inside ? ui2d_table_state.sortB[idx] : uint2(0u, 0u);
    uint d = inside ? tableDigit(pair.x, 1u) : 256u;
    digits1[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) warpBins1[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(warpBins1[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (digits1[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += warpBins1[w * 256u + d];
    uint to = ui2d_table_state.counts[block * 256u + d] + rank;
    ui2d_table_state.sortA[to] = pair;
}

system ui2d_table_radix_hist2
    after ui2d_table_radix_scatter1
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint bins2[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    bins2[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = tableDigit(ui2d_table_state.sortA[idx].x, 2u);
        uint prev;
        InterlockedAdd(bins2[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    ui2d_table_state.counts[block * 256u + lane] = bins2[lane];
}

system ui2d_table_radix_scan2
    after ui2d_table_radix_hist2
    when ui2d_table_state.state[TableStSorting] != 0u
    groups 1 of 256
{
    groupshared uint sums2[256];
    uint d = _gid.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += ui2d_table_state.counts[b * 256u + d];
    sums2[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? sums2[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        sums2[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = sums2[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = ui2d_table_state.counts[b * 256u + d];
        ui2d_table_state.counts[b * 256u + d] = base;
        base += c;
    }
}

system ui2d_table_radix_scatter2
    after ui2d_table_radix_scan2
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint digits2[256];
    groupshared uint warpBins2[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    uint2 pair = inside ? ui2d_table_state.sortA[idx] : uint2(0u, 0u);
    uint d = inside ? tableDigit(pair.x, 2u) : 256u;
    digits2[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) warpBins2[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(warpBins2[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (digits2[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += warpBins2[w * 256u + d];
    uint to = ui2d_table_state.counts[block * 256u + d] + rank;
    ui2d_table_state.sortB[to] = pair;
}

system ui2d_table_radix_hist3
    after ui2d_table_radix_scatter2
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint bins3[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    bins3[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = tableDigit(ui2d_table_state.sortB[idx].x, 3u);
        uint prev;
        InterlockedAdd(bins3[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    ui2d_table_state.counts[block * 256u + lane] = bins3[lane];
}

system ui2d_table_radix_scan3
    after ui2d_table_radix_hist3
    when ui2d_table_state.state[TableStSorting] != 0u
    groups 1 of 256
{
    groupshared uint sums3[256];
    uint d = _gid.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += ui2d_table_state.counts[b * 256u + d];
    sums3[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? sums3[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        sums3[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = sums3[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = ui2d_table_state.counts[b * 256u + d];
        ui2d_table_state.counts[b * 256u + d] = base;
        base += c;
    }
}

system ui2d_table_radix_scatter3
    after ui2d_table_radix_scan3
    when ui2d_table_state.state[TableStSorting] != 0u
    groups (ui2d_table_state.state[TableStRows] + 255u) / 256u of 256
{
    groupshared uint digits3[256];
    groupshared uint warpBins3[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = ui2d_table_state.state[TableStRows];
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    uint2 pair = inside ? ui2d_table_state.sortB[idx] : uint2(0u, 0u);
    uint d = inside ? tableDigit(pair.x, 3u) : 256u;
    digits3[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) warpBins3[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(warpBins3[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (digits3[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += warpBins3[w * 256u + d];
    uint to = ui2d_table_state.counts[block * 256u + d] + rank;
    ui2d_table_state.sortA[to] = pair;
}

system ui2d_table_sort_done
    after ui2d_table_radix_scatter3
    when ui2d_table_state.state[TableStSorting] != 0u
    once
{
    ui2d_table_state.state[TableStSorting] = 0u;
    ui2d_table_state.state[TableStBind] = 1u;
}

// ── Windowing: bind the visible row slots to the window ─────────────────────
// Each slot's place among the rows, its row in tableWords (through the sort, or the page), its cells written.
system ui2d_table_bind
    after ui2d_table_sort_done, ui2d_table_config
    when ui2d_table_state.state[TableStBind] != 0u && ui2d_table_state.state[TableStSorting] == 0u
    each i < TableVisRows
{
    if (ui2d_table_state.state[TableStBuilt] == 0u) return;
    Entity te = ui2d_table_state.tableE[0];
    if (!has<TableRoot>(te)) return;
    TableRoot t = get<TableRoot>(te);
    uint held = min(t.rowCount, TableMaxRows);
    uint rows = t.total > 0u ? t.total : held;
    uint place = uiTableView[TableViewTop] + i;
    bool shows = i < uiTableView[TableViewFits] && place < rows;
    uint src = TableNone;
    if (shows) {
        if (ui2d_table_state.state[TableStSorted] != 0u) src = ui2d_table_state.sortA[place].y;
        else if (t.total == 0u) src = place;
        else if (place >= t.first && place - t.first < held) src = place - t.first;
    }
    Entity rowE = ui2d_table_state.rows[i];
    UiNode* rn = at<UiNode>(rowE);
    rn->flags = shows ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    rn->box = uiCentred(float2(max(tableWidthsSum(t.cols), 16.0) + 2.0 * TableColPad, t.rowHeight));
    TableCellRow* cr = at<TableCellRow>(rowE);
    cr->sorted = shows ? place : TableNone;
    cr->src = src;
    cr->item = tableNoEntity();
    bool hex = (t.flags & TableHex) != 0u;
    uint sortCol = ui2d_table_state.state[TableStSorted] != 0u ? t.sortCol : TableNoSort;
    for (uint s = 0u; s < TableVisCols; s++) {
        uint col = tableColAt(s);
        Entity cell = ui2d_table_state.cells[i * TableVisCols + s];
        UiNode* cn = at<UiNode>(cell);
        float shown = tableShownWidth(col, t.cols);
        bool used = shown > 0.0;
        cn->flags = used ? 0u : UiFlagHidden;
        if (!used) continue;
        TableColumn c = tableColumns[col];
        cn->box = uiCentred(float2(shown, t.rowHeight));
        TextLine line = get<TextLine>(cell);
        textClear(line);
        line.size = t.em;
        if (src != TableNone) {
            tableCell(line, c, src, t.stride, hex, shown);
            if (c.kind == TableEntity && cr->item.id == TableNone) {
                uint at = src * t.stride + c.word;
                Entity it = { tableWords[min(at, TableMaxWords - 1u)], c.lanes >= 2u ? tableWords[min(at + 1u, TableMaxWords - 1u)] : 0u };
                cr->item = it;
            }
        }
        line.colour = uiColour(col == sortCol ? UiThemeAccent : UiThemeText);
        *at<TextLine>(cell) = line;
    }
    if (i == 0u) ui2d_table_state.state[TableStBind] = 0u;
}

// Header cells, names and drag handles follow the columns.
system ui2d_table_header_layout
    after ui2d_table_config
    when ui2d_table_state.state[TableStHeaderDirty] != 0u
    each i < TableVisCols
{
    if (ui2d_table_state.state[TableStBuilt] == 0u) return;
    if (i == 0u) ui2d_table_state.state[TableStHeaderDirty] = 0u;
    Entity te = ui2d_table_state.tableE[0];
    if (!has<TableRoot>(te)) return;
    TableRoot t = get<TableRoot>(te);
    float headH = t.rowHeight + 4.0;
    if (i == 0u) {
        UiNode* hr = at<UiNode>(ui2d_table_state.headerRow[0]);
        hr->box = uiCentred(float2(16.0, headH));
        hr->flags = UiFlagClips;
    }
    uint col = tableColAt(i);
    Entity cell = ui2d_table_state.headers[i];
    at<TableHeader>(cell)->col = col;
    at<TableResize>(ui2d_table_state.separators[i])->col = col;
    UiNode* cn = at<UiNode>(cell);
    float shown = tableShownWidth(col, t.cols);
    bool used = shown > 0.0;
    cn->flags = used ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    if (!used) return;
    TableColumn c = tableColumns[col];
    cn->box = uiCentred(float2(shown, headH));
    UiNode* sn = at<UiNode>(ui2d_table_state.separators[i]);
    sn->box = uiCentred(float2(5.0, headH));
    sn->flags = UiFlagTakesInput;
    Entity lE = ui2d_table_state.headerLabels[i];
    TextLine line = get<TextLine>(lE);
    line.size = t.em;
    for (uint most = 32u; most > 0u; most--) {
        textClear(line);
        tableName(line, c, most);
        if (textLineWidth(line) + 2.0 * TableColPad <= shown) break;
    }
    if (i == 0u && uiTableView[TableViewLeft] > 0u) { textPut(line, 32u); textPut(line, 60u); }
    bool sorted = ui2d_table_state.state[TableStSorted] != 0u && t.sortCol == col;
    if (sorted) { textPut(line, 32u); textPut(line, t.sortAsc != 0u ? 94u : 118u); }
    line.colour = uiControlTextColour(sorted, true);
    *at<TextLine>(lE) = line;
    at<UiNode>(lE)->box = uiTextBox(line);
    at<UiNode>(lE)->flags = 0u;
}

// ── Input: header sort, column resize, row selection ────────────────────────
system ui2d_table_resize
    after ui2d_table_config, ui2d_widget_apply, input_ingest
    each entity e (in TableResize r)
{
    if (!has<UiPressed>(e)) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    Entity cell = parentOf(e);
    if (!has<UiLaid>(cell)) return;
    float left = get<UiLaid>(cell).box.x;
    TableColumn c = tableColumns[min(r.col, TableMaxCols - 1u)];
    c.width = clamp(p.at.x - left, 48.0, 640.0);
    tableColumns[min(r.col, TableMaxCols - 1u)] = c;
    ui2d_table_state.state[TableStBind] = 1u;
    ui2d_table_state.state[TableStHeaderDirty] = 1u;
}

system ui2d_table_sel_click each event c of UiClick
{
    if ((c.button & 1u) == 0u) return;
    Entity t = c.target;
    if (has<TableHeader>(t)) {
        Entity te = get<TableOwner>(t).target;
        uiTableSel[2] = 4u;
        uiTableSel[3] = get<TableHeader>(t).col;
        uiTableSel[4] = 1u;
        uiTablePending[0] = te.id;
        return;
    }
    if (!has<TableCellRow>(t)) return;
    TableCellRow r = get<TableCellRow>(t);
    if (r.sorted == TableNone) return;
    Entity te = get<TableOwner>(t).target;
    uint kind = 1u;
    if ((c.mods & UiModShift) != 0u) kind = 2u;
    else if ((c.mods & UiModCtrl) != 0u) kind = 3u;
    uiTableSel[2] = kind;
    uiTableSel[3] = r.sorted;
    uiTableSel[4] = 1u;
    uiTablePending[0] = te.id;
    uiTablePending[1] = t.id;
    uiTablePending[2] = r.item.id;
    uiTablePending[3] = r.item.gen;
}

system ui2d_table_sel_apply
    after ui2d_table_sel_click
    once
{
    if (uiTableSel[4] == 0u) return;
    uint kind = uiTableSel[2];
    uint idx = uiTableSel[3];
    if (kind == 4u) {
        Entity te = entityOf(uiTablePending[0]);
        if (has<TableRoot>(te) && get<TableRoot>(te).total == 0u) {
            TableRoot* tr = at<TableRoot>(te);
            uint col = idx;
            if (tr->sortCol == col) tr->sortAsc = tr->sortAsc != 0u ? 0u : 1u;
            else { tr->sortCol = col; tr->sortAsc = 1u; }
        }
        uiTableSel[4] = 0u;
        return;
    }
    uint count = uiTableSel[0];
    if (kind == 1u) {
        uiTableSelRuns[0] = uint2(idx, idx);
        count = 1u;
        uiTableSel[1] = idx;
    } else if (kind == 2u) {
        uint a = uiTableSel[1];
        uiTableSelRuns[0] = uint2(min(a, idx), max(a, idx));
        count = 1u;
    } else {
        bool found = false;
        for (uint i = 0u; i < count; i++) {
            uint2 run = uiTableSelRuns[i];
            if (idx < run.x || idx > run.y) continue;
            found = true;
            if (run.x == run.y) {
                for (uint k = i + 1u; k < count; k++) uiTableSelRuns[k - 1u] = uiTableSelRuns[k];
                count--;
            } else if (idx == run.x) {
                uiTableSelRuns[i] = uint2(run.x + 1u, run.y);
            } else if (idx == run.y) {
                uiTableSelRuns[i] = uint2(run.x, run.y - 1u);
            } else if (count < 64u) {
                uiTableSelRuns[i] = uint2(run.x, idx - 1u);
                uiTableSelRuns[count] = uint2(idx + 1u, run.y);
                count++;
            }
            break;
        }
        if (!found && count < 64u) {
            uiTableSelRuns[count] = uint2(idx, idx);
            count++;
        }
        uiTableSel[1] = idx;
    }
    uiTableSel[0] = count;
    uint total = 0u;
    for (uint i = 0u; i < count; i++) {
        uint2 run = uiTableSelRuns[i];
        total += run.y - run.x + 1u;
    }
    uiTableSel[5] = total;
    Entity tableE = entityOf(uiTablePending[0]);
    Entity rowE = entityOf(uiTablePending[1]);
    Entity itemE = { uiTablePending[2], uiTablePending[3] };
    if (rowE.id == TableNone) {
        for (uint k = 0u; k < TableVisRows; k++) {
            Entity re = ui2d_table_state.rows[k];
            if (has<TableCellRow>(re) && get<TableCellRow>(re).sorted == idx) {
                rowE = re;
                itemE = get<TableCellRow>(re).item;
                break;
            }
        }
    }
    emit TableSelect(table: tableE, row: rowE, item: itemE, index: idx, kind: kind, count: total);
    uiTableSel[4] = 0u;
}

// ── Painting ────────────────────────────────────────────────────────────────
// Every colour is the theme's (ui.ui2d_theme): rows alternating ground and well, lit rows in a wash of the accent,
// selected rows as the selection, the header's cells as controls (lit while sorted on).
system ui2d_table_paint
    after ui2d_widget_apply, ui2d_table_sel_apply, ui2d_table_bind, ui2d_theme_take
    each entity e (in TableCellRow r, inout UiFill f)
{
    bool selected = false;
    uint count = uiTableSel[0];
    for (uint i = 0u; i < count; i++) {
        uint2 run = uiTableSelRuns[i];
        if (r.sorted >= run.x && r.sorted <= run.y) { selected = true; break; }
    }
    if (has<UiPressed>(e)) f.colour = uiColour(UiThemePressed);
    else if (selected) f.colour = uiColour(UiThemeSelected);
    else if (r.src != TableNone && tableIsLit(r.src)) f.colour = float4(uiColour(UiThemeAccent).rgb, 0.24);
    else if (has<UiHovered>(e)) f.colour = float4(uiColour(UiThemeHover).rgb, 0.5);
    else f.colour = (r.sorted & 1u) == 0u ? float4(0.0, 0.0, 0.0, 0.0) : float4(uiColour(UiThemeInset).rgb, 0.6);
}

system ui2d_table_header_paint
    after ui2d_widget_apply, ui2d_table_config, ui2d_theme_take
    each entity e (in TableHeader h, inout UiFill f)
{
    Entity te = get<TableOwner>(e).target;
    bool sorted = ui2d_table_state.state[TableStSorted] != 0u && has<TableRoot>(te) && get<TableRoot>(te).sortCol == h.col;
    f.colour = uiControlColour(has<UiPressed>(e), has<UiHovered>(e), sorted, true);
}

system ui2d_table_separator_paint
    after ui2d_widget_apply, ui2d_theme_take
    each entity e (inout UiFill f) with TableResize
{
    f.colour = uiColour(has<UiPressed>(e) || has<UiHovered>(e) ? UiThemeAccent : UiThemeEdgeSubtle);
}
