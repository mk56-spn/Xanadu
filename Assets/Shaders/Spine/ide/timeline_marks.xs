module ide.timeline_marks;
using engine.text as text;

// What the TIMELINE panel (ide.timeline) draws from: the marks of the game's frames, which the host sends as they come
// (IdeTimelineLink.cs), and those in view counted into cells, one for each row and ColumnWidth pixels. However many marks
// there are, a cell draws one thing. The marks are a ring of MaxMarks (4 MB); `have` says how far this world has them.

public const uint Rows = 32, Columns = 128, MaxMarks = 262144, MaxNames = 512;
const uint MaxSent = 4096, MaxWaits = 1024;
/// The rows every game has, numbered as TimelineCollect does. The game's event types come after them.
public const uint InputRow = 0, SoundRow = 1, MusicRow = 2, SpawnRow = 3, DeleteRow = 4, BeatRow = 5;
public const float ColumnWidth = 32;

/// `what` is the row in the low 8 bits, and above them its name's number, or a beat's own number.
public struct TimelineMark { uint frame; float time; uint what; uint count; };

/// The marks of one row in one column: how many things, how many marks, the first and last of them by place. Then the events
/// that wait: how many, when the first and last are due (asuint), and a name of theirs.
public struct Cell { uint count; uint marks; uint first; uint last; uint waits; uint waitFirst; uint waitLast; uint waitName; };

struct Name { uint4 first; uint4 second; };

/// (edit, the place marks were dropped from, the first mark's place, the place after the last), (the place of the marks sent,
/// how many, the names' number, how many), (rows, waiting groups, when the record starts as asuint, 0).
inbox uint4 ideTimelineAt[3];
inbox TimelineMark ideTimelineMarks[4096];
inbox Name ideTimelineNames[512];
inbox Name ideTimelineRows[32];
inbox uint ideTimelineRowNumbers[32];
/// (when they are due as asuint, what, how many, 0).
inbox uint4 ideTimelineWaits[1024];
/// (the newest edit done, the place this world has the marks up to, the names' number + 1, 0).
outbox uint4 ideTimelineAck[1];

pool Buffer marks { type: TimelineMark, rows: MaxMarks };
pool Buffer names { type: Name, rows: MaxNames };
pool Buffer cells { type: Cell, rows: 4096 };
/// How many of each name are in the cell under the pointer.
pool Buffer hoveredNames { type: uint, rows: MaxNames };

singleton TimelineData { uint edit; uint first; uint have; uint names; uint copyNames; uint from; uint visible; }

/// The time at the rows' left edge, seconds a pixel, whether the view follows the present, and where across it is kept then.
public singleton TimelineView {
    float start;
    float scale = 1.0 / 120;
    uint follow = 1;
    float nowAt = 0.75;
    float now;
    float width;
    float firstColumn;  // the first column's left edge in pixels, at or left of the rows' own
    uint shows;
}

/// The cell under the pointer; row is Rows when there is none.
public singleton TimelineHover { uint row = 32; uint column; }

public float xAt(float seconds) { return (seconds - TimelineView.start) / TimelineView.scale; }
public float timeAt(float x) { return TimelineView.start + x * TimelineView.scale; }
/// Columns keep their place in time, so marks don't move between them as the view moves.
public uint columnAt(float x) { return uint(clamp(floor((x - TimelineView.firstColumn) / ColumnWidth), 0, float(Columns - 1))); }

public uint rowCount() { return ideTimelineAt.count < 3 ? 0 : min(min(ideTimelineAt[2].x, ideTimelineRows.count), Rows); }
public uint rowNumber(uint slot) { return slot < rowCount() ? min(ideTimelineRowNumbers[slot], Rows - 1) : Rows - 1; }
/// From when on there are marks; 0 when nothing was dropped.
public float recordStart() { return ideTimelineAt.count < 3 ? 0 : asfloat(ideTimelineAt[2].z); }
public Cell cellAt(uint row, uint column) { return cells[row * Columns + column]; }
public TimelineMark markAt(uint place) { return marks[place % MaxMarks]; }

