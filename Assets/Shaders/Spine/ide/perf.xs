module ide.perf;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_theme;
use ui.ui2d_lines;
use ide.requests;
use ide.words;
use ide.layout;
import xanadu.art;

// The PERF panel (Docs/engine.md §2): the open stack's GPU time, pass by pass. The host measures (PerfTracker) and sends
// the passes as lines (`idePerfLines`, then the driver's statistics of the one picked; numbered by `idePerfAt`), the
// words over them (`idePerfText`) and each lane's last ten seconds (`idePerfHistory`, a ring of IdePerfSlots sixtieths of
// a second, in ms). A pass clicked asks to be picked (IdeRequestPerfPick, its place + 1); PER PASS asks to time every pass or
// only the whole stack (per-pass timestamps slow the GPU), PIN to compare with now's timings from here on. The lanes are
// drawn here, each against a round ms line the GPU picks from the lane's own history.

const uint IdePerfRank = 3u;
const uint IdePerfPasses = 1u, IdePerfStats = 2u;   // ui.ui2d_lines' lists
const int IdePerfSlots = 600;                        // PerfTracker.HistoryLength
const uint IdePerfMostLanes = 8u;

/// (the lines' number, how many, the words' characters, IdePerfPerPass | IdePerfPinned),
/// (how many of the lines are passes, the lanes sent, the ring's newest slot, the picked lane + 1).
inbox uint4 idePerfAt[2];
inbox uint4 idePerfText[8];
inbox UiLine idePerfLines[512];
inbox float idePerfHistory[4800];
inbox float4 idePerfColours[8];
public const uint IdePerfPerPass = 1u, IdePerfPinned = 2u;
/// (the lines' number taken + 1, 1 while the panel shows).
outbox uint4 idePerfAck[1];

/// Each lane's ms line: a round value (1, 2 or 5 a power of ten) just over what the pass usually takes, halfway up.
pool Buffer idePerfMarks[1] { type: float, rows: 8 };

tag IdePerfLanesLook;

struct IdePerfShown { int head; int selected; };

system ide_perf_build
    after ide_layout_build
    once
{
    list Entity parts[12];   // the panel, the words, the rule, the passes, the statistics, the lanes, PER PASS, PIN, their words, the rule over the statistics
    list uint sent[1];
    list uint copy[1];
    list uint slot[1];       // the ring's slot the marks were worked out at, + 1
    list uint built[1];
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;
    Entity tab = ide_layout_build.tabs[IdeSlotPerf];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdePerfRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    parts[0] = root;
    let bar = spawn;
    add child bar to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdePerfRank, flags: 0u) to bar;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 4.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to bar;
    let label = spawn;
    add child label to bar;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to label;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to label;
    add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextMuted)) to label;
    add DrawOrder(23u) to label;
    parts[1] = label;
    for (uint k = 0u; k < 2u; k++) {
        let button = spawn;
        add child button to bar;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdePerfRank + 1u, flags: UiFlagTakesInput) to button;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
        add UiTakesInput to button;
        add Requests(verb: k == 0u ? IdeRequestPerfPasses : IdeRequestPerfPin) to button;
        add DrawOrder(22u) to button;
        let words = spawn;
        add child words to button;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeText)) to words;
        add DrawOrder(23u) to words;
        parts[6u + k] = button;
        parts[8u + k] = words;
    }
    let rule = spawn;
    add child rule to root;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add DrawOrder(22u) to rule;
    parts[2] = rule;

    let body = spawn;
    add child body to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to body;
    add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to body;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to body;
    let column = spawn;
    add child column to body;
    add UiNode(box: uiCentred(float2(430.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to column;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to column;
    for (uint k = 0u; k < 2u; k++) {
        if (k == 1u) {
            let split = spawn;
            add child split to column;
            add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to split;
            add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to split;
            add DrawOrder(22u) to split;
            parts[10] = split;
        }
        let lines = spawn;
        add child lines to column;
        add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdePerfRank, flags: UiFlagTakesInput | UiFlagClips) to lines;
        add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
            padding: 4.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to lines;
        add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to lines;
        add UiTakesInput to lines;
        add LinesRoot(which: IdePerfPasses + k, count: 0u, rowHeight: k == 0u ? 22.0 : 18.0, em: UiEmCaption, headWidth: k == 0u ? 150.0 : 76.0, order: 22u) to lines;
        parts[3u + k] = lines;
    }
    let lanes = spawn;
    add child lanes to body;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdePerfRank, flags: 0u) to lanes;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to lanes;
    add UiFill(colour: uiColour(UiThemeInset), radius: 0.0) to lanes;
    add IdePerfLanesLook to lanes;
    add DrawOrder(22u) to lanes;
    parts[5] = lanes;
}

