module launcher.play;
using engine.input;
using engine.sound;
using engine.songs;
using engine.text as text;

// Gameplay for one 4-lane chart, judged with StepMania's default timing windows. Notes are stored twice: as entities, which
// scroll and are drawn, and in `chart`, sorted by time, so that a lane can find the notes near a press quickly.

/// Scroll speed in pixels per second.
[Default(1100)] uniform float scrollSpeed;

/// Grades: the six tap grades from best to worst, then holds and mines.
public const uint Marvelous = 0, Perfect = 1, Great = 2, Good = 3, Boo = 4, Miss = 5, HoldOk = 6, HoldDropped = 7, MineHit = 8;

// StepMania's default timing windows, in seconds before or after the note, and how long a hold or roll survives without input.
static const float GradeWindows[5] = { 0.0225, 0.045, 0.090, 0.135, 0.180 };
const float MaxWindow = 0.180, WindowMine = 0.090, LifeHold = 0.250, LifeRoll = 0.500;
// Points per grade. The percentage is the total over the maximum, which is 3 per note and 3 more per hold.
static const int GradePoints[9] = { 3, 2, 1, 0, 0, 0, 3, 0, -2 };

const uint MaxChartNotes = 16384;
const float LaneWidth = 130, HitLine = 900, PlayfieldLeft = 700, NoteHeight = 44;
const float LeadIn = 2, LeadOut = 1.5;
/// What no key decides is judged this many seconds late: a key pressed just before a frame may only reach the next.
const float InputDelay = 0.005;
const float Never = 1e9;

struct ChartNote { float time; float end; uint lane; uint kind; Entity note; uint done; uint pad; };
pool Buffer chart { type: ChartNote, rows: MaxChartNotes };

/// The chart being played and the current song time.
public singleton Play {
    Song song;
    uint chartIndex;
    uint autoplay;
    uint notes;
    uint endTimeMs;     // when the last note ends
    float time;         // song time in seconds; negative before the song starts
}

public singleton Score {
    uint counts[9];
    int points;
    int possible;
    uint combo; uint best;
    uint hits; uint breaks; uint worstGrade;    // in this frame; worstGrade is the grade + 1, 0 is none
    uint shownGrade; float gradeTimeLeft;       // the grade on screen and the seconds until it disappears
}

/// `next` is the first note not yet judged or missed, `holding` the hold being held + 1 (0 is none), which is dropped at the
/// song time `dropAt`. The lane is judged up to `judgedTo`.
component Lane { uint index; uint next; uint holding; float dropAt; float flash; uint held; float judgedTo; }
component NoteTime { float time; float end; }
component NoteKind { uint lane; uint kind; }
component Hud { uint kind; }
const uint HudCombo = 0, HudGrade = 1, HudPercent = 2;

/// Everything a chart puts on the screen.
tag OfChart;
prefab Playfield { OfChart; DrawRect(float4(700, 0, 520, 1080)); DrawOrder(1); }
prefab Receptor { OfChart; Lane; DrawRect; DrawOrder(2); }
prefab Note { OfChart; NoteTime; NoteKind; DrawRect; DrawOrder(3); }
prefab HudText : text.TextLine { OfChart; Hud; DrawOrder(4); }

event Judged { uint grade; }

/// Sets up the chart that arrived this frame. Call it in the frame Songs.chartArrived is 1.
public void StartChart() { SpawnPlayfield(); SpawnNotes(); }

/// Takes the chart off the screen.
public void Clear(Entity e, OfChart) { cmd.Delete(e); }

/// Runs one frame of gameplay.
public void Update()
{
    UpdateSongTime();
    JudgeLanes();
    CountJudgements();
    UpdateCombo();
    ScrollNotes();
    UpdateHud();
}

/// Whether the last note has passed or the song has ended.
public bool isFinished() { return Play.time > float(Play.endTimeMs) * 0.001 + LeadOut || (Music.playing == 0 && Music.position > 1); }

