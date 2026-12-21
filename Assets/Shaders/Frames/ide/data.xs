module ide.data;
using engine.text as text;
using ui.ui2d as ui;
using ui.table as table;
using ui.theme;
using ide.events;
using ide.components;

// The DATA panel (Docs/engine.md §1.4): watched buffers, events, relations, components, tags, and images, one tab each.
// The host sends a page of rows in `ideDataColumns`, `ideDataWords`, `ideDataLit`, `ideDataLine`, and `ideDataAt`, and this
// panel reports what it wants in `ideDataQuery`. Supports START/◀/▶/END paging, HEX, BEFORE, PLOT (line graph of a column
// cycled with FIELD), and image view controls (RGBA/R/G/B/A/FALSE, AUTO, FIT/x2/x4, ◀/▶ for pools) over HostPlace(DataPanel).

const uint DataPanelPlace = 5;
const uint MaxTabs = 8, MaxWords = 65536, MaxLit = 2048;
const uint TabChosen = 1;
const uint PageImage = 1, PageNone = 2, PageBefore = 4;

// Panel-local control verbs (above PanelOwnVerbs so ide.requests never sends them to the host).
const uint ActStart = 100, ActBack = 101, ActOn = 102, ActEnd = 103, ActHex = 104,
    ActPlot = 105, ActField = 106, ActBefore = 107,
    ActRgba = 110, ActR = 111, ActG = 112, ActB = 113, ActA = 114, ActFalse = 115,
    ActAuto = 116, ActFit = 117, ActZoom2 = 118, ActZoom4 = 119;

public struct DataTab { uint4 name0; uint4 name1; uint flags; uint pad0; uint pad1; uint pad2; };

/// (page number, columns, words per row, rows), (first row, total rows, Page* flags, tab count),
/// (summary char count, image count, watch identity, 0).
inbox uint4 ideDataAt[3];
inbox DataTab ideDataTabs[8];
inbox table.TableColumn ideDataColumns[64];
inbox uint ideDataWords[65536];
inbox uint ideDataLit[2048];
inbox uint4 ideDataLine[8];

/// (last page taken + 1, 1 while visible, top row, rows that fit),
/// (image channel 0..5, zoom 0/2/4, auto range 0/1, plot | (before << 1)).
outbox uint4 ideDataQuery[2];

component TabButton { uint index; uint close; }
component LocalButton { uint action; }

