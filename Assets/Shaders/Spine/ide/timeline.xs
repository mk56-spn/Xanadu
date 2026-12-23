module ide.timeline;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.theme;
using ide.events;
using ide.game_state;
using ide.timeline_marks as held;

// The TIMELINE panel (Docs/engine.md §2): what the running game did, frame by frame, and the events that wait to be sent, in
// rows over one time axis. A drag on the ruler seeks, the wheel zooms around the pointer, a drag on the rows moves the view,
// and a click on a mark goes to its frame. FOLLOW NOW keeps the present in view. ide.timeline_marks holds the marks and
// counts them into cells. What is right of the present ran before a seek back; it is dimmed until the run takes another way.

const float NameWidth = 150, RowHeight = 22, RulerHeight = 24;
/// Seconds a pixel: from 24 pixels a frame at 240 Hz to half an hour across a screen.
const float MinScale = 1.0 / 240 / 24, MaxScale = 2;
const uint RulerLabels = 24;
const float LabelGap = 90;      // the least pixels between two ruler labels

public singleton TimelinePanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : ui.Row { ui.Box(float2(0, 0), 4); ui.Stack(ui.Horizontal, 6, 0.5); }
singleton Summary : ui.Label { ui.Grow(1); ui.ClipText; ui.Box(float2(0, 20), 4); ui.Style(ThemeNone, ThemeTextMuted, 0); text.Text(size: 13); }
singleton RowsButton : ui.Button { ui.Style(ThemeClear, ThemeText, 4); ui.buttonText("ROWS", 13); }
singleton FollowButton : ui.Button { ui.Style(ThemeClear, ThemeText, 4); ui.buttonText("FOLLOW NOW", 13); }
singleton RowsPopup : ui.PopupColumn { ui.Stack(ui.Vertical, 2, ui.Stretch); ui.Box(float2(180, 0), 6); }
singleton TopRule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton RulerRow : ui.Row { ui.Stack(ui.Horizontal, 0, ui.Stretch); }
singleton RulerCorner : ui.Label { ui.Box(float2(NameWidth, RulerHeight), 8); ui.Style(ThemeInset, ThemeTextMuted, 0); text.Text(size: 12); }
singleton Ruler : ui.Widget { ui.Grow(1); ui.Control; ui.HandlesWheel; ui.CustomDraw; ui.Box(float2(0, RulerHeight)); }
singleton StartLabel : ui.Label { ui.Hidden; ui.Position; ui.Box(float2(0, 0), 3); ui.Style(ThemeRaised, ThemeWarn, 3); ui.buttonText("record starts", 11); }
singleton RowList : ui.List { ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }

/// The names of what is under the pointer, beside it, over all panels: ide.layout puts it last in the dock.
public singleton TimelineTip : ui.Column { ui.Hidden; ui.Position; ui.Stack(ui.Vertical, 2, 0); ui.Box(float2(0, 0), 8); ui.Style(ThemeRaised, ThemeText, 6); }
singleton TipNames : ui.Label { ui.Style(ThemeNone, ThemeTextBright, 0); text.Text(size: 13); }
singleton TipWhen : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 12); }

/// The place of a row among those the host sends. The row's own number is rowNumber(slot).
component RowSlot { uint slot; }
prefab TimelineRow : ui.Row { ui.Hidden; RowSlot; ui.Stack(ui.Horizontal, 0, ui.Stretch); ui.Box(float2(0, RowHeight)); }
prefab RowName : ui.Label { RowSlot; ui.ClipText; ui.Box(float2(NameWidth, RowHeight), 8); ui.Style(ThemeNone, ThemeText, 0); text.Text(size: 13); }
prefab RowTrack : ui.Widget { RowSlot; ui.Grow(1); ui.Control; ui.HandlesWheel; ui.CustomDraw; ui.Box(float2(0, RowHeight)); }
prefab RowToggle : ui.Button { RowSlot; ui.Hidden; ui.Style(ThemeClear, ThemeTextDim, 4); text.Text(size: 13); }
component LabelSlot { uint slot; }
prefab RulerLabel : ui.Label { LabelSlot; ui.Hidden; ui.Position; ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 11); }

/// Which rows are hidden (a bit each, by number), kept until the IDE closes.
singleton RowChoice { uint hidden; }
/// The seconds between two ruler labels, and the seek last asked for.
singleton RulerState { float step = 1; float asked; }