void SpawnPlayfield()
{
    Score = Score {};
    Play.notes = min(noteRows.count, MaxChartNotes);
    Play.endTimeMs = 0;
    Play.time = -LeadIn;
    playSong(Play.song, 0.8, -LeadIn);
    cmd.Spawn(Playfield);
    for (uint i = 0; i < 4; i++) {
        Lane l = {};
        l.index = i;
        l.judgedTo = -LeadIn;
        cmd.Spawn(Receptor, l, DrawRect(float4(PlayfieldLeft + LaneWidth * float(i), HitLine - 0.5 * NoteHeight, LaneWidth, NoteHeight)));
    }
    cmd.Spawn(HudText, Hud(HudCombo), text.Text(size: 96, align: text.TextCentre), DrawRect(float4(PlayfieldLeft, 380, 520, 130)));
    cmd.Spawn(HudText, Hud(HudGrade), text.Text(size: 48, align: text.TextCentre), DrawRect(float4(PlayfieldLeft, 500, 520, 80)));
    cmd.Spawn(HudText, Hud(HudPercent), text.Text(size: 40, align: text.TextCentre), DrawRect(float4(1260, 40, 400, 60)));
}

[Threads(noteRows.count)]
void SpawnNotes(uint i)
{
    if (i >= MaxChartNotes) return;
    NoteRow row = noteRows[i];
    bool longer = row.kind == NoteHold || row.kind == NoteRoll;
    ChartNote n;
    n.time = rowToSeconds(row.row, Songs.offset);
    n.end = longer ? rowToSeconds(row.endRow, Songs.offset) : n.time;
    n.lane = uint(row.lane);
    n.kind = row.kind;
    n.done = isWarped(row.row) ? 1 : 0;
    n.note = ENTITY_NONE;
    n.pad = 0;
    if (n.done == 0) {
        Entity e = cmd.Spawn(Note, NoteTime(n.time, n.end), NoteKind(n.lane, n.kind));
        n.note = e;
        Play.endTimeMs = max(Play.endTimeMs, uint(max(n.end, 0) * 1000));
        if (n.kind != NoteMine) Score.possible += longer ? 6 : 3;
    }
    chart[i] = n;
}

/// The song time of a row. A delay on the row itself comes before its notes; a stop comes after them.
float rowToSeconds(int row, float offset)
{
    float t = -offset, secondsPerRow = 0;
    int at = 0, warpEnd = 0;
    for (uint i = 0; i < segmentRows.count; i++) {
        SegmentRow s = segmentRows[i];
        if (s.row > row) break;
        t += float(max(0, s.row - max(at, warpEnd))) * secondsPerRow;
        at = s.row;
        if (s.kind == SegmentBpm) secondsPerRow = 60 / (s.value * float(RowsPerBeat));
        else if (s.kind == SegmentDelay || (s.kind == SegmentStop && s.row < row)) t += s.value;
        else if (s.kind == SegmentWarp) warpEnd = max(warpEnd, s.row + int(s.value));
    }
    return t + float(max(0, row - max(at, warpEnd))) * secondsPerRow;
}

/// Whether a row is skipped by a warp, so its notes can't be hit. Rows with a stop or delay are never skipped.
bool isWarped(int row)
{
    bool inside = false;
    for (uint i = 0; i < segmentRows.count; i++) {
        SegmentRow s = segmentRows[i];
        if (s.row > row) break;
        if (s.kind == SegmentWarp && row < s.row + int(s.value)) inside = true;
        if (s.row == row && (s.kind == SegmentStop || s.kind == SegmentDelay)) return false;
    }
    return inside;
}

/// Follows the song. It starts below 0 and counts up to its first note.
void UpdateSongTime() { Play.time = Music.position; }

uint laneKey(uint lane) { return lane == 0 ? KeyD : lane == 1 ? KeyF : lane == 2 ? KeyJ : KeyK; }

/// Takes each lane through its key changes in the order they happened, each at its own song time, so that a frame's length
/// changes nothing. What no key decides (holds that end, mines, misses) is judged up to each change, then up to now.
void JudgeLanes(ref Lane l)
{
    l.flash = max(l.flash - dt * 8, 0);
    if (Play.autoplay != 0) { autoPlay(l); return; }
    for (uint i = 0; i < min(buttonChanges.count, 64); i++) {
        ButtonChange b = buttonChanges[i];
        if (b.code != laneKey(l.index) || !isInSong(b.songCommand)) continue;
        judgeUpTo(l, b.songTime);
        if (b.down != 0) pressLane(l, b.songTime); else releaseLane(l, b.songTime);
    }
    judgeUpTo(l, Play.time - InputDelay * Music.speed);
}

