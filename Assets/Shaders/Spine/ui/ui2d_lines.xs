module ui.ui2d_lines;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.text;

// A list of lines of text on ui2d, virtualised: each line a coloured bar (its swatch), a head in a column of its own and
// up to 128 characters of words, cut at the list's edge. The app places a node wearing `LinesRoot` (a vertical container
// that stretches its children across, clipping), each of a world's lists another `which`, writes its lines into
// `uiLines` from `ui2dLinesAt(which, 0)` on and sets `count`. Only LinesRows row entities a list exist: the wheel over
// the list moves which lines they show. A line clicked raises `LineChosen` with its key, which the app picks.

public const uint LinesMostLists = 4u;
public const uint LinesMost = 512u;
const uint LinesRows = 40u;
const uint LinesAllRows = 160u;   // LinesMostLists * LinesRows

/// UiLine.flags: the line is lit (chosen); it can be clicked (it lights under the pointer).
public const uint LineLit = 1u, LineClicks = 2u;

/// A line: its head and words (four characters a uint, low byte first, to the first 0), the key its click raises, Line*,
/// its words' colour and its swatch's (RGBA8, red low; 0: the theme's text, no swatch).
public struct UiLine {
    uint4 head[2];
    uint4 words[8];
    uint key;
    uint flags;
    uint colour;
    uint swatch;
};

/// A list: which of the world's (0..LinesMostLists - 1), how many lines, a row's height, the text's em, the width of the
/// heads' column (0: none), the rows' draw order (their words' is one more).
public component LinesRoot {
    uint which;
    uint count = 0u;
    float rowHeight = 22.0;
    float em = 12.0;
    float headWidth = 0.0;
    uint order = 22u;
}

/// Line `line` of list `lines` was clicked.
public event LineChosen { Entity lines; uint line; uint key; uint buttons; }

public pool Buffer uiLines[1] { type: UiLine, rows: 2048 };   // LinesMostLists * LinesMost
pool Buffer uiLinesView[1] { type: uint, rows: 16 };          // a list's: the line at the top, rows that fit, hovered, built

component LinesRow { uint which; uint slot; uint line; }

/// Where list `which`'s line `i` is in `uiLines`.
public uint ui2dLinesAt(uint which, uint i) { return min(which, LinesMostLists - 1u) * LinesMost + min(i, LinesMost - 1u); }

void linesText(inout TextLine t, uint4 words)
{
    for (uint i = 0u; i < 16u; i++) {
        uint c = (words[i >> 2u] >> ((i & 3u) * 8u)) & 0xFFu;
        if (c == 0u) return;
        textPut(t, c);
    }
}

float4 linesUnpack(uint c) { return float4(float(c & 255u), float((c >> 8u) & 255u), float((c >> 16u) & 255u), float(c >> 24u)) / 255.0; }