void Start()
{
    cmd.AddChild(TimelinePanel, Head);
    cmd.AddChild(TimelinePanel, TopRule);
    cmd.AddChild(TimelinePanel, RulerRow);
    cmd.AddChild(TimelinePanel, RowList);
    cmd.AddChild(Head, Summary);
    cmd.AddChild(Head, RowsButton);
    cmd.AddChild(Head, FollowButton);
    cmd.AddChild(RowsButton, RowsPopup);
    cmd.AddChild(RulerRow, RulerCorner);
    cmd.AddChild(RulerRow, Ruler);
    cmd.AddChild(TimelineTip, TipNames);
    cmd.AddChild(TimelineTip, TipWhen);
    for (uint i = 0; i < RulerLabels; i++) cmd.SpawnChild(Ruler, RulerLabel, LabelSlot(i));
    cmd.AddChild(Ruler, StartLabel);
    for (uint r = 0; r < held.Rows; r++) {
        Entity row = cmd.SpawnChild(RowList, TimelineRow, RowSlot(r));
        cmd.SpawnChild(row, RowName, RowSlot(r));
        cmd.SpawnChild(row, RowTrack, RowSlot(r));
        cmd.SpawnChild(RowsPopup, RowToggle, RowSlot(r));
    }
}

/// Copies the marks and names the host sent. Call it before HandleInput.
public void TakeData() { held.TakeMarks(); }

/// Seeks, zooms and moves the view. Call it after ui.HandleInput and before ide.requests' Send.
public void HandleInput() { HandleButtons(); HandlePointer(); }

/// Counts the marks in view and updates the widgets. Call it before ui.Layout.
public void Update()
{
    MoveView();
    if (held.TimelineView.shows != 0) held.CountMarks();
    UpdateRows();
    UpdateNames();
    UpdateToggles();
    UpdateRulerLabels();
    UpdateHead();
    UpdateTip();
}

void HandleButtons()
{
    Entity clicked = ui.PointerState.clicked;
    if (clicked == ENTITY_NONE) return;
    if (clicked == RowsButton) ui.openPopup(RowsPopup, ui.Below);
    if (clicked == FollowButton) {
        held.TimelineView.follow = 1 - held.TimelineView.follow;
        held.TimelineView.nowAt = 0.75;
    }
    if (has<RowToggle>(clicked)) RowChoice.hidden ^= 1u << held.rowNumber(get<RowSlot>(clicked).slot);
}

void HandlePointer()
{
    float4 r = Ruler.Box.rect;
    Entity active = ui.PointerState.active, hovered = ui.PointerState.hovered;
    float x = Pointer.position.x - r.x, width = max(r.z, 1);
    float seekTo = -1;

    held.TimelineHover.row = held.Rows;
    if (has<RowTrack>(hovered) && ui.PopupState.count == 0) {
        held.TimelineHover.row = held.rowNumber(get<RowSlot>(hovered).slot);
        held.TimelineHover.column = held.columnAt(x);
    }

    if (Pointer.wheel != 0 && (hovered == Ruler || has<RowTrack>(hovered))) {
        float scale = clamp(held.TimelineView.scale * pow(0.8, float(Pointer.wheel)), MinScale, MaxScale), change = held.TimelineView.scale / scale;
        // Following, the present stays in view, so what moves is the place it is kept at.
        held.TimelineView.nowAt = clamp((x + (held.TimelineView.nowAt * width - x) * change) / width, 0.05, 0.95);
        held.TimelineView.start += x * (held.TimelineView.scale - scale);
        held.TimelineView.scale = scale;
    }

    if (active == Ruler && (Pointer.held & 1) != 0) {
        float seconds = clamp(held.timeAt(x), trackStart(), trackEnd());
        if ((Pointer.pressed & 1) != 0 || seconds != RulerState.asked) seekTo = seconds;
        RulerState.asked = seconds;
    }
    if (has<RowTrack>(active) && ui.PointerState.wasDragged != 0 && any(Pointer.moved != 0)) {
        held.TimelineView.follow = 0;
        held.TimelineView.start -= Pointer.moved.x * held.TimelineView.scale;
        at<ui.Scroll>(RowList)->offset -= Pointer.moved.y;
    }
    // The cells are as last frame drew them.
    if (has<RowTrack>(ui.PointerState.clicked) && ui.PointerState.wasDragged == 0 && (ui.PointerState.buttons & 1) != 0 && held.TimelineHover.row < held.Rows) {
        held.Cell c = held.cellAt(held.TimelineHover.row, held.TimelineHover.column);
        if (c.marks != 0) seekTo = held.markAt(c.first).time;
        else if (c.waits != 0) seekTo = asfloat(c.waitFirst);
    }
    if (seekTo >= 0 && can(Seek)) {
        held.TimelineView.follow = 0;
        cmd.Emit(Request(Seek, 1, asuint(seekTo)));
    }
}

