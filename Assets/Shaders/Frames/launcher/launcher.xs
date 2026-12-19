module launcher.launcher;
use engine.input;
use engine.sound;
use engine.songs;
use engine.text as text;
use launcher.play as play;

// The launcher: the player's StepMania songs listed, a chart of one played, and how it went. One screen at a time; what a
// screen shows is deleted as it is left.

/// Plays the first chart by itself when 1, the second when 2, and so on: for a run nobody is at.
[Default(0)] uniform uint demo;

enum Screen { Choose, Open, Play, Results };
enum Wish { Nothing, Again, Back };

singleton Game {
    Screen screen;
    uint chosen;
    uint lines;         // charts listed
    uint autoplay;
    uint demoed;
}

const uint PickMost = 1024u;
struct Pick { Song song; uint chart; };
pool Buffer picks[1] { type: Pick, rows: 1024 };

component Line { uint index; }
tag Detail;
tag Hint;
prefab Wall { DrawRect(float4(0, 0, 1920, 1080)); DrawOrder(0); }
prefab ChartLine : text.Words { Line; DrawOrder(1); }
prefab Label : text.Words { DrawOrder(2); }

void Start() { Open(); }
void Open(Songs s) { cmd.Spawn(Wall); listSongs(s); }

void Frame(Game g, Songs s)
{
    switch (g.screen) {
        case Screen.Choose: Choose(); break;
        case Screen.Open: if (s.chartArrived != 0u) Arrive(); break;
        case Screen.Play: Perform(); break;
        case Screen.Results: if (Left()) { Clear(); List(); } break;
    }
    text.Layout();
}

void Choose(Songs s)
{
    if (s.listArrived != 0u) { SpawnLines(); Head(); }
    if (Picked()) Clear();
    LayLines();
    ShowHint();
}

void Arrive(Songs s)
{
    if (s.found != 0u) { play.Begin(); Enter(); } else List();
}

void Perform()
{
    play.Advance();
    if (play.Over()) { Clear(); ShowCounts(); ShowTotal(); }
    switch (Asked()) {
        case Wish.Again: Clear(); Reopen(); break;
        case Wish.Back: Clear(); List(); break;
    }
}

/// Everything on screen but the wall.
void Clear(Entity e, DrawRect, !Wall) { cmd.Delete(e); }

/// Back to the list, read again: a pack copied in meanwhile is there.
void List(Game g, Songs s, Music m)
{
    g.screen = Screen.Choose;
    g.lines = 0u;
    stopMusic(m);
    listSongs(s);
}

void addSongText(inout text.Text t, SongText s) { for (uint i = 0u; i < s.count; i++) text.textPut(t, songText[s.at + i]); }

[Threads(chartRows.count)]
void SpawnLines(uint i, Game g)
{
    if (i >= PickMost) return;
    ChartRow row = chartRows[i];
    SongRow song = songRows[row.song];
    Pick pick;
    pick.song.keyLo = song.keyLo;
    pick.song.keyHi = song.keyHi;
    pick.chart = row.index;
    picks.slot(0u)[i] = pick;
    g.lines++;

    text.Text title = {};
    title.size = 34.0;
    addSongText(title, song.title);
    cmd.Spawn(ChartLine, Line(i), title);

    text.Text detail = {};
    detail.size = 26.0;
    detail.align = text.TextRight;
    addSongText(detail, song.artist);
    text.textAdd(detail, "   ");
    switch (row.difficulty) {
        case 0u: text.textAdd(detail, "Beginner "); break;
        case 1u: text.textAdd(detail, "Easy "); break;
        case 2u: text.textAdd(detail, "Medium "); break;
        case 3u: text.textAdd(detail, "Hard "); break;
        case 4u: text.textAdd(detail, "Challenge "); break;
        default: text.textAdd(detail, "Edit "); break;
    }
    text.textUint(detail, row.meter);
    cmd.Spawn(ChartLine, Line(i), detail, Detail);
}

void Head()
{
    text.Text title = {};
    title.size = 56.0;
    if (chartRows.count != 0u) text.textAdd(title, "Songs"); else text.textAdd(title, "No songs: copy StepMania packs into the packs folder");
    cmd.Spawn(Label, title, DrawRect(float4(240.0, 40.0, 1440.0, 90.0)));
    text.Text hint = {};
    hint.size = 26.0;
    hint.colour = float4(0.6, 0.65, 0.78, 1.0);
    cmd.Spawn(Label, Hint, hint, DrawRect(float4(240.0, 1000.0, 1440.0, 50.0)));
}

