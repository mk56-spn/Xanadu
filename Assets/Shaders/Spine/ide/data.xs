module ide.data;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_click;
use ui.ui2d_theme;
use ui.ui2d_table;
use ide.requests;
use ide.words;
use ide.layout;

// The DATA panel (Docs/engine.md §2 item 1): what is watched (RESOURCES' ○, INSPECT's WATCH), a tab each, in the DATA
// tab of the IDE's dock. The host reads the watched list, pool, event, relation, component or tag back from the shown
// game's world (or a canvas stack's watch window) and sends a page of its rows here: their columns (`ideDataColumns`,
// typed for ui.ui2d_table), their words (`ideDataWords`), which changed (`ideDataLit`), and the line saying what they are
// (`ideDataLine`: the row type, how many rows, their bytes, live or the held frame). The rows show in the table, paged:
// the scroll runs over every row, and the panel says where it is (`ideDataQuery`) so the host sends the page around it.
// START, ◀, ▶ and END move by what fits; the wheel by rows, with Shift by columns; HEX shows integers in hexadecimal; BEFORE shows
// the rows as they were before the node a paused frame stopped at; PLOT draws the page's
// rows of a column (FIELD steps through them) as a line. A watched image shows in the host's image view, drawn in this
// panel's slot (IdeSlotData), with its channel, range and zoom chosen here; ◀ ▶ step through a Surface pool's images.
// A tab picked or closed (×) is asked of the host (IdeRequestDataPick, IdeRequestDataClose, with the tab's place + 1).

const uint IdeDataRank = 3u;
public const uint IdeDataTabs = 8u;
/// Words a page holds, and the lit bits of its rows.
public const uint IdeDataMostWords = 65536u;

/// A tab: its name (32 characters, four a uint), IdeDataTab* flags.
public struct IdeDataTab {
    uint4 name0;
    uint4 name1;
    uint flags;
    uint pad0;
    uint pad1;
    uint pad2;
};
/// The tab in front; an image's tab.
public const uint IdeDataChosen = 1u, IdeDataImage = 2u;

/// The page: (its number, columns, words a row, rows), (the place of its first row, rows in all, IdeDataPage*, tabs),
/// (the line's characters, an image's count of images, a number for what is watched: another starts at its first row, 0).
inbox uint4 ideDataAt[3];
inbox IdeDataTab ideDataTabs[8];
inbox TableColumn ideDataColumns[64];
inbox uint ideDataWords[65536];
inbox uint ideDataLit[2048];
inbox uint4 ideDataLine[8];
/// What is watched is an image; nothing is; its rows can be shown as before the node the frame stopped at (BEFORE).
public const uint IdeDataPageImage = 1u, IdeDataPageNone = 2u, IdeDataPageBefore = 4u;

/// What the panel wants: (the number of the page last taken + 1, 1 while it shows, the row at the top, rows that fit),
/// (the image's channel 0 RGBA, 1–4 R G B A, 5 false colour; its zoom 0 fit, 2, 4; 1 auto range; 1 while PLOT shows | 2 while BEFORE is on).
outbox uint4 ideDataQuery[2];

/// The panel's own presses (Asks verbs it keeps: ide_requests_clicked doesn't send them).
public const uint IdeDataStart = 64u, IdeDataBack = 65u, IdeDataOn = 66u, IdeDataEnd = 67u, IdeDataHex = 68u,
    IdeDataPlot = 69u, IdeDataField = 70u, IdeDataRgba = 71u, IdeDataFalse = 76u, IdeDataAuto = 77u, IdeDataFit = 78u,
    IdeDataZoom2 = 79u, IdeDataZoom4 = 80u, IdeDataBefore = 81u, IdeDataButtons = 18u;
/// The plot's line.
public tag IdeDataPlotLine;

const uint4 IdeTextBefore = uint4(0x4F464542u, 0x00004552u, 0u, 0u);   // "BEFORE"
const uint4 IdeTextX = uint4(0x00000078u, 0u, 0u, 0u);