void MoveView()
{
    float4 r = Ruler.Box.rect;
    held.TimelineView.shows = Ruler.Box.order != 0 ? 1 : 0;
    held.TimelineView.width = r.z;
    held.TimelineView.now = game().time;
    if (held.TimelineView.follow != 0) held.TimelineView.start = held.TimelineView.now - held.TimelineView.nowAt * r.z * held.TimelineView.scale;
    held.TimelineView.start = max(held.TimelineView.start, 0);
    float column = held.ColumnWidth * held.TimelineView.scale;
    held.TimelineView.firstColumn = (floor(held.TimelineView.start / column) * column - held.TimelineView.start) / held.TimelineView.scale;

    // 1, 2 or 5 times a power of 10, with room for the labels.
    float least = LabelGap * held.TimelineView.scale, power = pow(10, floor(log10(least)));
    RulerState.step = (least <= power ? 1 : least <= 2 * power ? 2 : least <= 5 * power ? 5 : 10) * power;
}

bool rowShows(uint slot) { return slot < held.rowCount() && ((RowChoice.hidden >> held.rowNumber(slot)) & 1) == 0; }

void UpdateRows(Entity e, in RowSlot s, TimelineRow)
{
    bool hides = !rowShows(s.slot);
    if (has<ui.Hidden>(e) != hides) cmd.Set(e, ui.Hidden, hides);
}

void UpdateNames(ref text.Text t, in RowSlot s, RowName) { text.textClear(t); held.addRowName(t, s.slot); }

void UpdateToggles(Entity e, ref text.Text t, in RowSlot s, RowToggle)
{
    text.textClear(t);
    held.addRowName(t, s.slot);
    bool hides = s.slot >= held.rowCount(), shown = rowShows(s.slot);
    if (has<ui.Hidden>(e) != hides) cmd.Set(e, ui.Hidden, hides);
    if (has<ui.Selected>(e) != shown) cmd.Set(e, ui.Selected, shown);
}

void UpdateRulerLabels(Entity e, ref text.Text t, ref ui.Position p, in LabelSlot s, RulerLabel)
{
    float step = RulerState.step, seconds = (ceil(held.TimelineView.start / step) + float(s.slot)) * step, x = held.xAt(seconds);
    bool hides = x > held.TimelineView.width - 40;
    if (has<ui.Hidden>(e) != hides) cmd.Set(e, ui.Hidden, hides);
    p.offset = float2(round(x) + 4, 3);
    text.textClear(t);
    text.textAddFixed(t, seconds, step >= 0.99 ? 0 : step >= 0.099 ? 1 : step >= 0.0099 ? 2 : 3);
    text.textAdd(t, " s");
}

void UpdateHead()
{
    bool runs = (game().flags & GameRuns) != 0;
    if (!runs) text.setText(Summary, "No game runs. What one does shows here.");
    else if (held.rowCount() == 0) text.setText(Summary, "No world is running, so there is nothing to show.");
    else text.setText(Summary, "Drag the ruler to seek; click a mark to go to its frame.");
    text.setText(RulerCorner, "Time");
    cmd.Set(FollowButton, ui.Selected, held.TimelineView.follow != 0);
    uint hidden = 0;
    for (uint i = 0; i < held.rowCount(); i++) if (!rowShows(i)) hidden++;
    text.setText(RowsButton, "ROWS");
    if (hidden != 0) {
        text.textAdd(RowsButton.Text, ": ");
        text.textAdd(RowsButton.Text, hidden);
        text.textAdd(RowsButton.Text, " HIDDEN");
    }
    float start = held.recordStart(), x = held.xAt(start);
    bool noStart = start <= 0 || x < 0 || x > held.TimelineView.width;
    if (has<ui.Hidden>(StartLabel) != noStart) cmd.Set(StartLabel, ui.Hidden, noStart);
    StartLabel.Position.offset = float2(round(x) + 2, 3);
}

