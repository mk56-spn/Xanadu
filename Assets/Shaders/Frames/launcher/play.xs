module launcher.play;
using engine.input;
using engine.sound;
using engine.songs;
using engine.text as text;

// One 4-lane chart played to its song: its rows become notes, presses are judged on StepMania's default windows, and Score
// keeps the result. The notes are kept twice: as entities, which scroll and are drawn, and in `chart` in time order, where
// a lane finds the ones near a press without looking at the rest.

/// Pixels a second the notes fall.
[Default(1100)] uniform float scrollSpeed;

/// What a note came to, best first; the last three are a hold's end and a mine stepped on.
public const uint Marvelous = 0, Perfect = 1, Great = 2, Good = 3, Boo = 4, Miss = 5, Held = 6, LetGo = 7, Mined = 8;

// StepMania's default windows, seconds either side of the note, and how long a hold or a roll lasts let go.
static const float Windows[5] = { 0.0225, 0.045, 0.090, 0.135, 0.180 };
const float WindowLast = 0.180, WindowMine = 0.090, LifeHold = 0.250, LifeRoll = 0.500;
// Its percentage: points a grade, over three for every note and every hold.
static const int Points[9] = { 3, 2, 1, 0, 0, 0, 3, 0, -2 };

const uint ChartMost = 16384;
const float LaneWidth = 130, HitLine = 900, BoardLeft = 700, NoteHeight = 44;
const float LeadIn = 2, LeadOut = 1.5;

struct ChartNote { float at; float end; uint lane; uint kind; Entity note; uint done; uint pad; };
pool Buffer chart[1] { type: ChartNote, rows: 16384 };

/// The chart being played and where its song is.
public singleton Play {
    Song song;
    uint pick;
    uint autoplay;
    uint notes;
    uint endsAt;        // milliseconds into the song its last note ends
    float lead;         // seconds until the song starts
    float time;
    float before;       // time, a frame ago
    Entity lanes[4];
}

public singleton Score {
    uint counts[9];
    int points;
    int possible;
    uint combo; uint best;
    uint hits; uint breaks; uint worst;     // this frame's
    uint shown; float shownFor;             // the grade on screen, and for how much longer
}

component Lane { uint index; uint next; uint holding; float life; float flash; uint held; }
component NoteAt { float at; float end; }
component NoteKind { uint lane; uint kind; }
component Hud { uint shows; }
const uint HudCombo = 0, HudGrade = 1, HudPercent = 2;

prefab Board { DrawRect(float4(700, 0, 520, 1080)); DrawOrder(1); }
prefab Receptor { Lane; DrawRect; DrawOrder(2); }
prefab Note { NoteAt; NoteKind; DrawRect; DrawOrder(3); }
prefab HudLine : text.Words { Hud; DrawOrder(4); }

event Press { Entity lane; float at; }
event Judged { uint grade; }

/// The chart that arrived this frame is on the board, its song about to start.
public void Begin() { SetBoard(); SpawnNotes(); }

/// The song a frame further on: presses judged, the score kept, everything in its place.
public void Advance(Play p)
{
    FollowSong();
    if (p.autoplay != 0) PressNotes(); else PressKeys();
    JudgePresses();
    PassNotes();
    CountJudgements();
    KeepCombo();
    ScrollNotes();
    ShowHud();
}

/// Whether the chart is done: its last note is behind, or its song ran out.
public bool Over(Play p, Music m) { return p.time > float(p.endsAt) * 0.001 + LeadOut || (p.lead <= 0 && m.playing == 0 && m.heard > 1); }