uint4 ideDataText(uint verb)
{
    if (verb == IdeDataStart) return uint4(0x52415453u, 0x00000054u, 0u, 0u);
    if (verb == IdeDataEnd) return uint4(0x00444E45u, 0u, 0u, 0u);
    if (verb == IdeDataHex) return uint4(0x00584548u, 0u, 0u, 0u);
    if (verb == IdeDataPlot) return uint4(0x544F4C50u, 0u, 0u, 0u);
    if (verb == IdeDataBefore) return IdeTextBefore;
    if (verb == IdeDataRgba) return uint4(0x41424752u, 0u, 0u, 0u);
    if (verb == IdeDataRgba + 1u) return uint4(0x00000052u, 0u, 0u, 0u);
    if (verb == IdeDataRgba + 2u) return uint4(0x00000047u, 0u, 0u, 0u);
    if (verb == IdeDataRgba + 3u) return uint4(0x00000042u, 0u, 0u, 0u);
    if (verb == IdeDataRgba + 4u) return uint4(0x00000041u, 0u, 0u, 0u);
    if (verb == IdeDataFalse) return uint4(0x534C4146u, 0x00000045u, 0u, 0u);
    if (verb == IdeDataAuto) return uint4(0x4F545541u, 0u, 0u, 0u);
    if (verb == IdeDataFit) return uint4(0x00544946u, 0u, 0u, 0u);
    if (verb == IdeDataZoom2) return uint4(0x00007832u, 0u, 0u, 0u);
    if (verb == IdeDataZoom4) return uint4(0x00007834u, 0u, 0u, 0u);
    return uint4(0u, 0u, 0u, 0u);
}

/// The bars' parts in order, (bar, verb, glyph, what with as asuint): each tab's name and ×, the table's moves, its line
/// (verb 0) and looks, the image's ◀ ▶, its line and looks.
uint4 ideDataPart(uint k)
{
    if (k < 2u * IdeDataTabs) return uint4(0u, (k & 1u) == 0u ? IdeRequestDataPick : IdeRequestDataClose, UiGlyphNone, asuint(float(k / 2u + 1u)));
    k -= 2u * IdeDataTabs;
    if (k < 4u) return uint4(1u, IdeDataStart + k, k == 1u ? UiGlyphChevronLeft : k == 2u ? UiGlyphChevronRight : UiGlyphNone, 0u);
    if (k == 4u) return uint4(1u, 0u, 0u, 0u);
    if (k == 5u) return uint4(1u, IdeDataBefore, UiGlyphNone, 0u);
    if (k < 9u) return uint4(1u, IdeDataHex + (k - 6u), UiGlyphNone, 0u);
    if (k < 11u) return uint4(2u, IdeRequestDataTurn, k == 9u ? UiGlyphChevronLeft : UiGlyphChevronRight, asuint(k == 9u ? -1.0 : 1.0));
    if (k == 11u) return uint4(2u, 0u, 0u, 0u);
    return uint4(2u, IdeDataRgba + (k - 12u), UiGlyphNone, 0u);
}
const uint IdeDataParts = 38u;   // 2 * IdeDataTabs + 9 + 13

/// The column PLOT draws of `cols`, FIELD pressed `at` times: never the first, the row's number, unless it is alone.
uint ideDataPlotted(uint cols, uint at) { return cols > 1u ? 1u + at % (cols - 1u) : 0u; }