void addWhen(inout text.Text t, uint frame, float seconds, uint lastFrame, float lastSeconds)
{
    if (lastFrame != frame) text.textAdd(t, "frames "); else text.textAdd(t, "frame ");
    text.textAdd(t, frame);
    if (lastFrame != frame) { text.textAdd(t, " to "); text.textAdd(t, lastFrame); }
    text.textAdd(t, ",  ");
    text.textAddFixed(t, seconds, 3);
    if (lastFrame != frame) { text.textAdd(t, " to "); text.textAddFixed(t, lastSeconds, 3); }
    text.textAdd(t, " s");
}

void UpdateTip()
{
    bool shows = held.TimelineView.shows != 0 && held.TimelineHover.row < held.Rows && ui.PointerState.active == ENTITY_NONE;
    held.Cell c = held.cellAt(min(held.TimelineHover.row, held.Rows - 1), held.TimelineHover.column);
    shows = shows && c.marks + c.waits != 0;
    if (has<ui.Hidden>(TimelineTip) == shows) cmd.Set(TimelineTip, ui.Hidden, !shows);
    if (!shows) return;
    text.textClear(TipNames.Text);
    text.textClear(TipWhen.Text);
    if (c.marks != 0) {
        held.TimelineMark first = held.markAt(c.first), last = held.markAt(c.last);
        held.addHoveredNames(TipNames.Text, first);
        addWhen(TipWhen.Text, first.frame, first.time, last.frame, last.time);
    } else {
        held.addName(TipNames.Text, c.waitName);
        if (c.waits > 1) { text.textAdd(TipNames.Text, " x"); text.textAdd(TipNames.Text, c.waits); }
        text.textAdd(TipWhen.Text, "waiting, due at ");
        text.textAddFixed(TipWhen.Text, asfloat(c.waitFirst), 3);
        text.textAdd(TipWhen.Text, " s");
    }
    float2 size = TimelineTip.Box.rect.zw, place = Pointer.position + float2(14, 16);
    if (place.x + size.x > screenSize.x) place.x = Pointer.position.x - 14 - size.x;
    if (place.y + size.y > screenSize.y) place.y = Pointer.position.y - 10 - size.y;
    TimelineTip.Position.offset = round(max(place, float2(0, 0)));
}

float lineCoverage(float away, float width) { return saturate(0.5 * width + 0.5 - abs(away)); }

/// Puts the lines every row shares over `c`: the ruler's steps, where the record starts, and the present.
float3 timeLines(float3 c, float x)
{
    float step = RulerState.step, k = round(held.timeAt(x) / step);
    c = lerp(c, Theme.colours[ThemeHairline].rgb, 0.8 * lineCoverage(x - round(held.xAt(k * step)) - 0.5, 1));
    float start = held.recordStart();
    if (start > 0) {
        float from = held.xAt(start);
        if (x < from) c *= 0.7;
        c = lerp(c, Theme.colours[ThemeWarn].rgb, lineCoverage(x - from, 1.5));
    }
    return lerp(c, Theme.colours[ThemeTextBright].rgb, lineCoverage(x - held.xAt(held.TimelineView.now), 1.5));
}

colour RulerLook(in ui.Box b, Ruler, Pixel px)
{
    float2 at = px.local + 0.5 * b.rect.zw;
    float3 c = timeLines(Theme.colours[ThemeInset].rgb, at.x);
    // The present's handle, a triangle at the ruler's foot.
    float2 head = float2(abs(at.x - held.xAt(held.TimelineView.now)), b.rect.w - at.y);
    c = lerp(c, Theme.colours[ThemeTextBright].rgb, saturate(6.5 - head.x - head.y));
    return float4(c, 1);
}

float3 rowColour(uint row)
{
    if (row == held.InputRow) return Theme.colours[ThemeAccent].rgb;
    if (row == held.SoundRow || row == held.MusicRow) return Theme.colours[ThemeGood].rgb;
    if (row == held.SpawnRow) return float3(0.45, 0.78, 0.95);
    if (row == held.DeleteRow) return Theme.colours[ThemeBad].rgb;
    if (row == held.BeatRow) return Theme.colours[ThemeTextDim].rgb;
    return float3(0.72, 0.62, 0.98);
}

const float CountSize = 11;