public singleton DataPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton TabBar : ui.Row { ui.Hidden; ui.Box(float2(0, 0), 4); ui.Stack(ui.Horizontal, 4, 0.5); ui.Style(ThemeSurface, ThemeText, 0); }
singleton TableBar : ui.Row { ui.Box(float2(0, 0), 4); ui.Stack(ui.Horizontal, 4, 0.5); ui.Style(ThemeSurface, ThemeText, 0); }
singleton ImageBar : ui.Row { ui.Hidden; ui.Box(float2(0, 0), 4); ui.Stack(ui.Horizontal, 4, 0.5); ui.Style(ThemeSurface, ThemeText, 0); }
singleton TableLine : ui.Label { ui.Grow(1); ui.ClipText; ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 12); }
singleton ImageLine : ui.Label { ui.Grow(1); ui.ClipText; ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 12); }
singleton Rule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton TableHost : ui.Column { ui.Hidden; ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton PlotBox : ui.Widget { ui.Hidden; ui.Grow(1); ui.CustomDraw; ui.Style(ThemeInset, ThemeText, 0); }
singleton ImageSlot : ui.Widget { ui.Hidden; HostPlace(DataPanelPlace); ui.Grow(1); }

prefab SmallButton : ui.Button { ui.Box(float2(0, 22), 6); ui.Style(ThemeClear, ThemeText, 4); text.Text(size: 12, align: text.TextCentre); }

singleton DataState {
    Entity table;
    uint sent;
    uint copy;
    uint watchId;
    uint hex;
    uint plot;
    uint fieldIndex;
    uint before;
    uint channel;
    uint zoom;
    uint autoRange;
    float plotMin;
    float plotMax;
}

void Start()
{
    cmd.AddChild(DataPanel, TabBar);
    cmd.AddChild(DataPanel, TableBar);
    cmd.AddChild(DataPanel, ImageBar);
    cmd.AddChild(DataPanel, Rule);
    cmd.AddChild(DataPanel, TableHost);
    cmd.AddChild(DataPanel, PlotBox);
    cmd.AddChild(DataPanel, ImageSlot);

    for (uint i = 0; i < MaxTabs; i++) {
        cmd.SpawnChild(TabBar, SmallButton, TabButton(i, 0), Asks(DataPick, float(i + 1)), ui.Hidden, ui.buttonText("", 12));
        cmd.SpawnChild(TabBar, SmallButton, TabButton(i, 1), Asks(DataClose, float(i + 1)), ui.Hidden, ui.buttonText("x", 12));
    }

    addLocal(TableBar, ActStart, "START");
    addLocal(TableBar, ActBack, "<");
    addLocal(TableBar, ActOn, ">");
    addLocal(TableBar, ActEnd, "END");
    cmd.AddChild(TableBar, TableLine);
    addLocal(TableBar, ActBefore, "BEFORE");
    addLocal(TableBar, ActHex, "HEX");
    addLocal(TableBar, ActPlot, "PLOT");
    addLocal(TableBar, ActField, "FIELD");

    cmd.SpawnChild(ImageBar, SmallButton, Asks(DataTurn, -1), ui.buttonText("<", 12));
    cmd.SpawnChild(ImageBar, SmallButton, Asks(DataTurn, 1), ui.buttonText(">", 12));
    cmd.AddChild(ImageBar, ImageLine);
    addLocal(ImageBar, ActRgba, "RGBA");
    addLocal(ImageBar, ActR, "R");
    addLocal(ImageBar, ActG, "G");
    addLocal(ImageBar, ActB, "B");
    addLocal(ImageBar, ActA, "A");
    addLocal(ImageBar, ActFalse, "FALSE");
    addLocal(ImageBar, ActAuto, "AUTO");
    addLocal(ImageBar, ActFit, "FIT");
    addLocal(ImageBar, ActZoom2, "x2");
    addLocal(ImageBar, ActZoom4, "x4");

    DataState.table = table.addTable(TableHost, 20, 12);
}

void addLocal(Entity parent, uint action, Characters words)
{
    cmd.SpawnChild(parent, SmallButton, LocalButton(action), ui.buttonText(words, 12));
}

uint plottedCol(uint cols) { return cols > 1 ? 1 + DataState.fieldIndex % (cols - 1) : 0; }

/// Copies a new data page into ui.table. Call it before table.Update.
public void TakeData()
{
    TakeHeader();
    if (DataState.copy != 0) { CopyPage(); ApplyPage(); }
    if (DataState.plot != 0) ComputePlotRange();
}

/// Handles local toolbar buttons (paging, HEX, PLOT, FIELD, BEFORE, image controls). Call it after ui.HandleInput.
public void HandleInput() { HearLocalButtons(); }

/// Updates tab bars, summaries, visibility and writes ideDataQuery. Call it before ui.Layout.
public void Update() { UpdateTabs(); UpdateBars(); UpdateLocalButtons(); UpdateBody(); Acknowledge(); }

void TakeHeader()
{
    DataState.copy = 0;
    if (ideDataAt.count < 3) return;
    uint4 page = ideDataAt[0];
    uint wordsCount = min(page.z * page.w, MaxWords);
    if (page.x + 1 == DataState.sent || ideDataColumns.count < page.y || ideDataWords.count < wordsCount) return;
    DataState.sent = page.x + 1;
    DataState.copy = 1;
}

[Threads(65536)]
void CopyPage(uint slot)
{
    if (slot < ideDataWords.count) table.setWord(slot, ideDataWords[slot]);
    if (slot < MaxLit) table.setLit(slot, slot < ideDataLit.count ? ideDataLit[slot] : 0);
    if (slot < table.MaxCols && slot < ideDataColumns.count) table.setColumn(slot, ideDataColumns[slot]);
}

void ApplyPage()
{
    uint4 page = ideDataAt[0], at = ideDataAt[1], meta = ideDataAt[2];
    if (DataState.watchId != meta.z) {
        DataState.watchId = meta.z;
        DataState.fieldIndex = 0;
        table.scrollTo(DataState.table, 0);
        table.scrollAcross(DataState.table, 0);
    }
    table.setData(DataState.table, page.y, page.z, page.w, at.x, at.y, DataState.hex != 0);
}

void ComputePlotRange()
{
    table.TableView t = get<table.TableView>(DataState.table);
    if (t.cols == 0 || t.rowCount == 0) { DataState.plotMin = 0; DataState.plotMax = 1; return; }
    table.TableColumn c = table.columnOf(plottedCol(t.cols));
    float lo = 3.4e38, hi = -3.4e38;
    for (uint r = 0; r < min(t.rowCount, 4096); r++) {
        uint w = table.wordAt(r * t.stride + c.word);
        float v = c.kind == table.KindFloat ? asfloat(w) : c.kind == table.KindInt ? float(asint(w)) : float(w);
        if (isnan(v) || isinf(v)) continue;
        lo = min(lo, v);
        hi = max(hi, v);
    }
    DataState.plotMin = lo <= hi ? lo : 0;
    DataState.plotMax = lo <= hi ? hi : 1;
}

void HearLocalButtons()
{
    Entity clicked = ui.PointerState.clicked;
    if ((ui.PointerState.buttons & 1) == 0 || !has<LocalButton>(clicked)) return;
    uint act = get<LocalButton>(clicked).action;
    uint total = get<table.TableView>(DataState.table).total;
    uint top = table.topRow(DataState.table), fits = max(table.visibleRows(DataState.table), 1);
    if (act == ActStart) table.scrollTo(DataState.table, 0);
    else if (act == ActBack) table.scrollTo(DataState.table, top - min(top, fits));
    else if (act == ActOn) table.scrollTo(DataState.table, top + fits);
    else if (act == ActEnd) table.scrollTo(DataState.table, total > fits ? total - fits : 0);
    else if (act == ActHex) { DataState.hex = 1 - DataState.hex; at<table.TableView>(DataState.table)->hex = DataState.hex; }
    else if (act == ActPlot) DataState.plot = 1 - DataState.plot;
    else if (act == ActBefore) DataState.before = 1 - DataState.before;
    else if (act == ActField) DataState.fieldIndex++;
    else if (act >= ActRgba && act <= ActFalse) DataState.channel = act - ActRgba;
    else if (act == ActAuto) DataState.autoRange = 1 - DataState.autoRange;
    else if (act == ActFit) DataState.zoom = 0;
    else if (act == ActZoom2) DataState.zoom = 2;
    else if (act == ActZoom4) DataState.zoom = 4;
}

void UpdateTabs(Entity e, in TabButton b)
{
    uint tabCount = ideDataAt.count >= 3 ? min(ideDataAt[1].w, MaxTabs) : 0;
    bool show = b.index < tabCount && b.index < ideDataTabs.count;
    cmd.Set(e, ui.Hidden, !show);
    if (!show) return;
    DataTab tab = ideDataTabs[b.index];
    bool lit = (tab.flags & TabChosen) != 0;
    cmd.Set(e, ui.Selected, lit && b.close == 0);
    if (b.close != 0) return;
    text.Text* t = at<text.Text>(e);
    text.textClear(*t);
    addPacked(*t, tab.name0);
    addPacked(*t, tab.name1);
}

void UpdateBars()
{
    uint4 at = ideDataAt.count >= 3 ? ideDataAt[1] : uint4(0, 0, PageNone, 0);
    uint4 meta = ideDataAt.count >= 3 ? ideDataAt[2] : uint4(0);
    bool image = (at.z & PageImage) != 0, none = (at.z & PageNone) != 0;
    cmd.Set(TabBar, ui.Hidden, at.w == 0);
    cmd.Set(TableBar, ui.Hidden, image);
    cmd.Set(ImageBar, ui.Hidden, !image);

    for (uint b = 0; b < 2; b++) {
        text.Text* t = at<text.Text>(b == 0 ? TableLine : ImageLine);
        text.textClear(*t);
        uint len = min(meta.x, text.MaxTextChars);
        for (uint i = 0; i < len && (i >> 4) < ideDataLine.count; i++) {
            uint4 q = ideDataLine[i >> 4];
            text.textAddChar(*t, (q[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF);
        }
        t->colour = Theme.colours[none ? ThemeTextDim : ThemeTextMuted];
    }
}

void UpdateLocalButtons(Entity e, in LocalButton lb)
{
    uint4 at = ideDataAt.count >= 3 ? ideDataAt[1] : uint4(0, 0, PageNone, 0);
    bool image = (at.z & PageImage) != 0, none = (at.z & PageNone) != 0;
    bool plot = !image && !none && DataState.plot != 0;
    uint act = lb.action;
    bool show = !none && (act != ActField || plot) && (act != ActBefore || (at.z & PageBefore) != 0);
    bool lit = (act == ActHex && DataState.hex != 0)
        || (act == ActPlot && DataState.plot != 0)
        || (act == ActBefore && DataState.before != 0)
        || (act >= ActRgba && act <= ActFalse && DataState.channel == act - ActRgba)
        || (act == ActAuto && DataState.autoRange != 0)
        || (act == ActFit && DataState.zoom == 0)
        || (act == ActZoom2 && DataState.zoom == 2)
        || (act == ActZoom4 && DataState.zoom == 4);
    cmd.Set(e, ui.Hidden, !show);
    cmd.Set(e, ui.Selected, lit);
    if (act == ActField && plot) {
        uint cols = get<table.TableView>(DataState.table).cols;
        table.TableColumn c = table.columnOf(plottedCol(cols));
        text.Text* t = at<text.Text>(e);
        text.textClear(*t);
        addPacked(*t, c.name0);
        addPacked(*t, c.name1);
    }
}

void UpdateBody()
{
    uint4 at = ideDataAt.count >= 3 ? ideDataAt[1] : uint4(0, 0, PageNone, 0);
    bool image = (at.z & PageImage) != 0, none = (at.z & PageNone) != 0;
    bool plot = !image && !none && DataState.plot != 0;
    cmd.Set(TableHost, ui.Hidden, none || image || plot);
    cmd.Set(PlotBox, ui.Hidden, !plot);
    cmd.Set(ImageSlot, ui.Hidden, !image);
}

void Acknowledge()
{
    bool shows = get<ui.Box>(DataPanel).order != 0;
    ideDataQuery[0] = uint4(DataState.sent, shows ? 1 : 0, table.topRow(DataState.table), table.visibleRows(DataState.table));
    ideDataQuery[1] = uint4(DataState.channel, DataState.zoom, DataState.autoRange, DataState.plot | (DataState.before << 1));
}

float plotValue(table.TableView t, table.TableColumn c, uint r)
{
    uint w = table.wordAt(r * t.stride + c.word);
    return c.kind == table.KindFloat ? asfloat(w) : c.kind == table.KindInt ? float(asint(w)) : float(w);
}

colour PlotLook(PlotBox, in ui.Box b, Pixel px)
{
    float4 bg = Theme.colours[ThemeInset];
    table.TableView t = get<table.TableView>(DataState.table);
    uint n = min(t.rowCount, 4096);
    if (n < 1 || t.cols == 0) return bg;
    table.TableColumn c = table.columnOf(plottedCol(t.cols));
    float lo = DataState.plotMin, hi = DataState.plotMax;
    float span = hi > lo ? hi - lo : 1;
    float2 size = max(b.rect.zw, float2(1, 1));
    float2 p = px.local + size * 0.5;
    float inset = 8;
    float wide = max(size.x - 2 * inset, 1), tall = max(size.y - 2 * inset, 1);
    float x = (p.x - inset) / wide * float(max(n - 1, 1));
    uint i = uint(clamp(floor(x), 0, float(n - 1)));
    float d = 1e9;
    for (uint k = i - min(i, 1); k <= min(i + 1, n - 1); k++) {
        uint j = min(k + 1, n - 1);
        float2 a = float2(inset + wide * float(k) / float(max(n - 1, 1)), inset + tall * (1 - (plotValue(t, c, k) - lo) / span));
        float2 bPt = float2(inset + wide * float(j) / float(max(n - 1, 1)), inset + tall * (1 - (plotValue(t, c, j) - lo) / span));
        float2 ab = bPt - a;
        float h = clamp(dot(p - a, ab) / max(dot(ab, ab), 1e-6), 0, 1);
        d = min(d, length(p - a - ab * h));
    }
    float ink = 1 - smoothstep(0.75, 1.75, d);
    return lerp(bg, Theme.colours[ThemeAccent], ink);
}

void addPacked(inout text.Text t, uint4 q)
{
    for (uint i = 0; i < 16; i++) {
        uint c = (q[i >> 2] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}