// The panel, once, in the DATA tab: the tabs, the table's bar and the image's, then the table, the plot or the image.
system ide_data_build
    after ide_layout_build
    once
{
    list Entity panel[1];
    list Entity bars[3];      // the tabs, the table's bar, the image's bar
    list Entity line[2];      // the line's words on the table's bar, on the image's
    list Entity body[5];      // the table, the plot, the image's slot, the rule, the plot's line
    list uint built[1];
    list uint sent[1];        // the number of the page last taken + 1
    list uint copy[1];        // 1 the frame a new one is copied in
    list uint looks[6];       // HEX, PLOT, FIELD's presses, 1 while the panel showed last frame, BEFORE, what was watched
    list uint image[3];       // its channel, zoom, auto range
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;
    image[0] = 0u; image[1] = 0u; image[2] = 0u;

    Entity tab = ide_layout_build.tabs[IdeSlotData];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    panel[0] = root;

    for (uint b = 0u; b < 3u; b++) {
        let bar = spawn;
        add child bar to root;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank, flags: 0u) to bar;
        add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
            padding: 4.0, spacing: 4.0, rowSpacing: 0.0, skew: 0.0) to bar;
        bars[b] = bar;
    }
    for (uint k = 0u; k < IdeDataParts; k++) {
        uint4 part = ideDataPart(k);
        Entity bar = bars[part.x];
        if (part.y == 0u) {
            let label = spawn;
            add child label to bar;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank, flags: 0u) to label;
            add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to label;
            add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextDim)) to label;
            add DrawOrder(23u) to label;
            line[part.x - 1u] = label;
            continue;
        }
        let button = spawn;
        add child button to bar;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank + 1u, flags: UiFlagTakesInput) to button;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
        add UiTakesInput to button;
        add Requests(verb: part.y) to button;
        if (part.w != 0u) add RequestsWith(value: asfloat(part.w)) to button;
        add DrawOrder(22u) to button;
        let words = spawn;
        add child words to button;
        if (part.z != UiGlyphNone) {
            add UiNode(box: uiCentred(float2(UiRowHeight, UiRowHeight - 4.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
            add UiGlyph(kind: part.z, colour: uiColour(UiThemeText)) to words;
        } else {
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
            add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeText)) to words;
        }
        add DrawOrder(23u) to words;
    }

    let rule = spawn;
    add child rule to root;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add DrawOrder(22u) to rule;
    body[3] = rule;

    let table = spawn;
    add child table to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank, flags: UiFlagTakesInput | UiFlagClips) to table;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 4.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to table;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to table;
    add UiTakesInput to table;
    add TableRoot(cols: 0u, stride: 1u, rowCount: 0u, first: 0u, total: 0u, rowHeight: 20.0, em: UiEmCaption, sortCol: TableNoSort,
        sortAsc: 1u, revision: 0u, flags: 0u, order: 22u) to table;
    body[0] = table;

    let plot = spawn;
    add child plot to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank, flags: UiFlagHidden) to plot;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to plot;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to plot;
    add UiFill(colour: uiColour(UiThemeInset), radius: 0.0) to plot;
    add DrawOrder(22u) to plot;
    let curve = spawn;
    add child curve to plot;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeDataRank + 1u, flags: 0u) to curve;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to curve;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to curve;
    add IdeDataPlotLine to curve;
    add DrawOrder(23u) to curve;
    body[4] = curve;
    body[1] = plot;

    let slot = spawn;
    add child slot to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to slot;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to slot;
    add IdeSlot(which: IdeSlotData) to slot;
    body[2] = slot;
}

// A new page: its columns and rows copied into the table's pools (after it is taken, so the table never shows a page
// half copied), then the table told.
system ide_data_take
    after ide_data_build
    once
{
    ide_data_build.copy[0] = 0u;
    if (ide_data_build.built[0] == 0u || ideDataAt.count < 3u) return;
    uint4 page = ideDataAt[0];
    uint words = min(page.z * page.w, IdeDataMostWords);
    if (page.x + 1u != ide_data_build.sent[0] && ideDataColumns.count >= page.y && ideDataWords.count >= words) {
        ide_data_build.sent[0] = page.x + 1u;
        ide_data_build.copy[0] = 1u;
    }
}

system ide_data_copy
    after ide_data_take
    when ide_data_build.copy[0] != 0u
    each slot < 65536
{
    if (slot < ideDataWords.count) tableWords[slot] = ideDataWords[slot];
    if (slot < 2048u) tableLit[slot] = slot < ideDataLit.count ? ideDataLit[slot] : 0u;
    if (slot < TableMaxCols && slot < ideDataColumns.count) tableColumns[slot] = ideDataColumns[slot];
}

system ide_data_bump
    after ide_data_copy
    once
{
    Entity table = ide_data_build.body[0];
    if (!has<TableRoot>(table)) return;
    bool shows = (get<UiNode>(ide_data_build.panel[0]).flags & UiFlagHidden) == 0u;
    // The dock hid the table's rows with the tab: shown again, they are bound again.
    bool again = shows && ide_data_build.looks[3] == 0u;
    ide_data_build.looks[3] = shows ? 1u : 0u;
    TableRoot* t = at<TableRoot>(table);
    uint flags = ide_data_build.looks[0] != 0u ? TableHex : 0u;
    again = again || t->flags != flags;
    t->flags = flags;
    if (ide_data_build.copy[0] == 0u) { if (again) t->revision = t->revision + 1u; return; }
    uint4 page = ideDataAt[0], at = ideDataAt[1];
    if (ide_data_build.looks[5] != ideDataAt[2].z) {
        ide_data_build.looks[5] = ideDataAt[2].z;
        ide_data_build.looks[2] = 0u;
        ui2dTableScrollTo(0u);
        ui2dTableScrollAcross(0u);
    }
    t->cols = min(page.y, TableMaxCols);
    t->stride = max(page.z, 1u);
    t->rowCount = page.w;
    t->first = at.x;
    t->total = at.y;
    t->revision = t->revision + 1u;
}

