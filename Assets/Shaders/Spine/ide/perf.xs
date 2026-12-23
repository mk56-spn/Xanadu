module ide.perf;
using engine.text as text;
using ui.ui2d as ui;
using ui.lines as lines;
using ui.theme;
using ide.headings as headings;
using ide.events;
using ide.components;

// The PERF panel (Docs/engine.md §2): the open stack's GPU time, pass by pass. The host sends the passes and driver
// statistics as lines (`idePerfLines`, numbered by `idePerfAt`), the summary text (`idePerfText`), and each lane's last ten
// seconds (`idePerfHistory`, a ring of HistorySlots sixtieths of a second, in ms). A clicked pass asks PerfPick; PER PASS and
// PIN toggle per-pass timing and comparison pinning. The lanes draw on the right against a rounded 95th-percentile ms mark.

const uint PassesList = 1, StatsList = 2;       // ui.lines' lists
const uint HistorySlots = 600, MaxLanes = 8;
const uint FlagPerPass = 1, FlagPinned = 2;

/// (lines number, total lines, summary chars, FlagPerPass | FlagPinned),
/// (pass lines count, lane count, ring newest slot, picked lane + 1).
inbox uint4 idePerfAt[2];
inbox uint4 idePerfText[8];
inbox lines.Line idePerfLines[512];
inbox float idePerfHistory[4800];
inbox float4 idePerfColours[8];
/// (lines number taken + 1, 1 while the panel shows, 0, 0).
outbox uint4 idePerfAck[1];

/// Each lane's rounded ms mark (halfway up its lane).
pool Buffer marks { type: float, rows: 8 };