// Once for each list's node: its rows, each a swatch, a head and the words.
system ui2d_lines_build
    each entity e (in LinesRoot t)
{
    list Entity roots[LinesMostLists];
    list Entity rows[LinesAllRows];
    uint w = t.which;
    if (w >= LinesMostLists || uiLinesView[w * 4u + 3u] != 0u) return;
    uiLinesView[w * 4u + 3u] = 1u;
    roots[w] = e;
    uint rank = get<UiNode>(e).paintRank;
    for (uint r = 0u; r < LinesRows; r++) {
        let row = spawn;
        add child row to e;
        add UiNode(box: uiCentred(float2(16.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: rank + 1u, flags: UiFlagTakesInput | UiFlagHidden) to row;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
            padding: 4.0, spacing: 6.0, rowSpacing: 0.0, skew: 0.0) to row;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius) to row;
        add UiTakesInput to row;
        add DrawOrder(t.order) to row;
        add LinesRow(which: w, slot: r, line: LinesMost) to row;
        rows[w * LinesRows + r] = row;

        let swatch = spawn;
        add child swatch to row;
        add UiNode(box: uiCentred(float2(6.0, t.rowHeight - 8.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to swatch;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 1.0) to swatch;
        add DrawOrder(t.order + 1u) to swatch;
        let head = spawn;
        add child head to row;
        add UiNode(box: uiCentred(float2(max(t.headWidth, 1.0), t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to head;
        add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeText)) to head;
        add DrawOrder(t.order + 1u) to head;
        let words = spawn;
        add child words to row;
        add UiNode(box: uiCentred(float2(16.0, t.rowHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to words;
        add TextLine(count: 0u, size: t.em, colour: uiColour(UiThemeText)) to words;
        add DrawOrder(t.order + 1u) to words;
    }
}

system ui2d_lines_hover
    after ui2d_widget_win
    each entity e (in UiNode n) with UiHovered
{
    if (has<LinesRoot>(e)) uiLinesView[min(get<LinesRoot>(e).which, LinesMostLists - 1u) * 4u + 2u] = 1u;
    else if (has<LinesRow>(e)) uiLinesView[get<LinesRow>(e).which * 4u + 2u] = 1u;
}

// How many rows fit each list, and the wheel over it, kept in reach.
public system ui2d_lines_scroll
    after ui2d_lines_hover, input_ingest
    once
{
    uint input = input_ingest.state[0];
    int wheel = input != 0u && has<Pointer>(input - 1u) ? get<Pointer>(input - 1u).wheel : 0;
    for (uint w = 0u; w < LinesMostLists; w++) {
        uint v = w * 4u;
        bool hovered = uiLinesView[v + 2u] != 0u;
        uiLinesView[v + 2u] = 0u;
        Entity e = ui2d_lines_build.roots[w];
        if (uiLinesView[v + 3u] == 0u || !has<LinesRoot>(e) || !has<UiLaid>(e)) continue;
        LinesRoot t = get<LinesRoot>(e);
        UiContainer c = get<UiContainer>(e);
        UiLaid l = get<UiLaid>(e);
        uint fits = min(uint(max(l.box.w - l.box.y - 2.0 * c.padding + c.spacing, 0.0) / max(t.rowHeight + c.spacing, 1.0)), LinesRows);
        uint count = min(t.count, LinesMost);
        int top = int(uiLinesView[v]) - (hovered ? wheel * 3 : 0);
        uiLinesView[v] = uint(clamp(top, 0, int(count > fits ? count - fits : 0u)));
        uiLinesView[v + 1u] = fits;
    }
}

// Each row's line.
system ui2d_lines_bind
    after ui2d_lines_scroll, ui2d_theme_take
    each i < LinesAllRows
{
    uint w = i / LinesRows, slot = i % LinesRows;
    Entity root = ui2d_lines_build.roots[w];
    if (uiLinesView[w * 4u + 3u] == 0u || !has<LinesRoot>(root)) return;
    LinesRoot t = get<LinesRoot>(root);
    Entity row = ui2d_lines_build.rows[i];
    if (!has<LinesRow>(row)) return;
    uint place = uiLinesView[w * 4u] + slot;
    bool shows = slot < uiLinesView[w * 4u + 1u] && place < min(t.count, LinesMost);
    at<LinesRow>(row)->line = shows ? place : LinesMost;
    at<UiNode>(row)->flags = shows ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    if (!shows) return;
    UiLine line = uiLines[ui2dLinesAt(w, place)];
    bool lit = (line.flags & LineLit) != 0u;
    at<UiFill>(row)->colour = lit || (line.flags & LineClicks) != 0u ? uiQuietColour(has<UiPressed>(row), has<UiHovered>(row), lit, true) : float4(0.0, 0.0, 0.0, 0.0);
    Entity swatch = childAt(row, 0u), head = childAt(row, 1u), words = childAt(row, 2u);
    at<UiNode>(swatch)->flags = line.swatch != 0u ? 0u : UiFlagHidden;
    at<UiFill>(swatch)->colour = linesUnpack(line.swatch);
    float4 ink = lit ? uiColour(UiThemeTextLit) : line.colour != 0u ? linesUnpack(line.colour) : uiColour(UiThemeText);
    if (t.headWidth > 0.0) {
        TextLine h = get<TextLine>(head);
        textClear(h);
        linesText(h, line.head[0]);
        if (h.count == 16u) linesText(h, line.head[1]);
        h.colour = lit ? ink : uiColour(UiThemeTextDim);
        *at<TextLine>(head) = h;
        at<UiNode>(head)->flags = 0u;
        at<UiNode>(head)->box = uiCentred(float2(t.headWidth, textHeight(t.em)));
    }
    TextLine b = get<TextLine>(words);
    textClear(b);
    for (uint k = 0u; k < 8u && b.count == k * 16u; k++) linesText(b, line.words[k]);
    b.colour = ink;
    *at<TextLine>(words) = b;
    at<UiNode>(words)->flags = 0u;
    at<UiNode>(words)->box = uiCentred(float2(16.0, textHeight(t.em)));
}

public system ui2d_lines_click
    after ui2d_widget_apply, ui2d_lines_bind
    each event c of UiClick
{
    if (!has<LinesRow>(c.target)) return;
    LinesRow r = get<LinesRow>(c.target);
    if (r.line >= LinesMost) return;
    UiLine line = uiLines[ui2dLinesAt(r.which, r.line)];
    if ((line.flags & LineClicks) != 0u) emit LineChosen(lines: parentOf(c.target), line: r.line, key: line.key, buttons: c.button);
}