// The panel's own presses: the table's moves, HEX, PLOT and FIELD, the image's channel, range and zoom.
system ide_data_press
    after ide_data_bump
    each event c of UiClicked
{
    if (!has<Requests>(c.entity) || (c.buttons & 1u) == 0u) return;
    uint verb = get<Requests>(c.entity).verb;
    if (verb < IdeDataStart || verb >= IdeDataStart + IdeDataButtons) return;
    Entity table = ide_data_build.body[0];
    uint total = has<TableRoot>(table) ? get<TableRoot>(table).total : 0u;
    uint top = ui2dTableTop(), fits = max(ui2dTableFits(), 1u);
    if (verb == IdeDataStart) ui2dTableScrollTo(0u);
    else if (verb == IdeDataBack) ui2dTableScrollTo(top - min(top, fits));
    else if (verb == IdeDataOn) ui2dTableScrollTo(top + fits);
    else if (verb == IdeDataEnd) ui2dTableScrollTo(total > fits ? total - fits : 0u);
    else if (verb == IdeDataHex) ide_data_build.looks[0] = 1u - ide_data_build.looks[0];
    else if (verb == IdeDataPlot) ide_data_build.looks[1] = 1u - ide_data_build.looks[1];
    else if (verb == IdeDataBefore) ide_data_build.looks[4] = 1u - ide_data_build.looks[4];
    else if (verb == IdeDataField) ide_data_build.looks[2] = ide_data_build.looks[2] + 1u;
    else if (verb <= IdeDataFalse) ide_data_build.image[0] = verb - IdeDataRgba;
    else if (verb == IdeDataAuto) ide_data_build.image[2] = 1u - ide_data_build.image[2];
    else ide_data_build.image[1] = verb == IdeDataFit ? 0u : verb == IdeDataZoom2 ? 2u : 4u;
}

// What the panel wants of the host: the page around the rows shown, and how the image looks.
system ide_data_query
    after ide_data_press, ui2d_table_config
    once
{
    if (ide_data_build.built[0] == 0u) return;
    bool shows = (get<UiNode>(ide_data_build.panel[0]).flags & UiFlagHidden) == 0u;
    ideDataQuery[0] = uint4(ide_data_build.sent[0], shows ? 1u : 0u, ui2dTableTop(), ui2dTableFits());
    ideDataQuery[1] = uint4(ide_data_build.image[0], ide_data_build.image[1], ide_data_build.image[2],
        ide_data_build.looks[1] | (ide_data_build.looks[4] << 1u));
}

// The plot's range: the lowest and highest of the plotted column's first lane over the page.
system ide_data_range
    after ide_data_bump
    when ide_data_build.looks[1] != 0u
    once
{
    list float range[2];
    Entity table = ide_data_build.body[0];
    if (!has<TableRoot>(table)) return;
    TableRoot t = get<TableRoot>(table);
    TableColumn c = tableColumns[ideDataPlotted(t.cols, ide_data_build.looks[2])];
    float lo = 3.4e38, hi = -3.4e38;
    for (uint r = 0u; r < min(t.rowCount, 4096u); r++) {
        uint w = tableWords[min(r * t.stride + c.word, TableMaxWords - 1u)];
        float v = c.kind == TableFloat ? asfloat(w) : c.kind == TableInt ? float(int(w)) : float(w);
        if (isnan(v) || isinf(v)) continue;
        lo = min(lo, v);
        hi = max(hi, v);
    }
    range[0] = lo;
    range[1] = hi;
}

float ideDataPlotAt(TableRoot t, TableColumn c, uint r)
{
    uint w = tableWords[min(r * t.stride + c.word, TableMaxWords - 1u)];
    return c.kind == TableFloat ? asfloat(w) : c.kind == TableInt ? float(int(w)) : float(w);
}

