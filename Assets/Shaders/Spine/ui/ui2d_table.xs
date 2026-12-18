module ui.ui2d_table;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;

// Sortable, virtualised table on ui2d. A TableRoot entity says where the table stands, its size and columns; the rows
// are entities wearing TableRow (source 0, queried on the GPU) or rows of the pool Buffer tableRows (source 1, count
// rowCount). Only TableVisRows row entities exist: scrolling rebinds them to the sorted window, so 100 000 rows cost
// no more than 24. Sorting is a four-round 8-bit stable radix sort over (key, row index) pairs, on the GPU (multi-
// workgroup histogram, scan and scatter passes per round); windowing and label writing are GPU systems too. The
// gather, sort and bind systems are gated on GPU state flags, so an unchanged table only runs its 24 visible rows
// (header layout is gated on a dirty flag too); bump TableRoot.revision when row data changes.
// Header cells (TableHeader) click to sort their column (ascending, then descending); their right-edge handles
// (TableResize) drag to resize the column; rows click-select, shift-click selects a range and ctrl-click toggles one,
// raising TableSelect. Wheel over the table scrolls it by rows. Labels are RichText nodes laid by ui2d.

public const uint TableMaxRows = 131072u;
const uint TableVisRows = 24u;
const uint TableCols = 4u;
const uint TableBytesAt = 4096u;   // richBytes partition: this module owns [4096, 12288)
const uint TableBytesSlot = 64u;
const float TableCellSize = 18.0;
const float TableColPad = 10.0;

// ui2d_table_state.state[] slots
const uint TableStSorting = 0u;
const uint TableStRows = 1u;
const uint TableStSource = 2u;
const uint TableStSortCol = 3u;
const uint TableStSortAsc = 4u;
const uint TableStBind = 5u;
const uint TableStBuilt = 6u;
const uint TableStHeaderDirty = 7u;

/// One row of data. Column 0 sorts/displays id, 1..3 sort/display x, y, z.
public component TableRow {
    uint id;
    float x;
    float y;
    float z;
}

/// Where the table stands and what it reads.
public component TableRoot {
    float2 at = float2(60.0, 200.0);
    float2 size = float2(1000.0, 584.0);
    float rowHeight = 32.0;
    float headerHeight = 40.0;
    float4 widths = float4(340.0, 220.0, 220.0, 220.0);
    uint rowCount = 0u;
    uint source = 0u;
    uint sortCol = 0u;
    uint sortAsc = 1u;
    uint revision = 0u;
    float scroll = 0.0;
}

/// Rows read from this buffer when TableRoot.source == 1.
public pool Buffer tableRows[1] { type: TableRow, rows: TableMaxRows };

/// A visible row slot's current sorted binding.
component TableCellRow {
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

/// A selection changed: the clicked row (row) and its bound entity when the source is a query (item), its sorted
/// index, the kind of click (1 plain, 2 shift range, 3 ctrl toggle) and how many rows are selected now.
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
    list uint seen[8];                    // last revision, rowCount, source, sortCol, sortAsc, widths hash, scroll key, visible rows
    list Entity rows[TableVisRows];
    list Entity cells[TableVisRows * TableCols];
    list Entity headers[TableCols];
    list Entity headerLabels[TableCols];
    list Entity separators[TableCols];
    list Entity root[1];
    list Entity headerRow[1];
    list Entity viewport[1];
    list uint gatheredId[TableMaxRows];
    list uint2 sortA[TableMaxRows];       // (key, row index) pairs through the radix sort
    list uint2 sortB[TableMaxRows];
    list uint counts[TableMaxRows];       // 256 * blocks of 256 for the radix sort
}

// Selection state, in pools so the public helpers (plain functions) can read and request it like the pointer does:
// sel[0] runCount, 1 anchor, 2 pending kind, 3 pending sorted index, 4 pending, 5 selected count; pending ids: table,
// row (0xFFFFFFFF for none), item (0xFFFFFFFF for none).
pool Buffer uiTableSel[1] { type: uint, rows: 8 };
pool Buffer uiTableSelRuns[1] { type: uint2, rows: 64 };
pool Buffer uiTablePending[1] { type: uint, rows: 3 };