void SetBoard(Play p, Score s)
{
    s = Score {};
    p.notes = min(noteRows.count, ChartMost);
    p.endsAt = 0;
    p.lead = LeadIn;
    p.time = -LeadIn;
    p.before = -LeadIn;
    cmd.Spawn(Board);
    for (uint i = 0; i < 4; i++) {
        Lane l = {};
        l.index = i;
        Entity e = cmd.Spawn(Receptor, l, DrawRect(float4(BoardLeft + LaneWidth * float(i), HitLine - 0.5 * NoteHeight, LaneWidth, NoteHeight)));
        p.lanes[i] = e;
    }
    text.Text big = hudText(96), middle = hudText(48), small = hudText(40);
    cmd.Spawn(HudLine, Hud(HudCombo), big, DrawRect(float4(BoardLeft, 380, 520, 130)));
    cmd.Spawn(HudLine, Hud(HudGrade), middle, DrawRect(float4(BoardLeft, 500, 520, 80)));
    cmd.Spawn(HudLine, Hud(HudPercent), small, DrawRect(float4(1260, 40, 400, 60)));
}

text.Text hudText(float size)
{
    text.Text t = {};
    t.size = size;
    t.align = text.TextCentre;
    return t;
}

[Threads(noteRows.count)]
void SpawnNotes(uint i, Play p, Songs songs, Score s)
{
    if (i >= ChartMost) return;
    NoteRow row = noteRows[i];
    bool longer = row.kind == NoteHold || row.kind == NoteRoll;
    ChartNote n;
    n.at = timeOfRow(row.row, songs.offset);
    n.end = longer ? timeOfRow(row.endRow, songs.offset) : n.at;
    n.lane = uint(row.lane);
    n.kind = row.kind;
    n.done = warped(row.row) ? 1 : 0;
    n.note = ENTITY_NONE;
    n.pad = 0;
    if (n.done == 0) {
        Entity e = cmd.Spawn(Note, NoteAt(n.at, n.end), NoteKind(n.lane, n.kind));
        n.note = e;
        p.endsAt = max(p.endsAt, uint(max(n.end, 0) * 1000));
        if (n.kind != NoteMine) s.possible += longer ? 6 : 3;
    }
    chart.slot(0)[i] = n;
}

/// When a row is heard: every tempo, delay, stop and warp before it. A delay on the row itself holds its notes, a stop doesn't.
float timeOfRow(int row, float offset)
{
    float t = -offset, spr = 0;       // seconds a row
    int at = 0, warpEnd = 0;
    for (uint i = 0; i < segmentRows.count; i++) {
        SegmentRow s = segmentRows[i];
        if (s.row > row) break;
        t += float(max(0, s.row - max(at, warpEnd))) * spr;
        at = s.row;
        if (s.kind == SegmentBpm) spr = 60 / (s.value * float(RowsPerBeat));
        else if (s.kind == SegmentDelay || (s.kind == SegmentStop && s.row < row)) t += s.value;
        else if (s.kind == SegmentWarp) warpEnd = max(warpEnd, s.row + int(s.value));
    }
    return t + float(max(0, row - max(at, warpEnd))) * spr;
}

/// Whether a row passes in no time, so its notes can't be hit: in a warp, with no stop or delay to stand on.
bool warped(int row)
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

/// The song's time, the player's ears': before it starts, the seconds left.
void FollowSong(Play p, Music m)
{
    p.before = p.time;
    if (p.lead > 0) {
        p.lead -= dt;
        p.time = -max(p.lead, 0);
        if (p.lead <= 0) playSong(m, p.song, 0.8, 0);
        return;
    }
    p.time = m.heard;
}

uint keyOfLane(uint lane) { return lane == 0 ? KeyD : lane == 1 ? KeyF : lane == 2 ? KeyJ : KeyK; }

void PressKeys(KeyPress k, Play p)
{
    for (uint i = 0; i < 4; i++)
        if (k.code == keyOfLane(i)) cmd.Emit(Press(p.lanes[i], p.time - k.ago));
}

/// Autoplay: each note pressed at its own time.
void PressNotes(Entity e, in Lane l, Play p)
{
    for (uint i = l.next; i < p.notes; i++) {
        ChartNote n = chart.slot(0)[i];
        if (n.at > p.time) break;
        if (n.lane == l.index && n.done == 0 && n.kind != NoteMine) cmd.Emit(Press(e, n.at));
    }
}