// The plot: the page's rows across, the plotted column's values up (the range's ends at the edges), as a line.
system ide_data_plot_look
    each fragment px of entity e with IdeDataPlotLine
{
    Entity table = ide_data_build.body[0];
    if (!has<TableRoot>(table)) discard;
    TableRoot t = get<TableRoot>(table);
    uint n = min(t.rowCount, 4096u);
    if (n < 1u) discard;
    TableColumn c = tableColumns[ideDataPlotted(t.cols, ide_data_build.looks[2])];
    float lo = ide_data_range.range[0], hi = ide_data_range.range[1];
    float span = hi > lo ? hi - lo : 1.0;
    float2 size = px.rectSize;
    float2 p = px.local + size * 0.5;
    float inset = 8.0;
    float wide = max(size.x - 2.0 * inset, 1.0), tall = max(size.y - 2.0 * inset, 1.0);
    float x = (p.x - inset) / wide * float(max(n - 1u, 1u));
    uint i = uint(clamp(floor(x), 0.0, float(n - 1u)));
    float d = 1e9;
    for (uint k = i - min(i, 1u); k <= min(i + 1u, n - 1u); k++) {
        uint j = min(k + 1u, n - 1u);
        float2 a = float2(inset + wide * float(k) / float(max(n - 1u, 1u)), inset + tall * (1.0 - (ideDataPlotAt(t, c, k) - lo) / span));
        float2 b = float2(inset + wide * float(j) / float(max(n - 1u, 1u)), inset + tall * (1.0 - (ideDataPlotAt(t, c, j) - lo) / span));
        float2 ab = b - a;
        float h = clamp(dot(p - a, ab) / max(dot(ab, ab), 1e-6), 0.0, 1.0);
        d = min(d, length(p - a - ab * h));
    }
    float ink = 1.0 - smoothstep(0.75, 1.75, d);
    if (ink <= 0.0) discard;
    merge float4(uiColour(UiThemeAccent).rgb, ink) into e.target with blend mix;
}