system ide_perf_take
    after ide_perf_build
    once
{
    ide_perf_build.copy[0] = 0u;
    if (ide_perf_build.built[0] == 0u) return;
    if (idePerfAt.count >= 2u && idePerfAt[0].x + 1u != ide_perf_build.sent[0] && idePerfLines.count >= idePerfAt[0].y) {
        ide_perf_build.sent[0] = idePerfAt[0].x + 1u;
        ide_perf_build.copy[0] = 1u;
        uint passes = min(idePerfAt[1].x, idePerfAt[0].y), stats = idePerfAt[0].y - passes;
        at<LinesRoot>(ide_perf_build.parts[3])->count = passes;
        at<LinesRoot>(ide_perf_build.parts[4])->count = stats;
        at<UiNode>(ide_perf_build.parts[4])->flags = UiFlagTakesInput | UiFlagClips | (stats > 0u ? 0u : UiFlagHidden);
        at<UiNode>(ide_perf_build.parts[10])->flags = stats > 0u ? 0u : UiFlagHidden;
    }
    bool shows = (get<UiNode>(ide_perf_build.parts[0]).flags & UiFlagHidden) == 0u;
    idePerfAck[0] = uint4(ide_perf_build.sent[0], shows ? 1u : 0u, 0u, 0u);
}

system ide_perf_copy
    after ide_perf_take
    when ide_perf_build.copy[0] != 0u
    each slot < 512
{
    if (slot >= min(idePerfLines.count, idePerfAt[0].y)) return;
    uint passes = idePerfAt[1].x;
    uiLines[slot < passes ? ui2dLinesAt(IdePerfPasses, slot) : ui2dLinesAt(IdePerfStats, slot - passes)] = idePerfLines[slot];
}

// Each lane's ms line, when the ring moved on: the 95th percentile of its history (a lone spike doesn't move it) with a
// fifth over it, up to the next round value. Each thread counts the timings under its own; the one at that rank writes.
system ide_perf_marks
    after ide_perf_take
    when idePerfAt.count >= 2u && idePerfAt[1].z + 1u != ide_perf_build.slot[0]
    each i < 4800
{
    uint lane = i / uint(IdePerfSlots), from = lane * uint(IdePerfSlots);
    if (lane >= min(idePerfAt[1].y, IdePerfMostLanes) || idePerfHistory.count < from + uint(IdePerfSlots)) return;
    float v = idePerfHistory[i];
    uint under = 0u;
    for (uint j = from; j < from + uint(IdePerfSlots); j++) {
        float o = idePerfHistory[j];
        if (o < v || (o == v && j < i)) under++;
    }
    if (under != 570u) return;
    float usual = max(v * 1.2, 0.001);
    float power = pow(10.0, floor(log10(usual)));
    idePerfMarks[lane] = (usual <= power ? 1.0 : usual <= 2.0 * power ? 2.0 : usual <= 5.0 * power ? 5.0 : 10.0) * power;
}

system ide_perf_marked
    after ide_perf_marks
    once
{
    if (idePerfAt.count >= 2u) ide_perf_build.slot[0] = idePerfAt[1].z + 1u;
}

system ide_perf_chosen
    after ui2d_lines_click, ide_requests
    each event c of LineChosen
{
    if (c.lines.id != ide_perf_build.parts[3].id || (c.buttons & 1u) == 0u) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestPerfPick, 1u, c.key);
}

system ide_perf_paint
    after ui2d_theme_take, ide_perf_take
    once
{
    if (ide_perf_build.built[0] == 0u || (get<UiNode>(ide_perf_build.parts[0]).flags & UiFlagHidden) != 0u) return;
    at<UiFill>(ide_perf_build.parts[0])->colour = uiColour(UiThemeSurface);
    at<UiFill>(ide_perf_build.parts[2])->colour = uiColour(UiThemeEdgeSubtle);
    at<UiFill>(ide_perf_build.parts[10])->colour = uiColour(UiThemeEdgeSubtle);
    at<UiFill>(ide_perf_build.parts[5])->colour = uiColour(UiThemeInset);
    uint4 sent = idePerfAt.count >= 2u ? idePerfAt[0] : uint4(0u, 0u, 0u, 0u);
    Entity label = ide_perf_build.parts[1];
    TextLine t = get<TextLine>(label);
    textClear(t);
    for (uint k = 0u; k < 8u && k < idePerfText.count; k++) t.chars[k] = idePerfText[k];
    t.count = min(sent.z, TextMost);
    t.colour = uiColour(UiThemeTextMuted);
    *at<TextLine>(label) = t;
    at<UiNode>(label)->box = uiTextBox(t);
    for (uint k = 0u; k < 2u; k++) {
        Entity button = ide_perf_build.parts[6u + k], words = ide_perf_build.parts[8u + k];
        bool lit = (sent.w & (k == 0u ? IdePerfPerPass : IdePerfPinned)) != 0u;
        TextLine b = get<TextLine>(words);
        textClear(b);
        ideSetText(b, k == 0u ? uint4(0x20524550u, 0x53534150u, 0u, 0u) : lit ? uint4(0x49504E55u, 0x0000004Eu, 0u, 0u) : uint4(0x004E4950u, 0u, 0u, 0u));   // "PER PASS", "UNPIN", "PIN"
        b.colour = uiControlTextColour(lit, true);
        *at<TextLine>(words) = b;
        at<UiNode>(words)->box = uiTextBox(b);
        at<UiNode>(button)->box = uiControlBox(b);
        bool hov = has<UiHovered>(button), prs = has<UiPressed>(button);
        UiFill* f = at<UiFill>(button);
        f->colour = uiQuietColour(prs, hov, lit, true);
        f->border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
        f->borderWidth = lit ? 0.0 : 1.0;
    }
}