void addWords(inout text.Text t, Name n)
{
    for (uint i = 0; i < 32; i++) {
        uint4 row = i < 16 ? n.first : n.second;
        uint c = (row[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}

public void addRowName(inout text.Text t, uint slot) { if (slot < rowCount()) addWords(t, ideTimelineRows[slot]); }
public void addName(inout text.Text t, uint name) { addWords(t, names[min(name, MaxNames - 1)]); }

/// Appends what is in the cell under the pointer: up to three names, the most common first.
public void addHoveredNames(inout text.Text t, TimelineMark first)
{
    if ((first.what & 0xFF) == BeatRow) { text.textAdd(t, "beat "); text.textAdd(t, first.what >> 8); return; }
    uint shown[3];
    for (uint k = 0; k < 3; k++) {
        uint best = MaxNames;
        for (uint i = 0; i < MaxNames; i++) {
            if (hoveredNames[i] == 0 || (k > 0 && i == shown[0]) || (k > 1 && i == shown[1])) continue;
            if (best == MaxNames || hoveredNames[i] > hoveredNames[best]) best = i;
        }
        shown[k] = best;
        if (best == MaxNames) return;
        if (k > 0) text.textAdd(t, ", ");
        addName(t, best);
        if (hoveredNames[best] > 1) { text.textAdd(t, " x"); text.textAdd(t, hoveredNames[best]); }
        if (t.count > 40) return;
    }
}

/// Copies what the host sent this frame and says what this world has.
public void TakeMarks() { TakeHeader(); CopyMarks(); CopyNames(); Acknowledge(); }

void TakeHeader()
{
    TimelineData.copyNames = 0;
    if (ideTimelineAt.count < 3 || ideTimelineAt[2].x == 0) return;
    uint4 at = ideTimelineAt[0], sent = ideTimelineAt[1];
    if (at.x != TimelineData.edit) TimelineData.have = min(TimelineData.have, at.y);
    TimelineData.edit = at.x;
    TimelineData.first = at.z;
    // What was dropped before it came here is skipped.
    TimelineData.have = max(TimelineData.have, at.z);
    if (sent.x <= TimelineData.have && ideTimelineMarks.count >= sent.y) TimelineData.have = max(TimelineData.have, sent.x + sent.y);
    if (sent.z + 1 != TimelineData.names && ideTimelineNames.count >= sent.w) {
        TimelineData.names = sent.z + 1;
        TimelineData.copyNames = 1;
    }
}

[Threads(MaxSent)]
void CopyMarks(uint i)
{
    if (ideTimelineAt.count >= 3 && i < min(ideTimelineAt[1].y, ideTimelineMarks.count)) marks[(ideTimelineAt[1].x + i) % MaxMarks] = ideTimelineMarks[i];
}

[Threads(MaxNames)]
void CopyNames(uint i) { if (TimelineData.copyNames != 0 && i < ideTimelineNames.count) names[i] = ideTimelineNames[i]; }

void Acknowledge() { ideTimelineAck[0] = uint4(TimelineData.edit, TimelineData.have, TimelineData.names, 0); }

/// Counts the marks in view into cells.
public void CountMarks() { FindVisible(); ClearCells(); CountCells(); CountWaits(); }

/// The first place from which marks are at `seconds` or later.
uint placeOf(float seconds)
{
    uint low = TimelineData.first, high = TimelineData.have;
    while (low < high) {
        uint middle = low + (high - low) / 2;
        if (markAt(middle).time < seconds) low = middle + 1; else high = middle;
    }
    return low;
}

void FindVisible()
{
    TimelineData.from = placeOf(timeAt(TimelineView.firstColumn));
    TimelineData.visible = placeOf(timeAt(TimelineView.width + ColumnWidth)) - TimelineData.from;
}

[Threads(4096)]
void ClearCells(uint i)
{
    Cell none = { 0, 0, 0xFFFFFFFF, 0, 0, 0xFFFFFFFF, 0, 0 };
    cells[i] = none;
    if (i < MaxNames) hoveredNames[i] = 0;
}

[Threads(TimelineData.visible)]
void CountCells(uint i)
{
    uint place = TimelineData.from + i;
    TimelineMark m = markAt(place);
    uint row = min(m.what & 0xFF, Rows - 1), column = columnAt(xAt(m.time)), c = row * Columns + column;
    InterlockedAdd(cells[c].count, m.count);
    InterlockedAdd(cells[c].marks, 1);
    InterlockedMin(cells[c].first, place);
    InterlockedMax(cells[c].last, place);
    if (row == TimelineHover.row && column == TimelineHover.column && row != BeatRow) InterlockedAdd(hoveredNames[min(m.what >> 8, MaxNames - 1)], m.count);
}

[Threads(MaxWaits)]
void CountWaits(uint i)
{
    if (ideTimelineAt.count < 3 || i >= min(ideTimelineAt[2].y, ideTimelineWaits.count)) return;
    uint4 w = ideTimelineWaits[i];
    float x = xAt(asfloat(w.x));
    if (x < TimelineView.firstColumn || x > TimelineView.width + ColumnWidth) return;
    uint c = min(w.y & 0xFF, Rows - 1) * Columns + columnAt(x);
    InterlockedAdd(cells[c].waits, w.z);
    InterlockedMin(cells[c].waitFirst, w.x);
    InterlockedMax(cells[c].waitLast, w.x);
    InterlockedMax(cells[c].waitName, w.y >> 8);
}