public singleton PerfPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : headings.PanelHead { }
singleton Summary : ui.Label { ui.Grow(1); ui.ClipText; ui.Style(ThemeNone, ThemeTextMuted, 0); text.Text(size: 13); }
singleton PerPassButton : ui.Button { Asks(PerfPasses, 0); ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); ui.buttonText("Per pass", 13); }
singleton PinButton : ui.Button { Asks(PerfPin, 0); ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); ui.buttonText("Pin", 13); }
singleton Body : ui.Row { ui.Grow(1); ui.Stack(ui.Horizontal, 0, ui.Stretch); }
singleton LeftColumn : ui.Column { ui.Box(float2(430, 0)); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton StatsRule : ui.Widget { ui.Hidden; ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton Lanes : ui.Widget { ui.Grow(1); ui.CustomDraw; ui.Style(ThemeInset, ThemeText, 0); }

singleton PerfState {
    Entity passes;
    Entity stats;
    uint sent;
    uint copy;
    uint markSlot;          // newest ring slot whose marks were computed, + 1
    uint computeMarks;      // 1 in the frame marks are recomputed
}

void Start()
{
    cmd.AddChild(PerfPanel, Head);
    headings.addTitle(Head, "Performance");
    cmd.AddChild(PerfPanel, Body);
    cmd.AddChild(Head, Summary);
    cmd.AddChild(Head, PerPassButton);
    cmd.AddChild(Head, PinButton);
    cmd.AddChild(Body, LeftColumn);
    cmd.AddChild(Body, Lanes);
    for (uint l = 0; l < 2; l++) {
        bool stats = l == 1;
        if (stats) cmd.AddChild(LeftColumn, StatsRule);
        Entity made = lines.addLines(LeftColumn, stats ? StatsList : PassesList, stats ? 76 : 150, stats ? 18 : 22, stats ? 12 : 13);
        if (stats) PerfState.stats = made; else PerfState.passes = made;
    }
}

/// Copies new pass/stat lines and recomputes lane marks when the history ring advances. Call it before lines.Update.
public void TakeData()
{
    TakeHeader();
    if (PerfState.copy != 0) CopyLines();
    if (PerfState.computeMarks != 0) { ComputeMarks(); MarkDone(); }
}

/// Emits PerfPick when a pass line is clicked. Call it after lines.HandleInput and before ide.requests' Send.
public void HandleInput() { HearChosen(); }

/// Updates the summary label, buttons and host ack. Call it before ui.Layout.
public void Update() { UpdateHead(); Acknowledge(); }

void TakeHeader()
{
    PerfState.copy = 0;
    PerfState.computeMarks = 0;
    if (idePerfAt.count < 2) return;
    uint4 head = idePerfAt[0], meta = idePerfAt[1];
    if (head.x + 1 != PerfState.sent && idePerfLines.count >= head.y) {
        PerfState.sent = head.x + 1;
        PerfState.copy = 1;
        uint passes = min(meta.x, head.y), stats = head.y - passes;
        lines.setCount(PerfState.passes, passes);
        lines.setCount(PerfState.stats, stats);
        cmd.Set(PerfState.stats, ui.Hidden, stats == 0);
        cmd.Set(StatsRule, ui.Hidden, stats == 0);
    }
    if (meta.z + 1 != PerfState.markSlot) PerfState.computeMarks = 1;
}

[Threads(512)]
void CopyLines(uint slot)
{
    if (idePerfAt.count < 2 || slot >= min(idePerfLines.count, idePerfAt[0].y)) return;
    uint passes = idePerfAt[1].x;
    if (slot < passes) lines.setLine(PassesList, slot, idePerfLines[slot]);
    else lines.setLine(StatsList, slot - passes, idePerfLines[slot]);
}

// 95th percentile of each lane's history + 20%, rounded up to 1, 2 or 5 times a power of 10.
[Threads(4800)]
void ComputeMarks(uint i)
{
    if (idePerfAt.count < 2) return;
    uint lane = i / HistorySlots, from = lane * HistorySlots;
    if (lane >= min(idePerfAt[1].y, MaxLanes) || idePerfHistory.count < from + HistorySlots) return;
    float v = idePerfHistory[i];
    uint under = 0;
    for (uint j = from; j < from + HistorySlots; j++) {
        float o = idePerfHistory[j];
        if (o < v || (o == v && j < i)) under++;
    }
    if (under != 570) return;
    float usual = max(v * 1.2, 0.001);
    float power = pow(10, floor(log10(usual)));
    marks[lane] = (usual <= power ? 1 : usual <= 2 * power ? 2 : usual <= 5 * power ? 5 : 10) * power;
}

void MarkDone()
{
    if (idePerfAt.count >= 2) PerfState.markSlot = idePerfAt[1].z + 1;
}

void HearChosen(lines.LineChosen c)
{
    if (c.lines == PerfState.passes && (c.buttons & 1) != 0) cmd.Emit(Request(PerfPick, 1, c.key));
}

void UpdateHead()
{
    uint4 head = idePerfAt.count >= 2 ? idePerfAt[0] : uint4(0);
    text.Text* t = at<text.Text>(Summary);
    text.textClear(*t);
    uint len = min(head.z, text.MaxTextChars);
    for (uint i = 0; i < len && (i >> 4) < idePerfText.count; i++) {
        uint4 row = idePerfText[i >> 4];
        text.textAddChar(*t, (row[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF);
    }
    bool perPass = (head.w & FlagPerPass) != 0;
    bool pinned = (head.w & FlagPinned) != 0;
    cmd.Set(PerPassButton, ui.Selected, perPass);
    cmd.Set(PinButton, ui.Selected, pinned);
    text.setText(PinButton, pinned ? "Unpin" : "Pin");
}

void Acknowledge()
{
    bool shows = get<ui.Box>(PerfPanel).order != 0;
    idePerfAck[0] = uint4(PerfState.sent, shows ? 1 : 0, 0, 0);
}

float sampleHistory(int head, int lane, int age)
{
    int at = (head - (int(HistorySlots) - 1 - age) + int(HistorySlots)) % int(HistorySlots);
    return idePerfHistory[lane * int(HistorySlots) + at];
}

colour LanesLook(Lanes, in ui.Box b, Pixel px)
{
    if (idePerfAt.count < 2) return float4(0);
    int laneCount = int(min(idePerfAt[1].y, MaxLanes));
    if (laneCount <= 0 || idePerfHistory.count < uint(laneCount) * HistorySlots) return Theme.colours[ThemeInset];

    float2 size = max(b.rect.zw, float2(1, 1));
    float2 uv = (px.local + 0.5 * size) / size;
    int head = int(idePerfAt[1].z), selected = int(idePerfAt[1].w) - 1;

    float fy = uv.y * float(laneCount);
    int lane = clamp(int(floor(fy)), 0, laneCount - 1);
    float ly = frac(fy);
    float laneH = size.y / float(laneCount);

    float3 col = Theme.colours[(lane & 1) == 0 ? ThemeInset : ThemeSurface].rgb;
    if (lane == selected) col = lerp(col, Theme.colours[ThemeSelected].rgb, 0.35);
    if (ly * laneH < 1) col = Theme.colours[ThemeHairline].rgb;

    float mark = max(marks[lane], 0.0001);
    float peak = mark * 2;
    float fx = uv.x * float(HistorySlots - 1);
    int a0 = clamp(int(floor(fx)), 0, int(HistorySlots) - 2);
    float t = fx - float(a0);
    float v0 = saturate(sampleHistory(head, lane, a0) / peak);
    float v1 = saturate(sampleHistory(head, lane, a0 + 1) / peak);

    float y0 = (0.92 - v0 * 0.78) * laneH;
    float y1 = (0.92 - v1 * 0.78) * laneH;
    float py = ly * laneH;
    float yAt = lerp(y0, y1, t);
    float dx = max(size.x / float(HistorySlots - 1), 1);
    float slope = (y1 - y0) / dx;

    float3 accent = lane < int(idePerfColours.count) ? idePerfColours[lane].rgb : Theme.colours[ThemeAccent].rgb;
    if (py > yAt && py < laneH * 0.94) col = lerp(col, accent, 0.20);

    float markY = (0.92 - 0.5 * 0.78) * laneH;
    float xPx = uv.x * size.x;
    if (abs(py - markY) < 0.5 && frac(xPx / 8) < 0.5) col = lerp(col, Theme.colours[ThemeTextDim].rgb, 0.6);

    float dist = abs(py - yAt) / sqrt(1 + slope * slope);
    float cov = saturate(1.1 - dist);
    col = lerp(col, accent, cov);
    return float4(col, 1);
}
