module ui.ui2d_grid;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;

// Virtualised thumbnail grid on ui2d. A GridRoot entity says where the grid stands; the items are entities wearing
// GridItem(id) and GridThumb(target: a Surface entity), gathered once per revision. Only GridMaxTiles tile entities
// exist: scrolling rebinds them to the window, each tile showing its surface through UiImage and its caption as a
// RichText label laid by ui2d. Click selects, shift-click selects a range, ctrl-click toggles (raising GridSelect);
// pressing a tile and dragging past a few pixels raises GridDragStart (the item entity it carries is the payload for
// drag-and-drop between panels). Wheel over the grid scrolls it by rows.

const uint GridMaxTiles = 24u;
public const uint GridMaxItems = 16384u;
const uint GridBytesAt = 12288u;   // richBytes partition: this module owns [12288, 16384)
const uint GridBytesSlot = 64u;
const float GridCaptionSize = 15.0;

// ui2d_grid_state.state[] slots
const uint GridStBuilt = 0u;
const uint GridStGather = 1u;
const uint GridStBind = 2u;

/// Where the grid stands and what it reads.
public component GridRoot {
    float2 at = float2(1120.0, 200.0);
    float2 size = float2(760.0, 584.0);
    float tileW = 175.0;
    float tileH = 136.0;
    float gap = 12.0;
    float scroll = 0.0;
    uint itemCount = 0u;
    uint revision = 0u;
}
/// An item's place in the grid, 0 up: its id is the index scrolling and selection count in (sparse ids are fine, at
/// most GridMaxItems). Gather scatters by id, so row order in the ECS query doesn't matter.
public component GridItem { uint id; }
/// The Surface entity an item shows.
public link component GridThumb { Entity target; }
/// A visible tile slot's current binding.
component GridCell {
    uint index;
    uint itemId;
    Entity item;
    float2 pressAt;
    uint hold;
    uint dragged;
}

/// A selection changed: the clicked item entity, its index and the kind of click (1 plain, 2 range, 3 toggle).
public event GridSelect {
    Entity grid;
    Entity item;
    uint index;
    uint kind;
    uint count;
}
/// A press on a tile moved past the drag threshold: its item entity, index and where the pointer is.
public event GridDragStart {
    Entity grid;
    Entity item;
    uint index;
    float2 at;
}

system ui2d_grid_state once
{
    list Entity gridE[1];
    list Entity root[1];
    list uint state[8];                   // GridSt*
    list uint seen[8];                    // itemCount, revision, scrollKey, geometry hash
    list Entity tiles[GridMaxTiles];
    list Entity pics[GridMaxTiles];
    list Entity caps[GridMaxTiles];
    list Entity gatheredEnt[GridMaxItems];
    list uint gatheredId[GridMaxItems];
    list Entity gatheredArt[GridMaxItems];
}

// Selection state, in pools so the public helpers (plain functions) can read and request it like the pointer does:
// sel[0] runCount, 1 anchor, 2 pending kind, 3 pending index, 4 pending, 5 selected count; pending ids: grid,
// tile (0xFFFFFFFF for none), item (0xFFFFFFFF for none).
pool Buffer uiGridSel[1] { type: uint, rows: 8 };
pool Buffer uiGridSelRuns[1] { type: uint2, rows: 64 };
pool Buffer uiGridPending[1] { type: uint, rows: 3 };

/// Requests a selection like a tile click at item index `index`: `kind` is 1 plain, 2 shift range from the anchor,
/// 3 ctrl toggle. The selection itself is applied on the next update and raises GridSelect.
public void ui2dGridSelect(Entity grid, uint index, uint kind)
{
    uiGridSel[2] = kind;
    uiGridSel[3] = index;
    uiGridSel[4] = 1u;
    uiGridPending[0] = grid.id;
    uiGridPending[1] = 0xFFFFFFFFu;
    uiGridPending[2] = 0xFFFFFFFFu;
}

/// How many items are selected now.
public uint ui2dGridSelected() { return uiGridSel[5]; }