/// Presses every note at its exact time.
void autoPlay(inout Lane l)
{
    l.held = 0;
    for (uint i = l.next; i < Play.notes; i++) {
        ChartNote n = chart[i];
        if (n.time > Play.time) break;
        if (n.lane != l.index || n.done != 0 || n.kind == NoteMine) continue;
        judgeUpTo(l, n.time);
        pressLane(l, n.time);
        l.held = 0;
        l.dropAt = Never;
    }
    judgeUpTo(l, Play.time);
    l.held = l.holding != 0 ? 1 : 0;
}

/// The key goes down: judges the nearest note in the lane within the timing window.
void pressLane(inout Lane l, float time)
{
    float nearest = MaxWindow;
    uint found = MaxChartNotes;
    for (uint i = l.next; i < Play.notes; i++) {
        ChartNote n = chart[i];
        if (n.time > time + MaxWindow) break;
        float difference = abs(n.time - time);
        if (n.lane != l.index || n.done != 0 || difference > nearest || (n.kind == NoteMine && difference > WindowMine)) continue;
        nearest = difference;
        found = i;
    }
    l.flash = 1;
    l.held = 1;
    if (found != MaxChartNotes) {
        ChartNote hit = chart[found];
        chart[found].done = 1;
        uint grade = MineHit;
        if (hit.kind != NoteMine)
            for (grade = 0; grade < Boo && nearest > GradeWindows[grade]; grade++) { }
        cmd.Emit(Judged(grade));
        if (hit.kind == NoteHold || hit.kind == NoteRoll) l.holding = found + 1;
        else cmd.Delete(hit.note);
    }
    if (l.holding != 0) l.dropAt = chart[l.holding - 1].kind == NoteRoll ? time + LifeRoll * Music.speed : Never;
}

/// The key comes up: a hold survives for a while. A roll only lives from press to press.
void releaseLane(inout Lane l, float time)
{
    l.held = 0;
    if (l.holding != 0 && chart[l.holding - 1].kind != NoteRoll) l.dropAt = time + LifeHold * Music.speed;
}

/// Judges what happens by itself up to `time`, the key staying as it is: the hold ends or is dropped, a mine passes under a
/// held key, and notes are missed.
void judgeUpTo(inout Lane l, float time)
{
    if (l.holding != 0) {
        ChartNote h = chart[l.holding - 1];
        if (min(h.end, l.dropAt) <= time) {
            cmd.Emit(Judged(l.dropAt < h.end ? HoldDropped : HoldOk));
            cmd.Delete(h.note);
            l.holding = 0;
        }
    }

    for (uint i = l.next; i < Play.notes; i++) {
        ChartNote n = chart[i];
        if (n.time > time) break;
        bool missed = time > n.time + MaxWindow;
        if (n.lane == l.index && n.done == 0) {
            bool hitMine = n.kind == NoteMine && l.held != 0 && n.time > l.judgedTo;
            if (hitMine || missed) {
                chart[i].done = 1;
                cmd.Delete(n.note);
                if (hitMine) cmd.Emit(Judged(MineHit));
                else if (n.kind != NoteMine) cmd.Emit(Judged(Miss));
            }
        }
        if (missed) l.next = i + 1;
    }
    l.judgedTo = max(l.judgedTo, time);
}

void CountJudgements(Judged j)
{
    Score.counts[j.grade]++;
    Score.points += GradePoints[j.grade];
    if (j.grade <= Great) Score.hits++;
    else if (j.grade <= Miss) Score.breaks++;
    if (j.grade <= Miss) Score.worstGrade = max(Score.worstGrade, j.grade + 1);
}

void UpdateCombo()
{
    Score.combo = Score.breaks != 0 ? 0 : Score.combo + Score.hits;
    Score.best = max(Score.best, Score.combo);
    Score.gradeTimeLeft = max(Score.gradeTimeLeft - dt, 0);
    if (Score.worstGrade != 0) { Score.shownGrade = Score.worstGrade - 1; Score.gradeTimeLeft = 0.6; }
    Score.hits = 0;
    Score.breaks = 0;
    Score.worstGrade = 0;
}

void ScrollNotes(in NoteTime n, in NoteKind k, ref DrawRect r)
{
    float head = HitLine - (n.time - Play.time) * scrollSpeed, tail = HitLine - (n.end - Play.time) * scrollSpeed;
    if (n.end > n.time) head = min(head, max(HitLine, tail));
    bool visible = head > -NoteHeight && tail < 1080 + NoteHeight;
    r.rect = visible ? float4(PlayfieldLeft + LaneWidth * float(k.lane), tail - 0.5 * NoteHeight, LaneWidth, head - tail + NoteHeight) : float4(0, 0, 0, 0);
}

