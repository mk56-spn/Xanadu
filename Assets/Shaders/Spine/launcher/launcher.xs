module launcher.launcher;
using engine.actions as actions;
using engine.sound;
using engine.songs;
using engine.text as text;
using launcher.play as play;
using ui.key_rows as keys;
using ui.ui2d as ui;
using ui.theme;

// The launcher: a list of the player's StepMania songs, 4-lane gameplay, a results screen and one for the keys. What a screen
// spawns is there During it.

/// Starts chart number `demo` (from 1) with autoplay, for automated runs. 0 is off.
[Default(0)] uniform uint demo;

state Screen { SongSelect, Loading, Playing, Results, Keys }

actions SongList in Screen.SongSelect {
    Up: KeyUp, PadUp, LeftStickUp;
    Down: KeyDown, PadDown, LeftStickDown;
    Play: KeyReturn, PadSouth;
    Autoplay: KeyTab, PadNorth;
    ChooseKeys: KeyF1, PadBack;
}
actions Round in Screen.Playing { StartOver: KeyR, PadBack; Leave: KeyEscape, PadStart; }
actions OtherScreens in Screen.Results, Screen.Keys { Back: KeyEscape, KeyReturn, PadSouth; }

singleton Game {
    uint selected;
    uint chartCount;
    uint autoplay;
    uint demoStarted;
}

const uint MaxCharts = 1024;
struct ChartChoice { Song song; uint chart; };
pool Buffer charts { type: ChartChoice, rows: MaxCharts };

component ListRow { uint index; }
tag DetailText;
tag HintText;
prefab Background { DrawRect(float4(0, 0, 1920, 1080)); DrawOrder(0); }
prefab SongListText : text.TextLine { ListRow; DrawOrder(1); During(Screen.SongSelect); }
prefab Header : text.TextLine { DrawOrder(2); During(Screen.SongSelect); }
prefab Result : text.TextLine { DrawOrder(2); During(Screen.Results); }

void Start() { cmd.Spawn(Background); }

void Frame()
{
    switch (Screen.now) {
        case Screen.SongSelect: UpdateSongSelect(); break;
        case Screen.Loading: if (Songs.chartArrived != 0) FinishLoading(); break;
        case Screen.Playing: UpdatePlay(); break;
        case Screen.Results: LeaveResults(); break;
        case Screen.Keys: UpdateKeys(); break;
    }
    ui.Layout();
}

/// Requests the songs again each time, so that newly copied packs are included.
[Enter(Screen.SongSelect)]
void OpenSongSelect()
{
    Game.chartCount = 0;
    stopMusic();
    listSongs();
}

void UpdateSongSelect()
{
    if (Songs.listArrived != 0) { SpawnSongList(); SpawnHeader(); }
    HandleSongSelect();
    UpdateSongList();
    UpdateHint();
}

[Enter(Screen.Loading)]
void LoadChart()
{
    stopMusic();
    openChart(play.Play.song, play.Play.chartIndex);
}

/// The chart's rows are there in this frame only.
void FinishLoading()
{
    if (Songs.found != 0) play.StartChart();
    LeaveLoading();
}

void LeaveLoading() { Screen.next = Songs.found != 0 ? Screen.Playing : Screen.SongSelect; }

void UpdatePlay()
{
    play.Update();
    LeavePlay();
}

/// The first that is true decides.
void LeavePlay()
{
    if (actions.pressed(Round.StartOver)) Screen.next = Screen.Loading;
    else if (actions.pressed(Round.Leave)) Screen.next = Screen.SongSelect;
    else if (play.isFinished()) Screen.next = Screen.Results;
}

[Leave(Screen.Playing)] void ClearPlay() { play.Clear(); }

[Enter(Screen.Results)] void ShowResults() { SpawnJudgementCounts(); SpawnTotals(); }

void LeaveResults() { if (actions.pressed(OtherScreens.Back)) Screen.next = Screen.SongSelect; }

prefab KeyWindow : ui.Column { During(Screen.Keys); ui.Box(float2(1100, 960), 24); ui.Stack(ui.Vertical, 10); ui.Style(ThemeSurface, ThemeText, 12); ui.Position(float2(410, 60)); }

[Enter(Screen.Keys)]
void ShowKeys()
{
    Entity window = cmd.Spawn(KeyWindow);
    cmd.SpawnChild(window, ui.Label, text.makeText("Keys", 40), ui.Box(float2(0, 56)));
    cmd.SpawnChild(window, keys.KeyList);
    Entity end = cmd.SpawnChild(window, ui.Row, ui.Stack(ui.Horizontal, 8, 0.5));
    cmd.SpawnChild(end, keys.KeyNote, ui.Grow(1));
    cmd.SpawnChild(end, keys.ResetAllButton, ui.buttonText("Reset all", 15));
}

void UpdateKeys()
{
    ui.HandleInput();
    keys.HandleInput();
    LeaveKeys();
}
void LeaveKeys() { if (actions.pressed(OtherScreens.Back) && !actions.Listening.on) Screen.next = Screen.SongSelect; }