/// Character `i` of a count, or 0 past its end: 7, 420, 1.2k, 100k, 3M.
uint countChar(uint n, uint i)
{
    uint unit = n >= 1000000 ? 1000000 : n >= 1000 ? 1000 : 1, whole = min(n / unit, 9999);
    uint digits = whole >= 1000 ? 4 : whole >= 100 ? 3 : whole >= 10 ? 2 : 1;
    if (i < digits) {
        for (uint k = i + 1; k < digits; k++) whole /= 10;
        return '0' + whole % 10;
    }
    i -= digits;
    if (unit == 1) return 0;
    uint tenths = n / (unit / 10) % 10;
    if (digits == 1 && tenths != 0) {
        if (i == 0) return '.';
        if (i == 1) return '0' + tenths;
        i -= 2;
    }
    return i != 0 ? 0 : unit == 1000 ? 'k' : 'M';
}

/// What a cell's marks cover at `at` from its top left: one mark is a line at its time, several a pill with their count.
/// x is the shape's coverage, y that of the count's text on it.
float2 markCoverage(float2 at, float height, float first, float last, uint count, bool hollow)
{
    float middle = 0.5 * height;
    if (count == 1) {
        float2 from = at - float2(clamp(first, 3, held.ColumnWidth - 3), middle);
        float box = ui.boxCoverage(from, float2(hollow ? 6 : 3, height - 8), 1.5);
        if (hollow) box -= ui.boxCoverage(from, float2(3, height - 11), 0.5);
        return float2(box, 0);
    }
    float width = 0;
    for (uint i = 0; i < 6; i++) {
        uint code = countChar(count, i);
        if (code == 0) break;
        width += text.textAdvance(code, 0, CountSize);
    }
    float size = min(max(width + 8, last - first + 4), held.ColumnWidth - 2);
    float centre = clamp(0.5 * (first + last), 0.5 * size + 1, held.ColumnWidth - 0.5 * size - 1);
    float2 from = at - float2(centre, middle);
    float box = ui.boxCoverage(from, float2(size, height - 6), 4);
    if (hollow) box -= ui.boxCoverage(from, float2(size - 2, height - 8), 3);
    float pen = centre - 0.5 * width, words = 0, top = text.snappedTop(middle - 0.5 * text.textHeight(CountSize), CountSize);
    for (uint i = 0; i < 6; i++) {
        uint code = countChar(count, i);
        if (code == 0) break;
        words = max(words, text.glyphCoverage(code, 0, at - float2(text.snapPen(pen, code, 0, CountSize), top), CountSize));
        pen += text.textAdvance(code, 0, CountSize);
    }
    return float2(box, words);
}

colour TrackLook(in ui.Box b, in RowSlot s, RowTrack, Pixel px)
{
    float2 at = px.local + 0.5 * b.rect.zw;
    uint row = held.rowNumber(s.slot), column = held.columnAt(at.x);
    float3 c = timeLines(Theme.colours[(s.slot & 1) == 0 ? ThemeInset : ThemeSurface].rgb, at.x);
    held.Cell cell = held.cellAt(row, column);
    if (cell.marks + cell.waits == 0) return float4(c, 1);

    float left = held.TimelineView.firstColumn + float(column) * held.ColumnWidth;
    float2 inside = float2(at.x - left, at.y);
    float3 mark = rowColour(row);
    if (held.TimelineHover.row == row && held.TimelineHover.column == column && ui.PointerState.active == ENTITY_NONE) mark = lerp(mark, float3(1, 1, 1), 0.35);
    if (cell.marks != 0) {
        float first = held.xAt(held.markAt(cell.first).time) - left, last = held.xAt(held.markAt(cell.last).time) - left;
        float2 covers = markCoverage(inside, b.rect.w, first, last, cell.count, false);
        // Right of the present: these ran before a seek back.
        bool later = at.x > held.xAt(held.TimelineView.now) + 2;
        c = lerp(c, mark, covers.x * (later ? 0.35 : 1));
        c = lerp(c, later ? Theme.colours[ThemeText].rgb : float3(0.04, 0.05, 0.08), covers.y);
    }
    if (cell.waits != 0) {
        float first = held.xAt(asfloat(cell.waitFirst)) - left, last = held.xAt(asfloat(cell.waitLast)) - left;
        float2 covers = markCoverage(inside, b.rect.w, first, last, cell.waits, true);
        c = lerp(c, mark, max(covers.x, covers.y));
    }
    return float4(c, 1);
}