/// Each press takes the nearest note of its lane it can still reach.
void JudgePresses(ref Lane l, Press[] presses, Play p)
{
    for (uint k = 0; k < presses.count; k++) {
        float at = presses[k].at, nearest = WindowLast;
        uint found = ChartMost;
        for (uint i = l.next; i < p.notes; i++) {
            ChartNote n = chart.slot(0)[i];
            if (n.at > at + WindowLast) break;
            float away = abs(n.at - at);
            if (n.lane != l.index || n.done != 0 || away > nearest || (n.kind == NoteMine && away > WindowMine)) continue;
            nearest = away;
            found = i;
        }
        l.flash = 1;
        if (l.holding != 0 && chart.slot(0)[l.holding - 1].kind == NoteRoll) l.life = 1;
        if (found == ChartMost) continue;

        ChartNote hit = chart.slot(0)[found];
        chart.slot(0)[found].done = 1;
        uint grade = Mined;
        if (hit.kind != NoteMine)
            for (grade = 0; grade < Boo && nearest > Windows[grade]; grade++) { }
        cmd.Emit(Judged(grade));
        if (hit.kind == NoteHold || hit.kind == NoteRoll) {
            l.holding = found + 1;
            l.life = 1;
        } else cmd.Delete(hit.note);
    }
}

/// What time itself decides: a hold kept or let go, a mine under a held key, a note gone by.
void PassNotes(ref Lane l, Keys k, Play p)
{
    bool held = p.autoplay != 0 ? l.holding != 0 : keyHeld(k, keyOfLane(l.index));
    l.held = held ? 1 : 0;
    l.flash = max(l.flash - dt * 8, 0);

    if (l.holding != 0) {
        ChartNote h = chart.slot(0)[l.holding - 1];
        bool roll = h.kind == NoteRoll;
        l.life = held && (!roll || p.autoplay != 0) ? 1 : l.life - dt / (roll ? LifeRoll : LifeHold);
        if (l.life <= 0 || p.time >= h.end) {
            cmd.Emit(Judged(l.life <= 0 ? LetGo : Held));
            cmd.Delete(h.note);
            l.holding = 0;
        }
    }

    for (uint i = l.next; i < p.notes; i++) {
        ChartNote n = chart.slot(0)[i];
        if (n.at > p.time) break;
        bool gone = p.time > n.at + WindowLast;
        if (n.lane == l.index && n.done == 0) {
            bool stepped = n.kind == NoteMine && held && n.at > p.before;
            if (stepped || gone) {
                chart.slot(0)[i].done = 1;
                cmd.Delete(n.note);
                if (stepped) cmd.Emit(Judged(Mined));
                else if (n.kind != NoteMine) cmd.Emit(Judged(Miss));
            }
        }
        if (gone) l.next = i + 1;
    }
}

void CountJudgements(Judged j, Score s)
{
    s.counts[j.grade]++;
    s.points += Points[j.grade];
    if (j.grade <= Great) s.hits++;
    else if (j.grade <= Miss) s.breaks++;
    if (j.grade <= Miss) s.worst = max(s.worst, j.grade + 1);
}

void KeepCombo(Score s)
{
    s.combo = s.breaks != 0 ? 0 : s.combo + s.hits;
    s.best = max(s.best, s.combo);
    s.shownFor = max(s.shownFor - dt, 0);
    if (s.worst != 0) { s.shown = s.worst - 1; s.shownFor = 0.6; }
    s.hits = 0;
    s.breaks = 0;
    s.worst = 0;
}

void ScrollNotes(in NoteAt n, in NoteKind k, ref DrawRect r, Play p)
{
    float head = HitLine - (n.at - p.time) * scrollSpeed, tail = HitLine - (n.end - p.time) * scrollSpeed;
    if (n.end > n.at) head = min(head, max(HitLine, tail));
    bool seen = head > -NoteHeight && tail < 1080 + NoteHeight;
    r.rect = seen ? float4(BoardLeft + LaneWidth * float(k.lane), tail - 0.5 * NoteHeight, LaneWidth, head - tail + NoteHeight) : float4(0, 0, 0, 0);
}