Entity gridNone() { Entity n = { 0xFFFFFFFFu, 0u }; return n; }
float gridLineHeight(float size) { return 53.0 * size / 40.0; }
uint gridCols(GridRoot t) { return max(1u, uint(floor((t.size.x + t.gap) / max(t.tileW + t.gap, 1.0) + 0.001))); }
uint gridRows(GridRoot t)
{
    uint r = max(1u, uint(floor((t.size.y + t.gap) / max(t.tileH + t.gap, 1.0) + 0.001)));
    uint c = gridCols(t);
    return min(r, max(1u, GridMaxTiles / c));
}
uint gridHash(GridRoot t)
{
    uint h = 0x811C9DC5u;
    h = (h ^ asuint(t.tileW)) * 0x01000193u;
    h = (h ^ asuint(t.tileH)) * 0x01000193u;
    h = (h ^ asuint(t.gap)) * 0x01000193u;
    h = (h ^ asuint(t.size.x)) * 0x01000193u;
    h = (h ^ asuint(t.size.y)) * 0x01000193u;
    return h;
}

system ui2d_grid_config
    after input_ingest
    each entity e (inout GridRoot t)
{
    if (ui2d_grid_state.state[GridStBuilt] == 0u) {
        ui2d_grid_state.state[GridStBuilt] = 1u;
        ui2d_grid_state.gridE[0] = e;
        ui2d_grid_state.seen[0] = 0xFFFFFFFFu;
        ui2d_grid_state.seen[1] = 0xFFFFFFFFu;
        ui2d_grid_state.seen[2] = 0xFFFFFFFFu;
        ui2d_grid_state.seen[3] = 0xFFFFFFFFu;

        float lineH = gridLineHeight(GridCaptionSize);
        float imgH = max(16.0, t.tileH - 12.0 - 4.0 - lineH - 6.0);
        let root = spawn;
        add UiNode(box: uiCentred(t.size), position: t.at + t.size * 0.5, turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 1u, flags: 0u) to root;
        add UiFill(colour: uiColour(UiThemeInset), radius: 12.0) to root;
        add Target(FinalFrame) to root;
        add DrawOrder(1u) to root;
        ui2d_grid_state.root[0] = root;

        for (uint i = 0u; i < GridMaxTiles; i++) {
            let tile = spawn;
            add child tile to root;
            add UiNode(box: uiCentred(float2(t.tileW, t.tileH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 4u, flags: UiFlagHidden) to tile;
            add UiFill(colour: uiColour(UiThemeButton), radius: 10.0) to tile;
            add Target(FinalFrame) to tile;
            add DrawOrder(2u) to tile;
            add GridCell(index: 0xFFFFFFFFu, itemId: 0u, item: gridNone(), pressAt: float2(0.0, 0.0), hold: 0u, dragged: 0u) to tile;
            ui2d_grid_state.tiles[i] = tile;

            let pic = spawn;
            add child pic to tile;
            add UiNode(box: uiCentred(float2(t.tileW - 12.0, imgH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 0u, flags: UiFlagHidden) to pic;
            add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(6.0, 6.0), flags: 1u, pad: 0.0) to pic;
            add UiImage(surface: gridNone(), tint: float4(1.0, 1.0, 1.0, 1.0), radius: 6.0) to pic;
            add Target(FinalFrame) to pic;
            add DrawOrder(3u) to pic;
            ui2d_grid_state.pics[i] = pic;

            let cap = spawn;
            add child cap to tile;
            add UiNode(box: uiCentred(float2(t.tileW - 12.0, lineH)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: 0u, flags: UiFlagHidden) to cap;
            add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 0.0), inset: float2(6.0, t.tileH - 6.0 - lineH), flags: 1u, pad: 0.0) to cap;
            add RichText(first: GridBytesAt + i * GridBytesSlot, count: 0u, size: GridCaptionSize, spacing: 1.0, colour: uiColour(UiThemeText), align: 1u) to cap;
            add RichState() to cap;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to cap;
            add Target(FinalFrame) to cap;
            add DrawOrder(4u) to cap;
            ui2d_grid_state.caps[i] = cap;
        }
    }

    uint cols = gridCols(t);
    uint rowsVis = gridRows(t);
    uint items = min(t.itemCount, GridMaxItems);
    uint stride = t.tileH + t.gap;
    float rowStride = max(stride, 1.0);
    uint totalRows = items == 0u ? 0u : (items + cols - 1u) / cols;
    uint maxFirst = totalRows > rowsVis ? totalRows - rowsVis : 0u;
    uint input = input_ingest.state[0];
    if (input != 0u && has<Pointer>(input - 1u)) {
        Pointer p = get<Pointer>(input - 1u);
        bool inside = p.at.x >= t.at.x && p.at.x < t.at.x + t.size.x && p.at.y >= t.at.y && p.at.y < t.at.y + t.size.y;
        if (inside && p.wheel != 0)
            t.scroll -= float(p.wheel) * rowStride * 2.0;
    }
    t.scroll = clamp(t.scroll, 0.0, float(maxFirst) * rowStride);
    t.scroll = floor(t.scroll / rowStride + 0.5) * rowStride;
    t.scroll = clamp(t.scroll, 0.0, float(maxFirst) * rowStride);

    uint scrollKey = uint(round(t.scroll / rowStride));
    uint geom = gridHash(t);
    bool itemsChanged = ui2d_grid_state.seen[0] != items || ui2d_grid_state.seen[1] != t.revision;
    bool windowChanged = ui2d_grid_state.seen[2] != scrollKey || ui2d_grid_state.seen[3] != geom;
    if (itemsChanged) {
        ui2d_grid_state.seen[0] = items;
        ui2d_grid_state.seen[1] = t.revision;
        ui2d_grid_state.state[GridStGather] = 1u;
        ui2d_grid_state.state[GridStBind] = 1u;
        uiGridSel[0] = 0u;
        uiGridSel[1] = 0u;
        uiGridSel[5] = 0u;
    }
    if (windowChanged) {
        ui2d_grid_state.seen[2] = scrollKey;
        ui2d_grid_state.seen[3] = geom;
        ui2d_grid_state.state[GridStBind] = 1u;
    }
}

system ui2d_grid_gather
    after ui2d_grid_config
    when ui2d_grid_state.state[GridStGather] != 0u
    each entity e (in GridItem g, in GridThumb th)
{
    uint k = g.id;
    if (k >= GridMaxItems) return;
    ui2d_grid_state.gatheredEnt[k] = e;
    ui2d_grid_state.gatheredId[k] = k;
    ui2d_grid_state.gatheredArt[k] = th.target;
}

system ui2d_grid_bind
    after ui2d_grid_gather
    when ui2d_grid_state.state[GridStBind] != 0u
    each i < GridMaxTiles
{
    if (ui2d_grid_state.state[GridStBuilt] == 0u) return;
    Entity ge = ui2d_grid_state.gridE[0];
    if (!has<GridRoot>(ge)) return;
    GridRoot t = get<GridRoot>(ge);
    uint cols = gridCols(t);
    uint rowsVis = gridRows(t);
    uint visible = cols * rowsVis;
    uint items = min(t.itemCount, GridMaxItems);
    uint rowStride = max(t.tileH + t.gap, 1.0);
    uint firstRow = uint(max(0.0, round(t.scroll / rowStride)));
    uint totalRows = items == 0u ? 0u : (items + cols - 1u) / cols;
    uint maxFirst = totalRows > rowsVis ? totalRows - rowsVis : 0u;
    firstRow = min(firstRow, maxFirst);
    uint col = i % cols;
    uint row = i / cols;
    uint itemIndex = (firstRow + row) * cols + col;
    bool active = i < visible && itemIndex < items;
    float lineH = gridLineHeight(GridCaptionSize);
    Entity tile = ui2d_grid_state.tiles[i];
    Entity pic = ui2d_grid_state.pics[i];
    Entity cap = ui2d_grid_state.caps[i];
    UiNode* tn = at<UiNode>(tile);
    if (active) {
        float x = -t.size.x * 0.5 + float(col) * (t.tileW + t.gap) + t.tileW * 0.5;
        float y = -t.size.y * 0.5 + float(row) * (t.tileH + t.gap) + t.tileH * 0.5;
        tn->flags = UiFlagTakesInput;
        tn->box = uiCentred(float2(t.tileW, t.tileH));
        tn->position = float2(x, y);
        GridCell* c = at<GridCell>(tile);
        c->index = itemIndex;
        c->itemId = ui2d_grid_state.gatheredId[itemIndex];
        c->item = ui2d_grid_state.gatheredEnt[itemIndex];
        Entity art = ui2d_grid_state.gatheredArt[itemIndex];
        float imgH = max(16.0, t.tileH - 12.0 - 4.0 - lineH - 6.0);
        at<UiNode>(pic)->flags = 0u;
        at<UiNode>(pic)->box = uiCentred(float2(t.tileW - 12.0, imgH));
        UiAnchor* pa = at<UiAnchor>(pic);
        pa->point = float2(0.0, 0.0);
        pa->pivot = float2(0.0, 0.0);
        pa->inset = float2(6.0, 6.0);
        at<UiImage>(pic)->surface = art;
        RichText* rt = at<RichText>(cap);
        uint* bytes = richBytes.slot(0u);
        uint at = GridBytesAt + i * GridBytesSlot;
        uint n = 0u;
        richPut(bytes, at + n++, 84u); richPut(bytes, at + n++, 105u);
        richPut(bytes, at + n++, 108u); richPut(bytes, at + n++, 101u); richPut(bytes, at + n++, 32u);
        n += uiRichUint(bytes, at + n, c->itemId + 1u, 3u);
        rt->count = n;
        at<UiNode>(cap)->flags = 0u;
        at<UiNode>(cap)->box = uiCentred(float2(t.tileW - 12.0, lineH));
        UiAnchor* ca = at<UiAnchor>(cap);
        ca->point = float2(0.0, 0.0);
        ca->pivot = float2(0.0, 0.0);
        ca->inset = float2(6.0, t.tileH - 6.0 - lineH);
    } else {
        tn->flags = UiFlagHidden;
        at<GridCell>(tile)->index = 0xFFFFFFFFu;
        at<UiNode>(pic)->flags = UiFlagHidden;
        at<UiNode>(cap)->flags = UiFlagHidden;
        at<RichText>(cap)->count = 0u;
    }
    if (i == 0u) {
        ui2d_grid_state.state[GridStGather] = 0u;
        ui2d_grid_state.state[GridStBind] = 0u;
    }
}

// ── Selection and drag ──────────────────────────────────────────────────────
system ui2d_grid_sel_click each event c of UiClick
{
    if ((c.button & 1u) == 0u) return;
    Entity t = c.target;
    if (!has<GridCell>(t)) return;
    GridCell cell = get<GridCell>(t);
    if (cell.index == 0xFFFFFFFFu) return;
    uint kind = 1u;
    if ((c.mods & UiModShift) != 0u) kind = 2u;
    else if ((c.mods & UiModCtrl) != 0u) kind = 3u;
    uiGridSel[2] = kind;
    uiGridSel[3] = cell.index;
    uiGridSel[4] = 1u;
    uiGridPending[0] = ui2d_grid_state.gridE[0].id;
    uiGridPending[1] = t.id;
    uiGridPending[2] = cell.item.id;
}

system ui2d_grid_sel_apply
    after ui2d_grid_sel_click
    once
{
    if (uiGridSel[4] == 0u) return;
    uint kind = uiGridSel[2];
    uint idx = uiGridSel[3];
    uint count = uiGridSel[0];
    if (kind == 1u) {
        uiGridSelRuns[0] = uint2(idx, idx);
        count = 1u;
        uiGridSel[1] = idx;
    } else if (kind == 2u) {
        uint a = uiGridSel[1];
        uiGridSelRuns[0] = uint2(min(a, idx), max(a, idx));
        count = 1u;
    } else {
        bool found = false;
        for (uint i = 0u; i < count; i++) {
            uint2 run = uiGridSelRuns[i];
            if (idx < run.x || idx > run.y) continue;
            found = true;
            if (run.x == run.y) {
                for (uint k = i + 1u; k < count; k++) uiGridSelRuns[k - 1u] = uiGridSelRuns[k];
                count--;
            } else if (idx == run.x) {
                uiGridSelRuns[i] = uint2(run.x + 1u, run.y);
            } else if (idx == run.y) {
                uiGridSelRuns[i] = uint2(run.x, run.y - 1u);
            } else if (count < 64u) {
                uiGridSelRuns[i] = uint2(run.x, idx - 1u);
                uiGridSelRuns[count] = uint2(idx + 1u, run.y);
                count++;
            }
            break;
        }
        if (!found && count < 64u) {
            uiGridSelRuns[count] = uint2(idx, idx);
            count++;
        }
        uiGridSel[1] = idx;
    }
    uiGridSel[0] = count;
    uint total = 0u;
    for (uint i = 0u; i < count; i++) {
        uint2 run = uiGridSelRuns[i];
        total += run.y - run.x + 1u;
    }
    uiGridSel[5] = total;
    Entity gridE = entityOf(uiGridPending[0]);
    Entity itemE = entityOf(uiGridPending[2]);
    if (itemE.id == 0xFFFFFFFFu && idx < GridMaxItems) itemE = ui2d_grid_state.gatheredEnt[idx];
    emit GridSelect(grid: gridE, item: itemE, index: idx, kind: kind, count: total);
    uiGridSel[4] = 0u;
}

// A held tile whose pointer moved past the threshold reports a drag start once.
system ui2d_grid_drag
    after ui2d_widget_apply, ui2d_grid_bind, ui2d_grid_sel_apply, input_ingest
    each entity e (inout GridCell c, in UiNode n)
{
    uint input = input_ingest.state[0];
    bool hasPtr = input != 0u && has<Pointer>(input - 1u);
    float2 at = hasPtr ? get<Pointer>(input - 1u).at : float2(0.0, 0.0);
    if (!has<UiPressed>(e) || (n.flags & UiFlagHidden) != 0u || c.index == 0xFFFFFFFFu) {
        c.hold = 0u;
        c.dragged = 0u;
        return;
    }
    if (c.hold == 0u) {
        c.hold = 1u;
        c.dragged = 0u;
        c.pressAt = at;
        return;
    }
    if (c.dragged == 0u && hasPtr) {
        float2 d = at - c.pressAt;
        if (dot(d, d) > 16.0) {
            c.dragged = 1u;
            Entity gridE = ui2d_grid_state.gridE[0];
            emit GridDragStart(grid: gridE, item: c.item, index: c.index, at: at);
        }
    }
}

// Every colour is the theme's (ui.ui2d_theme): the grid's well, and its tiles as controls (lit while selected), their
// captions' words to match.
system ui2d_grid_ground
    after ui2d_theme_take
    once
{
    if (ui2d_grid_state.state[GridStBuilt] == 0u) return;
    at<UiFill>(ui2d_grid_state.root[0])->colour = uiColour(UiThemeInset);
}

system ui2d_grid_paint
    after ui2d_widget_apply, ui2d_grid_sel_apply, ui2d_grid_bind, ui2d_theme_take
    each entity e (in GridCell c, inout UiFill f)
{
    bool selected = false;
    uint count = uiGridSel[0];
    for (uint i = 0u; i < count; i++) {
        uint2 run = uiGridSelRuns[i];
        if (c.index >= run.x && c.index <= run.y) { selected = true; break; }
    }
    f.colour = uiControlColour(has<UiPressed>(e), has<UiHovered>(e), selected, true);
    Entity cap = childAt(e, 1u);
    if (has<RichText>(cap)) at<RichText>(cap)->colour = uiControlTextColour(selected, true);
}