/// Lane `lane`'s timing `age` slots after the oldest one shown.
float idePerfValue(IdePerfShown p, int lane, int age)
{
    int at = (p.head - (IdePerfSlots - 1 - age) + IdePerfSlots) % IdePerfSlots;
    return idePerfHistory[lane * IdePerfSlots + at];
}

float3 idePerfShaded(IdePerfShown p, int lanes, float2 uv, float2 size)
{
    float fy = uv.y * float(lanes);
    int lane = clamp(int(floor(fy)), 0, lanes - 1);
    float ly = frac(fy); // 0 top .. 1 bottom inside the lane
    float laneH = size.y / float(lanes);

    float3 col = uiColour((lane & 1) == 0 ? UiThemeInset : UiThemeSurface).rgb;
    if (lane == p.selected)
        col = lerp(col, uiColour(UiThemeSelected).rgb, 0.35);

    // Subtle divider between lanes.
    if (ly * laneH < 1.0)
        col = uiColour(UiThemeEdgeSubtle).rgb;

    float mark = max(idePerfMarks[lane], 0.0001);
    float peak = mark * 2.0;
    float fx = uv.x * float(IdePerfSlots - 1);
    int a0 = clamp(int(floor(fx)), 0, IdePerfSlots - 2);
    float t = fx - float(a0);
    float v0 = saturate(idePerfValue(p, lane, a0) / peak);
    float v1 = saturate(idePerfValue(p, lane, a0 + 1) / peak);

    float y0 = (0.92 - v0 * 0.78) * laneH;
    float y1 = (0.92 - v1 * 0.78) * laneH;
    float py = ly * laneH;
    float yAt = lerp(y0, y1, t);
    float dx = max(size.x / float(IdePerfSlots - 1), 1.0);
    float slope = (y1 - y0) / dx;

    float3 accent = idePerfColours[lane].rgb;
    if (py > yAt && py < laneH * 0.94)
        col = lerp(col, accent, 0.20);
    // The ms line, dashed, halfway up, with its value at its left end.
    float markY = (0.92 - 0.5 * 0.78) * laneH;
    float px = uv.x * size.x;
    if (abs(py - markY) < 0.5 && frac(px / 8.0) < 0.5)
        col = lerp(col, uiColour(UiThemeTextDim).rgb, 0.6);
    float labelHeight = clamp(laneH * 0.18, 10.0, 14.0);
    // The label's line is labelHeight tall, centred just over the ms line.
    float em = labelHeight * TextEm / TextLineHeight;
    float laneTop = float(lane) * laneH;
    float top = textTop(laneTop + markY - labelHeight * 1.1, em) - laneTop;
    if (px < 90.0 && py >= top && py < top + labelHeight)
    {
        TextLine value;
        textClear(value);
        value.mono = 0u;
        textFixed(value, mark, uint(clamp(ceil(-log10(mark) - 1e-3), 0.0, 4.0)));
        textPut(value, 32u);
        textPut(value, 109u); // m
        textPut(value, 115u); // s
        float ink = textInk(value, float2(px - 6.0, py - top), em);
        col = lerp(col, uiColour(UiThemeTextMuted).rgb, ink);
    }

    return lerp(col, accent, curveCoverage(py - yAt, slope, 1.1));
}

// The lanes: a pass each, its last ten seconds filled under a line in its swatch's colour.
system ide_perf_lanes_look
    each fragment px of entity e with IdePerfLanesLook
{
    if (idePerfAt.count < 2u) discard;
    int lanes = int(min(idePerfAt[1].y, IdePerfMostLanes));
    if (lanes <= 0 || idePerfHistory.count < uint(lanes * IdePerfSlots)) discard;
    IdePerfShown p;
    p.head = int(idePerfAt[1].z);
    p.selected = int(idePerfAt[1].w) - 1;
    merge float4(idePerfShaded(p, lanes, px.uv, max(px.rectSize, float2(1.0, 1.0))), 1.0) into e.target with blend mix;
}