// The tabs, the bars and the line, which body shows, in the theme's colours.
system ide_data_paint
    after ui2d_theme_take, ide_data_query
    once
{
    if (ide_data_build.built[0] == 0u) return;
    at<UiFill>(ide_data_build.panel[0])->colour = uiColour(UiThemeSurface);
    bool shows = (get<UiNode>(ide_data_build.panel[0]).flags & UiFlagHidden) == 0u;
    if (!shows) return;
    uint4 at = ideDataAt.count >= 3u ? ideDataAt[1] : uint4(0u, 0u, IdeDataPageNone, 0u);
    uint4 more = ideDataAt.count >= 3u ? ideDataAt[2] : uint4(0u, 0u, 0u, 0u);
    bool image = (at.z & IdeDataPageImage) != 0u, none = (at.z & IdeDataPageNone) != 0u;
    bool plot = !image && !none && ide_data_build.looks[1] != 0u;
    at<UiNode>(ide_data_build.bars[0])->flags = shows && at.w > 0u ? 0u : UiFlagHidden;
    at<UiNode>(ide_data_build.bars[1])->flags = shows && !image ? 0u : UiFlagHidden;
    at<UiNode>(ide_data_build.bars[2])->flags = shows && image ? 0u : UiFlagHidden;
    UiNode* tn = at<UiNode>(ide_data_build.body[0]);
    tn->flags = shows && !none && !image && !plot ? (UiFlagTakesInput | UiFlagClips) : (UiFlagTakesInput | UiFlagClips | UiFlagHidden);
    at<UiNode>(ide_data_build.body[1])->flags = shows && plot ? 0u : UiFlagHidden;
    at<UiNode>(ide_data_build.body[2])->flags = shows && image ? 0u : UiFlagHidden;
    at<UiFill>(ide_data_build.body[1])->colour = uiColour(UiThemeInset);
    at<UiNode>(ide_data_build.body[3])->flags = shows ? 0u : UiFlagHidden;
    at<UiFill>(ide_data_build.body[3])->colour = uiColour(UiThemeEdgeSubtle);

    // The line: the host's words, on the bar that shows.
    for (uint b = 0u; b < 2u; b++) {
        Entity label = ide_data_build.line[b];
        TextLine t = get<TextLine>(label);
        textClear(t);
        for (uint k = 0u; k < 8u && k < ideDataLine.count; k++) t.chars[k] = ideDataLine[k];
        t.count = min(more.x, TextMost);
        t.colour = uiColour(none ? UiThemeTextDim : UiThemeTextMuted);
        *at<TextLine>(label) = t;
        at<UiNode>(label)->box = uiTextBox(t);
    }

    // The tabs: a name and × each, as many as are watched.
    Entity tabs = ide_data_build.bars[0];
    for (uint k = 0u; k < 2u * IdeDataTabs; k++) {
        Entity b = childAt(tabs, k);
        uint i = k / 2u;
        bool used = shows && i < min(at.w, IdeDataTabs) && i < ideDataTabs.count;
        UiNode* bn = at<UiNode>(b);
        bn->flags = used ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
        if (!used) continue;
        IdeDataTab tab = ideDataTabs[i];
        bool lit = (tab.flags & IdeDataChosen) != 0u;
        Entity w = childAt(b, 0u);
        TextLine t = get<TextLine>(w);
        textClear(t);
        if ((k & 1u) == 0u) {
            for (uint ch = 0u; ch < 32u; ch++) {
                uint4 q = ch < 16u ? tab.name0 : tab.name1;
                uint code = (q[(ch >> 2u) & 3u] >> ((ch & 3u) * 8u)) & 0xFFu;
                if (code == 0u) break;
                textPut(t, code);
            }
        } else ideSetText(t, IdeTextX);
        t.colour = uiControlTextColour(lit, true);
        *at<TextLine>(w) = t;
        at<UiNode>(w)->box = uiTextBox(t);
        bn->box = uiControlBox(t);
        bool hov = has<UiHovered>(b), prs = has<UiPressed>(b);
        UiFill* f = at<UiFill>(b);
        f->colour = uiQuietColour(prs, hov, lit && (k & 1u) == 0u, true);
        f->border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
        f->borderWidth = lit ? 0.0 : 1.0;
    }

    // The bars' buttons: their words, lit while chosen; the image's ◀ ▶ only for a pool of more than one.
    for (uint b = 1u; b < 3u; b++) {
        Entity bar = ide_data_build.bars[b];
        uint kids = childCount(bar);
        for (uint k = 0u; k < kids; k++) {
            Entity e = childAt(bar, k);
            if (!has<Requests>(e)) continue;
            uint verb = get<Requests>(e).verb;
            bool lit = (verb == IdeDataHex && ide_data_build.looks[0] != 0u) || (verb == IdeDataPlot && ide_data_build.looks[1] != 0u)
                || (verb == IdeDataBefore && ide_data_build.looks[4] != 0u)
                || (verb >= IdeDataRgba && verb <= IdeDataFalse && ide_data_build.image[0] == verb - IdeDataRgba)
                || (verb == IdeDataAuto && ide_data_build.image[2] != 0u)
                || (verb == IdeDataFit && ide_data_build.image[1] == 0u) || (verb == IdeDataZoom2 && ide_data_build.image[1] == 2u)
                || (verb == IdeDataZoom4 && ide_data_build.image[1] == 4u);
            bool used = shows && !none && (verb != IdeRequestDataTurn || more.y > 1u) && (verb != IdeDataField || plot) && (verb != IdeDataBefore || (at.z & IdeDataPageBefore) != 0u);
            UiNode* bn = at<UiNode>(e);
            bn->flags = used ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
            Entity w = childAt(e, 0u);
            if (!used) continue;
            if (has<TextLine>(w)) {
                TextLine t = get<TextLine>(w);
                textClear(t);
                if (verb == IdeDataField) {
                    // FIELD says the column it plots.
                    uint cols = has<TableRoot>(ide_data_build.body[0]) ? get<TableRoot>(ide_data_build.body[0]).cols : 0u;
                    TableColumn c = tableColumns[ideDataPlotted(cols, ide_data_build.looks[2])];
                    for (uint ch = 0u; ch < 32u; ch++) {
                        uint4 q = ch < 16u ? c.name0 : c.name1;
                        uint code = (q[(ch >> 2u) & 3u] >> ((ch & 3u) * 8u)) & 0xFFu;
                        if (code == 0u) break;
                        textPut(t, code);
                    }
                } else ideSetText(t, ideDataText(verb));
                t.colour = uiControlTextColour(lit, true);
                *at<TextLine>(w) = t;
                at<UiNode>(w)->box = uiTextBox(t);
                bn->box = uiControlBox(t);
            } else {
                bn->box = uiCentred(float2(UiRowHeight, UiRowHeight - 4.0));
                at<UiGlyph>(w)->colour = uiColour(UiThemeText);
            }
            bool hov = has<UiHovered>(e), prs = has<UiPressed>(e);
            UiFill* f = at<UiFill>(e);
            f->colour = uiQuietColour(prs, hov, lit, true);
            f->border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
            f->borderWidth = lit ? 0.0 : 1.0;
        }
    }
}
