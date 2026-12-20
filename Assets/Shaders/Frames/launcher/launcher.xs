module launcher.launcher;
using engine.input;
using engine.sound;
using engine.songs;
using engine.text as text;
using launcher.play as play;

// The launcher: a list of the player's StepMania songs, 4-lane gameplay, and a results screen. Leaving a screen deletes its
// entities.

/// Starts chart number `demo` (from 1) with autoplay, for automated runs. 0 is off.
[Default(0)] uniform uint demo;

enum Screen { SongSelect, Loading, Playing, Results };
enum PlayAction { None, Restart, Quit };

singleton Game {
    Screen screen;
    uint selected;
    uint chartCount;
    uint autoplay;
    uint demoStarted;
}

const uint MaxCharts = 1024;
struct ChartChoice { Song song; uint chart; };
pool Buffer charts[1] { type: ChartChoice, rows: 1024 };

component ListRow { uint index; }
tag DetailText;
tag HintText;
prefab Background { DrawRect(float4(0, 0, 1920, 1080)); DrawOrder(0); }
prefab SongListText : text.TextLine { ListRow; DrawOrder(1); }
prefab Label : text.TextLine { DrawOrder(2); }

void Start() { Setup(); }
void Setup(Songs s) { cmd.Spawn(Background); listSongs(s); }

void Frame(Game g, Songs s)
{
    switch (g.screen) {
        case Screen.SongSelect: UpdateSongSelect(); break;
        case Screen.Loading: if (s.chartArrived != 0) FinishLoading(); break;
        case Screen.Playing: UpdatePlay(); break;
        case Screen.Results: if (LeaveResults()) { ClearScreen(); OpenSongSelect(); } break;
    }
    text.Layout();
}

void UpdateSongSelect(Songs s)
{
    if (s.listArrived != 0) { SpawnSongList(); SpawnHeader(); }
    if (HandleSongSelect()) ClearScreen();
    UpdateSongList();
    UpdateHint();
}

void FinishLoading(Songs s)
{
    if (s.found != 0) { play.StartChart(); StartPlaying(); } else OpenSongSelect();
}

void UpdatePlay()
{
    play.Update();
    if (play.IsFinished()) { ClearScreen(); SpawnJudgementCounts(); SpawnTotals(); }
    switch (ReadPlayAction()) {
        case PlayAction.Restart: ClearScreen(); RestartChart(); break;
        case PlayAction.Quit: ClearScreen(); OpenSongSelect(); break;
    }
}

/// Deletes everything that is drawn except the background.
void ClearScreen(Entity e, DrawRect, !Background) { cmd.Delete(e); }

/// Opens the song list and requests the songs again, so that newly copied packs are included.
void OpenSongSelect(Game g, Songs s, Music m)
{
    g.screen = Screen.SongSelect;
    g.chartCount = 0;
    stopMusic(m);
    listSongs(s);
}

void addSongText(inout text.Text t, SongText s) { for (uint i = 0; i < s.count; i++) text.textAddChar(t, songText[s.at + i]); }

[Threads(chartRows.count)]
void SpawnSongList(uint i, Game g)
{
    if (i >= MaxCharts) return;
    ChartRow row = chartRows[i];
    SongRow song = songRows[row.song];
    ChartChoice choice;
    choice.song.keyLo = song.keyLo;
    choice.song.keyHi = song.keyHi;
    choice.chart = row.index;
    charts.slot(0)[i] = choice;
    g.chartCount++;

    text.Text title = {};
    title.size = 34;
    addSongText(title, song.title);
    cmd.Spawn(SongListText, ListRow(i), title);

    text.Text detail = {};
    detail.size = 26;
    detail.align = text.TextRight;
    addSongText(detail, song.artist);
    text.textAdd(detail, "   ");
    switch (row.difficulty) {
        case 0: text.textAdd(detail, "Beginner "); break;
        case 1: text.textAdd(detail, "Easy "); break;
        case 2: text.textAdd(detail, "Medium "); break;
        case 3: text.textAdd(detail, "Hard "); break;
        case 4: text.textAdd(detail, "Challenge "); break;
        default: text.textAdd(detail, "Edit "); break;
    }
    text.textAdd(detail, row.meter);
    cmd.Spawn(SongListText, ListRow(i), detail, DetailText);
}

void SpawnHeader()
{
    text.Text title = {};
    title.size = 56;
    if (chartRows.count != 0) text.textAdd(title, "Songs"); else text.textAdd(title, "No songs: copy StepMania packs into the packs folder");
    cmd.Spawn(Label, title, DrawRect(float4(240, 40, 1440, 90)));
    text.Text hint = {};
    hint.size = 26;
    hint.colour = float4(0.6, 0.65, 0.78, 1);
    cmd.Spawn(Label, HintText, hint, DrawRect(float4(240, 1000, 1440, 50)));
}