/// Moves through the list; true when a chart is taken, and asked for.
bool Picked(Game g, Keys k, Songs s, play.Play p)
{
    if (keyPressed(k, KeyTab)) g.autoplay = 1u - g.autoplay;
    if (g.lines == 0u) return false;
    uint was = min(g.chosen, g.lines - 1u);
    g.chosen = was;
    if (keyTyped(k, KeyUp) && was > 0u) g.chosen = was - 1u;
    if (keyTyped(k, KeyDown) && was + 1u < g.lines) g.chosen = was + 1u;
    if (g.chosen != was) playSound(SoundUp, 0.5);
    bool self = demo != 0u && g.demoed == 0u;
    if (!self && !keyPressed(k, KeyReturn)) return false;

    if (self) { g.demoed = 1u; g.autoplay = 1u; g.chosen = min(demo, g.lines) - 1u; }
    playSound(SoundSelect, 0.5);
    Pick pick = picks.slot(0u)[g.chosen];
    p.song = pick.song;
    p.pick = pick.chart;
    p.autoplay = g.autoplay;
    openChart(s, pick.song, pick.chart);
    g.screen = Screen.Open;
    return true;
}

void LayLines(in Line l, ref text.Text t, ref DrawRect r, Game g)
{
    float from = float(int(l.index) - int(g.chosen));
    r.rect = abs(from) < 7.5 ? float4(240.0, 535.0 + from * 56.0, 1440.0, 56.0) : float4(0.0, 0.0, 0.0, 0.0);
    t.colour = from == 0.0 ? float4(1.0, 0.85, 0.4, 1.0) : float4(0.82, 0.86, 0.95, 1.0 - abs(from) * 0.1);
}

void ShowHint(ref text.Text t, Hint, Game g)
{
    text.textClear(t);
    text.textAdd(t, "↑ ↓ choose    Enter play    Tab autoplay: ");
    if (g.autoplay != 0u) text.textAdd(t, "on"); else text.textAdd(t, "off");
}

void Enter(Game g) { g.screen = Screen.Play; }

void Reopen(Game g, Songs s, Music m, play.Play p)
{
    stopMusic(m);
    openChart(s, p.song, p.pick);
    g.screen = Screen.Open;
}

Wish Asked(Keys k)
{
    if (keyPressed(k, KeyR)) return Wish.Again;
    if (keyPressed(k, KeyEscape)) return Wish.Back;
    return Wish.Nothing;
}

[Threads(9)]
void ShowCounts(uint i, play.Score s)
{
    text.Text name = {};
    name.size = 36.0;
    name.colour = play.colourOf(i);
    play.addGrade(name, i);
    text.Text count = {};
    count.size = 36.0;
    count.align = text.TextRight;
    text.textUint(count, s.counts[i]);
    DrawRect r = {};
    r.rect = float4(660.0, 330.0 + 60.0 * float(i), 600.0, 60.0);
    cmd.Spawn(Label, name, r);
    cmd.Spawn(Label, count, r);
}

void ShowTotal(Game g, Music m, play.Score s)
{
    g.screen = Screen.Results;
    stopMusic(m);
    text.Text total = {};
    total.size = 110.0;
    total.align = text.TextCentre;
    text.textFixed(total, play.percentOf(s), 2u);
    text.textPut(total, 37u);
    cmd.Spawn(Label, total, DrawRect(float4(460.0, 120.0, 1000.0, 150.0)));
    text.Text combo = {};
    combo.size = 32.0;
    combo.align = text.TextCentre;
    text.textAdd(combo, "Best combo ");
    text.textUint(combo, s.best);
    text.textAdd(combo, "    Enter: back to the songs");
    cmd.Spawn(Label, combo, DrawRect(float4(460.0, 930.0, 1000.0, 60.0)));
}

bool Left(Keys k) { return keyPressed(k, KeyReturn) || keyPressed(k, KeyEscape); }

colour WallLook(Wall, Pixel px) { return float4(lerp(float3(0.05, 0.06, 0.1), float3(0.09, 0.07, 0.15), px.uv.y), 1.0); }

colour LineLook(in Line l, !Detail, ChartLine, Game g, Pixel px)
{
    float near = l.index == g.chosen ? saturate(28.0 - abs(px.local.y)) * 0.14 : 0.0;
    return float4(1.0, 0.85, 0.4, near);
}