public float percentOf(Score s) { return s.possible > 0 ? 100 * float(max(s.points, 0)) / float(s.possible) : 0; }

public void addGrade(inout text.Text t, uint grade)
{
    switch (grade) {
        case Marvelous: text.textAdd(t, "Marvelous"); break;
        case Perfect: text.textAdd(t, "Perfect"); break;
        case Great: text.textAdd(t, "Great"); break;
        case Good: text.textAdd(t, "Good"); break;
        case Boo: text.textAdd(t, "Boo"); break;
        case Miss: text.textAdd(t, "Miss"); break;
        case Held: text.textAdd(t, "Held"); break;
        case LetGo: text.textAdd(t, "Let go"); break;
        default: text.textAdd(t, "Mines"); break;
    }
}

public float4 colourOf(uint grade)
{
    static const float3 colours[9] = {
        float3(0.55, 0.9, 1), float3(1, 0.85, 0.35), float3(0.45, 0.95, 0.5), float3(0.45, 0.6, 1), float3(0.8, 0.5, 1),
        float3(1, 0.35, 0.35), float3(0.75, 0.95, 0.75), float3(0.8, 0.6, 0.6), float3(1, 0.5, 0.3)
    };
    return float4(colours[min(grade, 8)], 1);
}

void ShowHud(ref text.Text t, in Hud h, Score s)
{
    text.textClear(t);
    if (h.shows == HudCombo && s.combo > 1) text.textAdd(t, s.combo);
    if (h.shows == HudGrade && s.shownFor > 0) { addGrade(t, s.shown); t.colour = colourOf(s.shown); }
    if (h.shows == HudPercent) { text.textFixed(t, percentOf(s), 2); text.textPut(t, 37); }
}

/// Distance inside (negative) or outside a box with round corners, from its centre.
float roundBox(float2 at, float2 size, float radius)
{
    float2 q = abs(at) - 0.5 * size + radius;
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - radius;
}

float3 laneColour(uint lane) { return lane == 0 || lane == 3 ? float3(0.95, 0.96, 1) : float3(0.4, 0.75, 1); }

colour BoardLook(Board, Pixel px)
{
    float line = min(abs(frac(px.uv.x * 4 + 0.5) - 0.5) * LaneWidth, 4);
    return float4(lerp(float3(0.16, 0.18, 0.26), float3(0.045, 0.05, 0.075), saturate(line)), 0.96);
}

colour ReceptorLook(in Lane l, Receptor, Pixel px)
{
    float d = roundBox(px.local, float2(LaneWidth - 12, NoteHeight - 4), 12);
    float lit = max(l.flash, l.held != 0 ? 0.35 : 0);
    float ring = saturate(2 - abs(d + 2));
    return float4(lerp(float3(0.5, 0.55, 0.7), laneColour(l.index), lit), max(ring, saturate(0.5 - d) * lit * 0.6));
}

colour NoteLook(in NoteAt n, in NoteKind k, in DrawRect r, Note, Pixel px)
{
    float2 fromHead = px.local - float2(0, 0.5 * (r.rect.w - NoteHeight));
    if (k.kind == NoteMine) {
        float d = length(fromHead) - 0.42 * NoteHeight;
        return float4(lerp(float3(1, 0.25, 0.2), float3(0.2, 0.05, 0.05), saturate(0.5 - d - 5)), saturate(0.5 - d));
    }
    float head = saturate(0.5 - roundBox(fromHead, float2(LaneWidth - 12, NoteHeight - 8), 10));
    float body = n.end > n.at ? saturate(0.5 - roundBox(px.local, float2(LaneWidth - 44, r.rect.w - NoteHeight + 20), 10)) : 0;
    float3 tint = laneColour(k.lane);
    float3 trail = k.kind == NoteRoll ? tint * (0.35 + 0.25 * step(0.5, frac(px.local.y / 24))) : tint * 0.5;
    return float4(lerp(trail, tint, head), max(head, body * 0.9));
}