public float scorePercent() { return Score.possible > 0 ? 100 * float(max(Score.points, 0)) / float(Score.possible) : 0; }

public void textAddGrade(inout text.Text t, uint grade)
{
    switch (grade) {
        case Marvelous: text.textAdd(t, "Marvelous"); break;
        case Perfect: text.textAdd(t, "Perfect"); break;
        case Great: text.textAdd(t, "Great"); break;
        case Good: text.textAdd(t, "Good"); break;
        case Boo: text.textAdd(t, "Boo"); break;
        case Miss: text.textAdd(t, "Miss"); break;
        case HoldOk: text.textAdd(t, "Held"); break;
        case HoldDropped: text.textAdd(t, "Dropped"); break;
        default: text.textAdd(t, "Mines"); break;
    }
}

public float4 gradeColour(uint grade)
{
    static const float3 colours[9] = {
        float3(0.55, 0.9, 1), float3(1, 0.85, 0.35), float3(0.45, 0.95, 0.5), float3(0.45, 0.6, 1), float3(0.8, 0.5, 1),
        float3(1, 0.35, 0.35), float3(0.75, 0.95, 0.75), float3(0.8, 0.6, 0.6), float3(1, 0.5, 0.3)
    };
    return float4(colours[min(grade, 8)], 1);
}

void UpdateHud(ref text.Text t, in Hud h)
{
    text.textClear(t);
    if (h.kind == HudCombo && Score.combo > 1) text.textAdd(t, Score.combo);
    if (h.kind == HudGrade && Score.gradeTimeLeft > 0) { textAddGrade(t, Score.shownGrade); t.colour = gradeColour(Score.shownGrade); }
    if (h.kind == HudPercent) { text.textAddFixed(t, scorePercent(), 2); text.textAddChar(t, '%'); }
}

/// Signed distance to a rounded box centred at 0; negative is inside.
float roundedBoxDistance(float2 offset, float2 size, float radius)
{
    float2 q = abs(offset) - 0.5 * size + radius;
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
}

float3 laneColour(uint lane) { return lane == 0 || lane == 3 ? float3(0.95, 0.96, 1) : float3(0.4, 0.75, 1); }

colour PlayfieldLook(Playfield, Pixel px)
{
    float line = min(abs(frac(px.uv.x * 4 + 0.5) - 0.5) * LaneWidth, 4);
    return float4(lerp(float3(0.16, 0.18, 0.26), float3(0.045, 0.05, 0.075), saturate(line)), 0.96);
}

colour ReceptorLook(in Lane l, Receptor, Pixel px)
{
    float d = roundedBoxDistance(px.local, float2(LaneWidth - 12, NoteHeight - 4), 12);
    float brightness = max(l.flash, l.held != 0 ? 0.35 : 0);
    float ring = saturate(2 - abs(d + 2));
    return float4(lerp(float3(0.5, 0.55, 0.7), laneColour(l.index), brightness), max(ring, saturate(0.5 - d) * brightness * 0.6));
}

colour NoteLook(in NoteTime n, in NoteKind k, in DrawRect r, Note, Pixel px)
{
    float2 fromHead = px.local - float2(0, 0.5 * (r.rect.w - NoteHeight));
    if (k.kind == NoteMine) {
        float d = length(fromHead) - 0.42 * NoteHeight;
        return float4(lerp(float3(1, 0.25, 0.2), float3(0.2, 0.05, 0.05), saturate(0.5 - d - 5)), saturate(0.5 - d));
    }
    float head = saturate(0.5 - roundedBoxDistance(fromHead, float2(LaneWidth - 12, NoteHeight - 8), 10));
    float body = n.end > n.time ? saturate(0.5 - roundedBoxDistance(px.local, float2(LaneWidth - 44, r.rect.w - NoteHeight + 20), 10)) : 0;
    float3 tint = laneColour(k.lane);
    float3 trail = k.kind == NoteRoll ? tint * (0.35 + 0.25 * step(0.5, frac(px.local.y / 24))) : tint * 0.5;
    return float4(lerp(trail, tint, head), max(head, body * 0.9));
}