/// Requests a selection like a row click at sorted index `index`: `kind` is 1 plain, 2 shift range from the anchor,
/// 3 ctrl toggle. The selection itself is applied on the next update and raises TableSelect.
public void ui2dTableSelect(Entity table, uint index, uint kind)
{
    uiTableSel[2] = kind;
    uiTableSel[3] = index;
    uiTableSel[4] = 1u;
    uiTablePending[0] = table.id;
    uiTablePending[1] = 0xFFFFFFFFu;
    uiTablePending[2] = 0xFFFFFFFFu;
}

/// How many rows are selected now.
public uint ui2dTableSelected() { return uiTableSel[5]; }

// ── Small helpers ───────────────────────────────────────────────────────────
Entity tableNone() { Entity n = { 0xFFFFFFFFu, 0u }; return n; }
float tableColWidth(float4 w, uint col)
{
    if (col == 0u) return w.x;
    if (col == 1u) return w.y;
    if (col == 2u) return w.z;
    return w.w;
}
float tableWidthsSum(float4 w) { return w.x + w.y + w.z + w.w; }
float tableLineHeight(float size) { return 53.0 * size / 40.0; }
uint tableVisibleRows(TableRoot t)
{
    uint n = uint(max(1.0, floor((t.size.y - t.headerHeight) / max(t.rowHeight, 1.0) + 0.001)));
    return min(n, TableVisRows);
}
uint tableWidthsHash(float4 w)
{
    uint h = 0x811C9DC5u;
    h = (h ^ asuint(w.x)) * 0x01000193u;
    h = (h ^ asuint(w.y)) * 0x01000193u;
    h = (h ^ asuint(w.z)) * 0x01000193u;
    h = (h ^ asuint(w.w)) * 0x01000193u;
    return h;
}
uint tableFloatKey(float v)
{
    uint u = asuint(v);
    return (u & 0x80000000u) != 0u ? ~u : (u | 0x80000000u);
}
uint tableSortKey(TableRow r, uint col, uint asc)
{
    uint k;
    if (col == 0u) k = r.id;
    else if (col == 1u) k = tableFloatKey(r.x);
    else if (col == 2u) k = tableFloatKey(r.y);
    else k = tableFloatKey(r.z);
    return asc != 0u ? k : ~k;
}
uint tableDigit(uint key, uint round) { return (key >> (round * 8u)) & 0xFFu; }

uint tableHeaderText(uint* bytes, uint at, uint col, uint arrow)
{
    uint n = 0u;
    richPut(bytes, at + n++, 91u); richPut(bytes, at + n++, 98u); richPut(bytes, at + n++, 93u);
    if (col == 0u) { richPut(bytes, at + n++, 78u); richPut(bytes, at + n++, 97u); richPut(bytes, at + n++, 109u); richPut(bytes, at + n++, 101u); }
    else if (col == 1u) { richPut(bytes, at + n++, 83u); richPut(bytes, at + n++, 99u); richPut(bytes, at + n++, 111u); richPut(bytes, at + n++, 114u); richPut(bytes, at + n++, 101u); }
    else if (col == 2u) { richPut(bytes, at + n++, 83u); richPut(bytes, at + n++, 105u); richPut(bytes, at + n++, 122u); richPut(bytes, at + n++, 101u); }
    else { richPut(bytes, at + n++, 84u); richPut(bytes, at + n++, 105u); richPut(bytes, at + n++, 109u); richPut(bytes, at + n++, 101u); }
    if (arrow != 0u) {
        richPut(bytes, at + n++, 32u);
        richPut(bytes, at + n++, arrow == 1u ? 94u : 118u);
    }
    richPut(bytes, at + n++, 91u); richPut(bytes, at + n++, 47u); richPut(bytes, at + n++, 98u); richPut(bytes, at + n++, 93u);
    return n;
}