/// Handles input on the song list. Returns true when a chart was chosen.
bool HandleSongSelect(Game g, Keys k, Songs s, play.Play p)
{
    if (keyPressed(k, KeyTab)) g.autoplay = 1 - g.autoplay;
    if (g.chartCount == 0) return false;
    uint previous = min(g.selected, g.chartCount - 1);
    g.selected = previous;
    if (keyTyped(k, KeyUp) && previous > 0) g.selected = previous - 1;
    if (keyTyped(k, KeyDown) && previous + 1 < g.chartCount) g.selected = previous + 1;
    if (g.selected != previous) playSound(SoundUp, 0.5);
    bool isDemo = demo != 0 && g.demoStarted == 0;
    if (!isDemo && !keyPressed(k, KeyReturn)) return false;

    if (isDemo) { g.demoStarted = 1; g.autoplay = 1; g.selected = min(demo, g.chartCount) - 1; }
    playSound(SoundSelect, 0.5);
    ChartChoice choice = charts.slot(0)[g.selected];
    p.song = choice.song;
    p.chartIndex = choice.chart;
    p.autoplay = g.autoplay;
    openChart(s, choice.song, choice.chart);
    g.screen = Screen.Loading;
    return true;
}

void UpdateSongList(in ListRow l, ref text.Text t, ref DrawRect r, Game g)
{
    float offset = float(int(l.index) - int(g.selected));
    r.rect = abs(offset) < 7.5 ? float4(240, 535 + offset * 56, 1440, 56) : float4(0, 0, 0, 0);
    t.colour = offset == 0 ? float4(1, 0.85, 0.4, 1) : float4(0.82, 0.86, 0.95, 1 - abs(offset) * 0.1);
}

void UpdateHint(ref text.Text t, HintText, Game g)
{
    text.textClear(t);
    text.textAdd(t, "↑ ↓ select    Enter play    Tab autoplay: ");
    if (g.autoplay != 0) text.textAdd(t, "on"); else text.textAdd(t, "off");
}

void StartPlaying(Game g) { g.screen = Screen.Playing; }

void RestartChart(Game g, Songs s, Music m, play.Play p)
{
    stopMusic(m);
    openChart(s, p.song, p.chartIndex);
    g.screen = Screen.Loading;
}

PlayAction ReadPlayAction(Keys k)
{
    if (keyPressed(k, KeyR)) return PlayAction.Restart;
    if (keyPressed(k, KeyEscape)) return PlayAction.Quit;
    return PlayAction.None;
}

[Threads(9)]
void SpawnJudgementCounts(uint i, play.Score s)
{
    text.Text name = {};
    name.size = 36;
    name.colour = play.gradeColour(i);
    play.textAddGrade(name, i);
    text.Text count = {};
    count.size = 36;
    count.align = text.TextRight;
    text.textAdd(count, s.counts[i]);
    DrawRect r = {};
    r.rect = float4(660, 330 + 60 * float(i), 600, 60);
    cmd.Spawn(Label, name, r);
    cmd.Spawn(Label, count, r);
}

void SpawnTotals(Game g, Music m, play.Score s)
{
    g.screen = Screen.Results;
    stopMusic(m);
    text.Text total = {};
    total.size = 110;
    total.align = text.TextCentre;
    text.textAddFixed(total, play.scorePercent(s), 2);
    text.textAddChar(total, 37);
    cmd.Spawn(Label, total, DrawRect(float4(460, 120, 1000, 150)));
    text.Text combo = {};
    combo.size = 32;
    combo.align = text.TextCentre;
    text.textAdd(combo, "Best combo ");
    text.textAdd(combo, s.best);
    text.textAdd(combo, "    Enter: back to the song list");
    cmd.Spawn(Label, combo, DrawRect(float4(460, 930, 1000, 60)));
}

bool LeaveResults(Keys k) { return keyPressed(k, KeyReturn) || keyPressed(k, KeyEscape); }

colour BackgroundLook(Background, Pixel px) { return float4(lerp(float3(0.05, 0.06, 0.1), float3(0.09, 0.07, 0.15), px.uv.y), 1); }

colour SelectedRowLook(in ListRow l, !DetailText, SongListText, Game g, Pixel px)
{
    float near = l.index == g.selected ? saturate(28 - abs(px.local.y)) * 0.14 : 0;
    return float4(1, 0.85, 0.4, near);
}