void addSongText(inout text.Text t, SongText s) { for (uint i = 0; i < s.count; i++) text.textAddChar(t, songText[s.at + i]); }

[Threads(chartRows.count)]
void SpawnSongList(uint i)
{
    if (i >= MaxCharts) return;
    ChartRow row = chartRows[i];
    SongRow song = songRows[row.song];
    ChartChoice choice;
    choice.song.keyLo = song.keyLo;
    choice.song.keyHi = song.keyHi;
    choice.chart = row.index;
    charts[i] = choice;
    Game.chartCount++;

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
    text.Text title = text.makeText("Songs", 56);
    if (chartRows.count == 0) title = text.makeText("No songs: copy StepMania packs into the packs folder", 56);
    cmd.Spawn(Header, title, DrawRect(float4(240, 40, 1440, 90)));
    cmd.Spawn(Header, HintText, text.Text(size: 26, colour: float4(0.6, 0.65, 0.78, 1)), DrawRect(float4(240, 1000, 1440, 50)));
}

/// Handles input on the song list, and goes on to load the chart that is chosen.
void HandleSongSelect()
{
    if (actions.pressed(SongList.ChooseKeys)) Screen.next = Screen.Keys;
    if (actions.pressed(SongList.Autoplay)) Game.autoplay = 1 - Game.autoplay;
    if (Game.chartCount == 0) return;
    uint previous = min(Game.selected, Game.chartCount - 1);
    Game.selected = previous;
    if (actions.typed(SongList.Up) && previous > 0) Game.selected = previous - 1;
    if (actions.typed(SongList.Down) && previous + 1 < Game.chartCount) Game.selected = previous + 1;
    if (Game.selected != previous) playSound(SoundUp, 0.5);
    bool isDemo = demo != 0 && Game.demoStarted == 0;
    if (!isDemo && !actions.pressed(SongList.Play)) return;

    if (isDemo) { Game.demoStarted = 1; Game.autoplay = 1; Game.selected = min(demo, Game.chartCount) - 1; }
    playSound(SoundSelect, 0.5);
    ChartChoice choice = charts[Game.selected];
    play.Play.song = choice.song;
    play.Play.chartIndex = choice.chart;
    play.Play.autoplay = Game.autoplay;
    Screen.next = Screen.Loading;
}

void UpdateSongList(in ListRow l, ref text.Text t, ref DrawRect r)
{
    float offset = float(int(l.index) - int(Game.selected));
    r.rect = abs(offset) < 7.5 ? float4(240, 535 + offset * 56, 1440, 56) : float4(0, 0, 0, 0);
    t.colour = offset == 0 ? float4(1, 0.85, 0.4, 1) : float4(0.82, 0.86, 0.95, 1 - abs(offset) * 0.1);
}

void UpdateHint(ref text.Text t, HintText)
{
    text.textClear(t);
    actions.addKeys(t, actions.bindAt(SongList.Up, 0));
    text.textAdd(t, " ");
    actions.addKeys(t, actions.bindAt(SongList.Down, 0));
    text.textAdd(t, " select    ");
    actions.addKeys(t, actions.bindAt(SongList.Play, 0));
    text.textAdd(t, " play    ");
    actions.addKeys(t, actions.bindAt(SongList.ChooseKeys, 0));
    text.textAdd(t, " keys    ");
    actions.addKeys(t, actions.bindAt(SongList.Autoplay, 0));
    text.textAdd(t, " autoplay: ");
    if (Game.autoplay != 0) text.textAdd(t, "on"); else text.textAdd(t, "off");
}

[Threads(9)]
void SpawnJudgementCounts(uint i)
{
    text.Text name = {};
    name.size = 36;
    name.colour = play.gradeColour(i);
    play.textAddGrade(name, i);
    text.Text count = {};
    count.size = 36;
    count.align = text.TextRight;
    text.textAdd(count, play.Score.counts[i]);
    DrawRect r = {};
    r.rect = float4(660, 330 + 60 * float(i), 600, 60);
    cmd.Spawn(Result, name, r);
    cmd.Spawn(Result, count, r);
}

void SpawnTotals()
{
    stopMusic();
    text.Text total = {};
    total.size = 110;
    total.align = text.TextCentre;
    text.textAddFixed(total, play.scorePercent(), 2);
    text.textAddChar(total, '%');
    cmd.Spawn(Result, total, DrawRect(float4(460, 120, 1000, 150)));
    text.Text combo = text.makeText("Best combo ", 32, text.TextCentre);
    text.textAdd(combo, play.Score.best);
    text.textAdd(combo, "    Enter: back to the song list");
    cmd.Spawn(Result, combo, DrawRect(float4(460, 930, 1000, 60)));
}

colour BackgroundLook(Background, Pixel px) { return float4(lerp(float3(0.05, 0.06, 0.1), float3(0.09, 0.07, 0.15), px.uv.y), 1); }

colour SelectedRowLook(in ListRow l, !DetailText, SongListText, Pixel px)
{
    float near = l.index == Game.selected ? saturate(28 - abs(px.local.y)) * 0.14 : 0;
    return float4(1, 0.85, 0.4, near);
}