// ── Configuration, wheel scroll and UI construction ─────────────────────────
system ui2d_table_config
    after input_ingest
    each entity e (inout TableRoot t)
{
    if (ui2d_table_state.state[TableStBuilt] == 0u) {
        ui2d_table_state.state[TableStBuilt] = 1u;
        ui2d_table_state.state[TableStHeaderDirty] = 1u;
        ui2d_table_state.tableE[0] = e;
        ui2d_table_state.seen[0] = 0xFFFFFFFFu;

        float rowH = t.rowHeight;
        float headerH = t.headerHeight;
        uint visible = tableVisibleRows(t);
        float bodyH = float(visible) * rowH;
        float panelW = tableWidthsSum(t.widths);
        float lineH = tableLineHeight(TableCellSize);

        let root = spawn;
        add UiNode(box: uiCentred(float2(panelW, t.size.y)), position: t.at + float2(panelW, t.size.y) * 0.5,
            turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 1u, flags: 0u) to root;
        add UiFill(colour: uiColour(UiThemeSurface), radius: 12.0) to root;
        add Target(FinalFrame) to root;
        add DrawOrder(1u) to root;
        ui2d_table_state.root[0] = root;

        let hrow = spawn;
        add child hrow to root;
        add UiNode(box: uiCentred(float2(panelW, headerH)), position: float2(0.0, -t.size.y * 0.5 + headerH * 0.5),
            turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 1u, flags: 0u) to hrow;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to hrow;
        add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to hrow;
        add Target(FinalFrame) to hrow;
        add DrawOrder(1u) to hrow;
        ui2d_table_state.headerRow[0] = hrow;

        let view = spawn;
        add child view to root;
        add UiNode(box: uiCentred(float2(panelW, bodyH)), position: float2(0.0, -t.size.y * 0.5 + headerH + bodyH * 0.5),
            turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 1u, flags: UiFlagClips) to view;
        add UiFill(colour: uiColour(UiThemeInset), radius: 0.0) to view;
        add Target(FinalFrame) to view;
        add DrawOrder(1u) to view;
        ui2d_table_state.viewport[0] = view;

        for (uint col = 0u; col < TableCols; col++) {
            float cw = tableColWidth(t.widths, col);
            let cell = spawn;
            add child cell to hrow;
            add UiNode(box: uiCentred(float2(cw, headerH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 2u, flags: UiFlagTakesInput) to cell;
            add UiFill(colour: uiColour(UiThemeButton), radius: 0.0) to cell;
            add Target(FinalFrame) to cell;
            add DrawOrder(2u) to cell;
            add TableHeader(col: col) to cell;
            add TableOwner(target: e) to cell;
            ui2d_table_state.headers[col] = cell;

            let label = spawn;
            add child label to cell;
            add UiNode(box: uiCentred(float2(cw - 2.0 * TableColPad, lineH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 0u, flags: 0u) to label;
            add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(TableColPad, (headerH - lineH) * 0.5), flags: 1u, pad: 0.0) to label;
            add RichText(first: TableBytesAt + col * TableBytesSlot, count: 0u, size: TableCellSize, spacing: 1.0, colour: uiColour(UiThemeText), align: 0u) to label;
            add RichState() to label;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to label;
            add Target(FinalFrame) to label;
            add DrawOrder(4u) to label;
            ui2d_table_state.headerLabels[col] = label;

            let sep = spawn;
            add child sep to cell;
            add UiNode(box: uiCentred(float2(6.0, headerH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 3u, flags: UiFlagTakesInput) to sep;
            add UiAnchor(point: float2(1.0, 0.5), pivot: float2(0.5, 0.5), inset: float2(0.0, 0.0), flags: 1u, pad: 0.0) to sep;
            add UiFill(colour: uiColour(UiThemeEdge), radius: 0.0) to sep;
            add Target(FinalFrame) to sep;
            add DrawOrder(3u) to sep;
            add TableResize(col: col) to sep;
            add TableOwner(target: e) to sep;
            ui2d_table_state.separators[col] = sep;
        }

        for (uint r = 0u; r < TableVisRows; r++) {
            let row = spawn;
            add child row to view;
            add UiNode(box: uiCentred(float2(panelW, rowH)), position: float2(0.0, float(r) * rowH + rowH * 0.5 - bodyH * 0.5),
                turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 4u, flags: UiFlagHidden) to row;
            add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to row;
            add Target(FinalFrame) to row;
            add DrawOrder(2u) to row;
            add TableCellRow(sorted: 0xFFFFFFFFu, src: 0u, item: tableNone()) to row;
            add TableOwner(target: e) to row;
            ui2d_table_state.rows[r] = row;
            for (uint col = 0u; col < TableCols; col++) {
                float cw = tableColWidth(t.widths, col);
                float colX = 0.0;
                for (uint k = 0u; k < col; k++) colX += tableColWidth(t.widths, k);
                let label = spawn;
                add child label to row;
                uint slotByte = TableBytesAt + (TableCols + r * TableCols + col) * TableBytesSlot;
                add UiNode(box: uiCentred(float2(cw - 2.0 * TableColPad, lineH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                    owner: 0u, paintRank: 0u, flags: 0u) to label;
                add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(colX + TableColPad, (rowH - lineH) * 0.5), flags: 1u, pad: 0.0) to label;
                add RichText(first: slotByte, count: 0u, size: TableCellSize, spacing: 1.0, colour: uiColour(UiThemeText), align: 0u) to label;
                add RichState() to label;
                add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to label;
                add Target(FinalFrame) to label;
                add DrawOrder(4u) to label;
                ui2d_table_state.cells[r * TableCols + col] = label;
            }
        }
        ui2d_table_state.seen[1] = t.rowCount;
        ui2d_table_state.seen[2] = t.source;
        ui2d_table_state.seen[3] = t.sortCol;
        ui2d_table_state.seen[4] = t.sortAsc;
        ui2d_table_state.seen[5] = tableWidthsHash(t.widths);
        ui2d_table_state.seen[6] = 0u;
        ui2d_table_state.seen[7] = visible;
    }

    // Wheel over the table body: rows scroll by three a notch, clamped and snapped to whole rows.
    uint visible = tableVisibleRows(t);
    float rowH = max(t.rowHeight, 1.0);
    uint rowsNow = min(t.rowCount, TableMaxRows);
    uint maxFirst = rowsNow > visible ? rowsNow - visible : 0u;
    uint input = input_ingest.state[0];
    if (input != 0u && has<Pointer>(input - 1u)) {
        Pointer p = get<Pointer>(input - 1u);
        float panelW = tableWidthsSum(t.widths);
        bool inside = p.at.x >= t.at.x && p.at.x < t.at.x + panelW
            && p.at.y >= t.at.y + t.headerHeight && p.at.y < t.at.y + t.size.y;
        if (inside && p.wheel != 0)
            t.scroll -= float(p.wheel) * rowH * 3.0;
    }
    t.scroll = clamp(t.scroll, 0.0, float(maxFirst) * rowH);
    t.scroll = floor(t.scroll / rowH + 0.5) * rowH;
    t.scroll = clamp(t.scroll, 0.0, float(maxFirst) * rowH);

    uint widthsHash = tableWidthsHash(t.widths);
    uint scrollKey = uint(round(t.scroll / rowH));
    bool sortChanged = ui2d_table_state.seen[0] != t.revision || ui2d_table_state.seen[1] != t.rowCount
        || ui2d_table_state.seen[2] != t.source || ui2d_table_state.seen[3] != t.sortCol || ui2d_table_state.seen[4] != t.sortAsc;
    bool windowChanged = ui2d_table_state.seen[5] != widthsHash || ui2d_table_state.seen[6] != scrollKey || ui2d_table_state.seen[7] != visible;
    if (sortChanged) {
        ui2d_table_state.seen[0] = t.revision;
        ui2d_table_state.seen[1] = t.rowCount;
        ui2d_table_state.seen[2] = t.source;
        ui2d_table_state.seen[3] = t.sortCol;
        ui2d_table_state.seen[4] = t.sortAsc;
        uint rows = min(t.rowCount, TableMaxRows);
        ui2d_table_state.state[TableStRows] = rows;
        ui2d_table_state.state[TableStSource] = t.source;
        ui2d_table_state.state[TableStSortCol] = t.sortCol;
        ui2d_table_state.state[TableStSortAsc] = t.sortAsc;
        ui2d_table_state.state[TableStSorting] = rows > 0u ? 1u : 0u;
        ui2d_table_state.state[TableStBind] = 1u;
        ui2d_table_state.state[TableStHeaderDirty] = 1u;
        uiTableSel[0] = 0u;
        uiTableSel[1] = 0u;
        uiTableSel[5] = 0u;
    }
    if (windowChanged) {
        ui2d_table_state.seen[5] = widthsHash;
        ui2d_table_state.seen[6] = scrollKey;
        ui2d_table_state.seen[7] = visible;
        ui2d_table_state.state[TableStBind] = 1u;
        ui2d_table_state.state[TableStHeaderDirty] = 1u;
    }
}

// ── Sorting on the GPU ──────────────────────────────────────────────────────
// Gather reads the TableRow entities (source 0) into (key, index) pairs and entity ids; source 1 reads tableRows. Both
// run only when the sort revision, row count, source or column/direction changed.
system ui2d_table_gather
    after ui2d_table_config
    when ui2d_table_state.state[TableStSorting] != 0u && ui2d_table_state.state[TableStSource] == 0u
    each entity e (in TableRow r)
{
    uint i = _tid.x;
    if (i >= ui2d_table_state.state[TableStRows]) return;
    ui2d_table_state.gatheredId[i] = e.id;
    ui2d_table_state.sortA[i] = uint2(tableSortKey(r, ui2d_table_state.state[TableStSortCol], ui2d_table_state.state[TableStSortAsc]), i);
}

system ui2d_table_init
    after ui2d_table_config
    when ui2d_table_state.state[TableStSorting] != 0u && ui2d_table_state.state[TableStSource] == 1u
    each i < ui2d_table_state.state[TableStRows]
{
    TableRow r = tableRows[i];
    ui2d_table_state.sortA[i] = uint2(tableSortKey(r, ui2d_table_state.state[TableStSortCol], ui2d_table_state.state[TableStSortAsc]), i);
}

// Four 8-bit radix rounds, each a multi-workgroup histogram over blocks of 256 rows (counts stored block-major:
// counts[block * 256 + digit]), a one-group exclusive scan per digit down the blocks, and a stable multi-workgroup
// scatter ranked within each wave first. Even rounds sort the (key, row index) pairs from sortA into sortB and odd
// rounds sort back, so the sorted rows end in sortA.
system ui2d_table_radix_hist0
    after ui2d_table_gather, ui2d_table_init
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

// ── Windowing: bind the visible row slots to the sorted window ──────────────
system ui2d_table_bind
    after ui2d_table_sort_done, ui2d_table_config
    when ui2d_table_state.state[TableStBind] != 0u && ui2d_table_state.state[TableStSorting] == 0u
    each i < TableVisRows
{
    if (ui2d_table_state.state[TableStBuilt] == 0u) return;
    Entity te = ui2d_table_state.tableE[0];
    if (!has<TableRoot>(te)) return;
    TableRoot t = get<TableRoot>(te);
    float rowH = max(t.rowHeight, 1.0);
    float headerH = t.headerHeight;
    float lineH = tableLineHeight(TableCellSize);
    uint visible = tableVisibleRows(t);
    uint rows = ui2d_table_state.state[TableStRows];
    uint source = ui2d_table_state.state[TableStSource];
    uint sortCol = ui2d_table_state.state[TableStSortCol];
    uint first = uint(max(0.0, round(t.scroll / rowH)));
    uint maxFirst = rows > visible ? rows - visible : 0u;
    first = min(first, maxFirst);
    bool active = i < visible && first + i < rows;
    Entity rowE = ui2d_table_state.rows[i];
    float panelW = tableWidthsSum(t.widths);
    uint* bytes = richBytes.slot(0u);

    if (active) {
        uint sortedPos = first + i;
        uint src = ui2d_table_state.sortA[sortedPos].y;
        TableRow data;
        Entity item = tableNone();
        if (source == 0u) {
            item = entityOf(ui2d_table_state.gatheredId[src]);
            data = get<TableRow>(item);
        } else {
            data = tableRows[src];
        }
        at<TableCellRow>(rowE)->sorted = sortedPos;
        at<TableCellRow>(rowE)->src = src;
        at<TableCellRow>(rowE)->item = item;
        UiNode* rn = at<UiNode>(rowE);
        rn->flags = UiFlagTakesInput;
        rn->box = uiCentred(float2(panelW, rowH));
        float colX = 0.0;
        for (uint col = 0u; col < TableCols; col++) {
            float cw = tableColWidth(t.widths, col);
            Entity cell = ui2d_table_state.cells[i * TableCols + col];
            uint slotByte = TableBytesAt + (TableCols + i * TableCols + col) * TableBytesSlot;
            uint n = 0u;
            if (col == 0u) {
                richPut(bytes, slotByte + n++, 73u); richPut(bytes, slotByte + n++, 116u);
                richPut(bytes, slotByte + n++, 101u); richPut(bytes, slotByte + n++, 109u); richPut(bytes, slotByte + n++, 32u);
                n += uiRichUint(bytes, slotByte + n, data.id, 6u);
            } else if (col == 1u) {
                n = uiRichFixed(bytes, slotByte, data.x, 1u);
            } else if (col == 2u) {
                n = uiRichFixed(bytes, slotByte, data.y, 1u);
            } else {
                n = uiRichFixed(bytes, slotByte, data.z, 2u);
                richPut(bytes, slotByte + n++, 115u);
            }
            RichText* rt = at<RichText>(cell);
            rt->count = n;
            rt->colour = uiColour(col == sortCol ? UiThemeAccent : UiThemeText);
            at<UiNode>(cell)->box = uiCentred(float2(cw - 2.0 * TableColPad, lineH));
            UiAnchor* la = at<UiAnchor>(cell);
            la->point = float2(0.0, 0.0);
            la->pivot = float2(0.0, 0.0);
            la->inset = float2(colX + TableColPad, (rowH - lineH) * 0.5);
            colX += cw;
        }
    } else {
        at<UiNode>(rowE)->flags = UiFlagHidden;
        at<TableCellRow>(rowE)->sorted = 0xFFFFFFFFu;
        for (uint col = 0u; col < TableCols; col++) {
            Entity cell = ui2d_table_state.cells[i * TableCols + col];
            at<RichText>(cell)->count = 0u;
        }
    }

    if (i == 0u) {
        float bodyH = float(visible) * rowH;
        Entity rootE = ui2d_table_state.root[0];
        UiNode* rootN = at<UiNode>(rootE);
        rootN->box = uiCentred(float2(panelW, t.size.y));
        rootN->position = t.at + float2(panelW, t.size.y) * 0.5;
        UiNode* hn = at<UiNode>(ui2d_table_state.headerRow[0]);
        hn->box = uiCentred(float2(panelW, headerH));
        hn->position = float2(0.0, -t.size.y * 0.5 + headerH * 0.5);
        UiNode* vn = at<UiNode>(ui2d_table_state.viewport[0]);
        vn->box = uiCentred(float2(panelW, bodyH));
        vn->position = float2(0.0, -t.size.y * 0.5 + headerH + bodyH * 0.5);
        for (uint r = 0u; r < TableVisRows; r++)
            at<UiNode>(ui2d_table_state.rows[r])->box = uiCentred(float2(panelW, rowH));
        ui2d_table_state.state[TableStBind] = 0u;
    }
}

// Header cells, labels and drag handles follow the column widths.
system ui2d_table_header_layout
    after ui2d_table_config
    when ui2d_table_state.state[TableStHeaderDirty] != 0u
    each i < TableCols
{
    if (ui2d_table_state.state[TableStBuilt] == 0u) return;
    if (i == 0u) ui2d_table_state.state[TableStHeaderDirty] = 0u;
    Entity te = ui2d_table_state.tableE[0];
    if (!has<TableRoot>(te)) return;
    TableRoot t = get<TableRoot>(te);
    float cw = tableColWidth(t.widths, i);
    float lineH = tableLineHeight(TableCellSize);
    float colX = 0.0;
    for (uint k = 0u; k < i; k++) colX += tableColWidth(t.widths, k);
    at<UiNode>(ui2d_table_state.headers[i])->box = uiCentred(float2(cw, t.headerHeight));
    at<UiNode>(ui2d_table_state.separators[i])->box = uiCentred(float2(6.0, t.headerHeight));
    Entity lE = ui2d_table_state.headerLabels[i];
    at<UiNode>(lE)->box = uiCentred(float2(cw - 2.0 * TableColPad, lineH));
    UiAnchor* la = at<UiAnchor>(lE);
    la->point = float2(0.0, 0.0);
    la->pivot = float2(0.0, 0.0);
    la->inset = float2(TableColPad, (t.headerHeight - lineH) * 0.5);
    uint arrow = 0u;
    if (t.sortCol == i) arrow = t.sortAsc != 0u ? 1u : 2u;
    uint* bytes = richBytes.slot(0u);
    uint slotByte = TableBytesAt + i * TableBytesSlot;
    uint n = tableHeaderText(bytes, slotByte, i, arrow);
    RichText* rt = at<RichText>(lE);
    rt->count = n;
    rt->colour = uiControlTextColour(t.sortCol == i, true);
}

// ── Input: header sort, column resize, row selection ────────────────────────
system ui2d_table_resize
    after ui2d_table_config, ui2d_widget_apply, input_ingest
    each entity e (in TableResize r)
{
    if (!has<UiPressed>(e)) return;
    Entity te = get<TableOwner>(e).target;
    if (!has<TableRoot>(te)) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    TableRoot* t = at<TableRoot>(te);
    float colLeft = t->at.x;
    for (uint k = 0u; k < r.col; k++) colLeft += tableColWidth(t->widths, k);
    float w = clamp(p.at.x - colLeft, 80.0, 420.0);
    if (r.col == 0u) t->widths.x = w;
    else if (r.col == 1u) t->widths.y = w;
    else if (r.col == 2u) t->widths.z = w;
    else t->widths.w = w;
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
    if (r.sorted == 0xFFFFFFFFu) return;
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
        if (has<TableRoot>(te)) {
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
    Entity itemE = entityOf(uiTablePending[2]);
    if (rowE.id == 0xFFFFFFFFu) {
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
// Every colour is the theme's (ui.ui2d_theme): the panel's ground, the rows' well, rows alternating ground and well,
// the header's cells as controls (lit while sorted on), the sorted column's values in the accent.
system ui2d_table_ground
    after ui2d_theme_take
    once
{
    if (ui2d_table_state.state[TableStBuilt] == 0u) return;
    at<UiFill>(ui2d_table_state.root[0])->colour = uiColour(UiThemeSurface);
    at<UiFill>(ui2d_table_state.headerRow[0])->colour = uiColour(UiThemeSurface);
    at<UiFill>(ui2d_table_state.viewport[0])->colour = uiColour(UiThemeInset);
}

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
    else if (selected) f.colour = uiColour(UiThemeLit);
    else if (has<UiHovered>(e)) f.colour = uiColour(UiThemeHover);
    else f.colour = uiColour((r.sorted & 1u) == 0u ? UiThemeSurface : UiThemeInset);
}

system ui2d_table_header_paint
    after ui2d_widget_apply, ui2d_table_config, ui2d_theme_take
    each entity e (in TableHeader h, inout UiFill f)
{
    Entity te = get<TableOwner>(e).target;
    bool sorted = has<TableRoot>(te) && get<TableRoot>(te).sortCol == h.col;
    f.colour = uiControlColour(has<UiPressed>(e), has<UiHovered>(e), sorted, true);
}

system ui2d_table_separator_paint
    after ui2d_widget_apply, ui2d_theme_take
    each entity e (inout UiFill f) with TableResize
{
    f.colour = uiColour(has<UiPressed>(e) || has<UiHovered>(e) ? UiThemeAccent : UiThemeEdge);
}
