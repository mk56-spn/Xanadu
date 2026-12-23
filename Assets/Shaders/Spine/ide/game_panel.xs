module ide.game_panel;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.theme;
using ide.events;
using ide.components;
using ide.game_state;
using ide.code_text;
using ide.find as find;

// The game (Docs/engine.md §1.4): its viewport (16:9, as wide as its column; the host draws the game there) over the ways of
// looking at it (Triangles … Compare, Fit … 270). And the transport, which ide.page puts along the bottom: its buttons, the
// Scene and World menus, the readouts, and the track a press or a drag seeks on. A click asks the host (ide.requests); it never acts.
// A button the game can't take as it stands is dimmed, and one that turns something on is lit while it is on. < NODE and
// NODE > show while a paused frame is cut, FIXTURE while the stack has fixtures, PLAY <stack> while one waits.

/// The game panel's number among the host's places (ide.layout's GamePanel).
const uint GamePlace = 0;

public singleton GameArea : ui.Column { ui.Stack(ui.Vertical, 4, ui.Stretch); }
singleton LookBar : ui.Row { ui.Stack(ui.Horizontal, 0, 0.5); }
singleton Viewport : ui.Widget { HostPlace(GamePlace); ui.Box(float2(16, 9)); }
public singleton Transport : ui.Column { ui.Box(float2(0, 0), half2(0, 4)); ui.Stack(ui.Vertical, 4, ui.Stretch); ui.Border(ThemeEdge, ui.Top); }
singleton TransportBar : ui.Row { ui.Stack(ui.Horizontal, 2, 0.5); }
/// The track: the tape's reach, filled up to the game's clock. A press or a drag on it seeks there.
singleton Track : ui.Widget { ui.Control; ui.CustomDraw; ui.Box(float2(0, 12)); TrackPosition; }
singleton Readouts : ui.Row { ui.Box(float2(0, 0), half2(12, 0)); ui.Stack(ui.Horizontal, 12, 0.5); }
singleton GameName : ui.Label { ui.Style(ThemeNone, ThemeText, 0); text.Text(size: 13); }
singleton Clock : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }
singleton TapePosition : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }
singleton HeldBack : ui.Label { ui.Style(ThemeNone, ThemeWarn, 0); text.Text(size: 13); }
singleton CutAt : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }

/// How far along the track the clock is, 0..1, and the seconds last asked for while seeking.
component TrackPosition { float along; float asked; }

prefab VerbButton : ui.Button { ui.Box(float2(0, 26), 7); ui.Style(ThemeClear, ThemeText, 0); text.Text(size: 13, align: text.TextCentre); }
/// Makes the game large beside the code, or small again (ide.page).
public singleton WideButton : ui.Button { ui.Box(float2(0, 26), 7); ui.Style(ThemeClear, ThemeText, 0); text.Text(size: 13, face: text.SansSemibold, align: text.TextCentre); }
prefab Divider : ui.Widget { ui.Box(float2(1, 14)); ui.Style(ThemeHairline, ThemeText, 0); }
/// The divider before < NODE, hidden with the buttons after it.
tag TailDivider;
/// SCENE and WORLD, whose menus need a Spine world.
tag NeedsWorld;

void Start() { BuildPanel(); BuildButtons(); }

/// The viewport fits the tab, the buttons show what the game can do, the track and readouts follow the game. Call it before
/// ui.Layout.
public void Update() { FitViewport(); UpdateButtons(); UpdateMenuButtons(); UpdateLabels(); UpdateTrack(); UpdateReadouts(); }

/// Asks to seek while the track is pressed or dragged. Call it before ide.requests' Send.
public void HandleInput() { SeekOnTrack(); }

void BuildPanel()
{
    cmd.AddChild(GameArea, Viewport);
    cmd.AddChild(GameArea, LookBar);
    cmd.AddChild(Transport, TransportBar);
    cmd.AddChild(Transport, Track);
    cmd.AddChild(Readouts, GameName);
    cmd.AddChild(Readouts, Clock);
    cmd.AddChild(Readouts, TapePosition);
    cmd.AddChild(Readouts, CutAt);
    cmd.AddChild(Readouts, HeldBack);
}

void BuildButtons()
{
    addButtons(LookBar, Triangles, Compare);
    cmd.SpawnChild(LookBar, Divider);
    addButtons(LookBar, SizeFit, SizeQuarter);
    cmd.SpawnChild(LookBar, ui.Widget, ui.Grow(1));
    cmd.AddChild(LookBar, WideButton);
    addButton(TransportBar, Toggle);
    addButton(TransportBar, Step);
    addButton(TransportBar, BackFrame);
    addButton(TransportBar, BackSecond);
    addButton(TransportBar, Fast);
    addButton(TransportBar, Replay);
    addButton(TransportBar, Reset);
    cmd.SpawnChild(TransportBar, Divider);
    addButton(TransportBar, Snap);
    addButton(TransportBar, Restore);
    cmd.SpawnChild(TransportBar, Divider);
    Entity sceneButton = cmd.SpawnChild(TransportBar, VerbButton, NeedsWorld, ui.buttonText("Scene", 13));
    Entity scene = menu.addMenu(sceneButton);
    menu.addItem(scene, Edit, "Edit");
    menu.addItem(scene, Play, "Play");
    menu.addItem(scene, Stop, "Stop");
    menu.addItem(scene, SaveScene, "Save scene");
    Entity worldButton = cmd.SpawnChild(TransportBar, VerbButton, NeedsWorld, ui.buttonText("World", 13));
    Entity world = menu.addMenu(worldButton);
    menu.addItem(world, SaveWorld, "Save world");
    menu.addItem(world, LoadWorld, "Load world");
    menu.addItem(world, Tape, "Save tape");
    cmd.SpawnChild(TransportBar, Divider, TailDivider);
    addButton(TransportBar, NodeBack);
    addButton(TransportBar, NodeOn);
    addButton(TransportBar, Fixture);
    addButton(TransportBar, PlayWaiting);
    cmd.SpawnChild(TransportBar, Divider);
    cmd.AddChild(TransportBar, find.FindBar);
    cmd.AddChild(TransportBar, Readouts);
}

void addButtons(Entity row, uint first, uint last) { for (uint verb = first; verb <= last; verb++) addButton(row, verb); }

void addButton(Entity row, uint verb) { cmd.SpawnChild(row, VerbButton, Asks(verb, 0), ui.buttonText(verbWords(verb), 13)); }

/// A button's words. PLAY and PAUSE, PLAY <stack> and FIXTURE <name> change with the game (UpdateLabels).
Characters verbWords(uint verb)
{
    if (verb == Toggle) return "Pause";
    if (verb == Step) return "Step";
    if (verb == BackFrame) return "-1 frame";
    if (verb == BackSecond) return "-1 s";
    if (verb == Fast) return "Run 10 s";
    if (verb == Replay) return "Replay";
    if (verb == Reset) return "Reset";
    if (verb == Snap) return "Snap";
    if (verb == Restore) return "Back";
    if (verb == NodeBack) return "< Node";
    if (verb == NodeOn) return "Node >";
    if (verb == Fixture) return "Fixture";
    if (verb == PlayWaiting) return "Play";
    if (verb == Triangles) return "Triangles";
    if (verb == Uv) return "UV";
    if (verb == Inspect) return "Inspect";
    if (verb == Undefined) return "UB";
    if (verb == Values) return "Value";
    if (verb == Cost) return "Cost";
    if (verb == Compare) return "Compare";
    if (verb == SizeFit) return "Fit";
    if (verb == SizeFull) return "1080";
    if (verb == SizeHalf) return "540";
    return "270";
}

/// Whether a button is out of the row: it has nothing to ask as the game stands.
bool hides(uint verb, GameState s)
{
    if (verb == PlayWaiting) return (s.flags & GameWaiting) == 0;
    if (verb == NodeBack || verb == NodeOn) return (s.flags & GameCut) == 0;
    if (verb == Fixture) return (s.flags & GameFixtures) == 0;
    return false;
}

/// Whether a button is lit: what it turns on is on, or it is the way on (PLAY while paused, PLAY <stack>).
bool lit(uint verb, GameState s)
{
    uint sizes = LookSizeFull | LookSizeHalf | LookSizeQuarter;
    if (verb == Toggle) return (s.flags & GamePaused) != 0 && can(verb);
    if (verb == PlayWaiting) return true;
    if (verb == Fixture) return (s.flags & GameFixtureRuns) != 0;
    if (verb == SizeFit) return (s.looks & sizes) == 0;
    if (verb >= Triangles && verb <= Compare) return (s.looks & (1 << (verb - Triangles))) != 0;
    if (verb >= SizeFull && verb <= SizeQuarter) return (s.looks & (LookSizeFull << (verb - SizeFull))) != 0;
    return false;
}

/// The viewport as wide as the panel was last frame, at 16:9.
void FitViewport()
{
    float width = max(floor(GameArea.Box.rect.z), 16);
    Viewport.Box.minSize = float2(0, floor(width * 9 / 16));
}

void UpdateMenuButtons(ref ui.Style style, NeedsWorld)
{
    style.textColour = (game().flags & GameWorld) != 0 ? ThemeText : ThemeTextMuted;
}

void UpdateButtons(Entity e, in Asks a, ref ui.Style style, VerbButton)
{
    GameState s = game();
    bool hidden = hides(a.verb, s), on = lit(a.verb, s) && can(a.verb);
    style.textColour = can(a.verb) ? ThemeText : ThemeTextMuted;
    if (has<ui.Hidden>(e) != hidden) cmd.Set(e, ui.Hidden, hidden);
    if (has<ui.Selected>(e) != on) cmd.Set(e, ui.Selected, on);
}

void UpdateLabels(in Asks a, ref text.Text t, VerbButton)
{
    GameState s = game();
    if (a.verb == Toggle) { text.textClear(t); text.textAdd(t, (s.flags & GamePaused) != 0 ? "Play" : "Pause"); }
    if (a.verb == PlayWaiting) { text.textClear(t); text.textAdd(t, "Play "); addName(t, s.waiting0, s.waiting1); }
    if (a.verb == Fixture) {
        bool runs = (s.flags & GameFixtureRuns) != 0;
        text.textClear(t);
        text.textAdd(t, runs ? "Fixture " : "No fixture");
        if (runs) addName(t, s.fixture0, s.fixture1);
    }
}

/// Appends a name the host sent: 32 characters at most, four per uint, low byte first, ending at the first 0.
void addName(inout text.Text t, uint4 first, uint4 second)
{
    for (uint k = 0; k < 32; k++) {
        uint c = charAt(k < 16 ? first : second, k);
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}

void UpdateTrack()
{
    GameState s = game();
    bool runs = (s.flags & GameRuns) != 0;
    if (has<ui.Hidden>(Track) == runs) cmd.Set(Track, ui.Hidden, !runs);
    float from = trackStart();
    Track.TrackPosition.along = saturate((s.time - from) / max(trackEnd() - from, 1.0 / 240));
    bool tail = (s.flags & (GameCut | GameFixtures | GameWaiting)) != 0;
    for (uint i = 0; i < childCount(TransportBar); i++) {
        Entity c = childAt(TransportBar, i);
        if (has<TailDivider>(c) && has<ui.Hidden>(c) == tail) cmd.Set(c, ui.Hidden, !tail);
    }
}

/// While the track is held, asks to seek to the pointer's place along the tape's reach, once each time it moves.
void SeekOnTrack()
{
    if (ui.PointerState.active != Track || (Pointer.held & 1) == 0 || !can(Seek)) return;
    float4 r = Track.Box.rect;
    float from = trackStart(), seconds = from + saturate((Pointer.position.x - r.x) / max(r.z, 1)) * max(trackEnd() - from, 1.0 / 240);
    if ((Pointer.pressed & 1) == 0 && seconds == Track.TrackPosition.asked) return;
    Track.TrackPosition.asked = seconds;
    cmd.Emit(Request(Seek, 1, asuint(seconds)));
}

void UpdateReadouts()
{
    GameState s = game();
    bool runs = (s.flags & GameRuns) != 0, world = (s.flags & GameWorld) != 0;
    if (!runs) text.setText(GameName, "no game yet");
    else if (!world) text.setText(GameName, "Preview");
    else { text.setText(GameName, "Game "); addName(GameName.Text, s.game0, s.game1); }
    text.setText(Clock, "");
    text.setText(TapePosition, "");
    text.setText(CutAt, "");
    text.setText(HeldBack, "");
    if (!runs) return;
    text.textAdd(Clock.Text, "frame ");
    text.textAdd(Clock.Text, s.frame);
    text.textAdd(Clock.Text, "  |  ");
    text.textAddFixed(Clock.Text, s.time, 2);
    text.textAdd(Clock.Text, " s");
    if ((s.flags & GameReplaying) != 0) text.textAdd(Clock.Text, "  |  replaying");
    if ((s.flags & GameStopped) != 0) text.textAdd(Clock.Text, "  |  stopped");
    if ((s.flags & GameEditing) != 0) text.textAdd(Clock.Text, "  |  held");
    if (world) {
        text.textAdd(TapePosition.Text, "tape ");
        text.textAdd(TapePosition.Text, s.tapeAt);
        text.textAdd(TapePosition.Text, "/");
        text.textAdd(TapePosition.Text, s.tapeCount);
        text.textAdd(TapePosition.Text, "  |  back to ");
        text.textAddFixed(TapePosition.Text, trackStart(), 2);
        if ((s.flags & GameUnkept) != 0) text.textAdd(TapePosition.Text, " by replay (big world)");
    }
    if (s.heldMs > 0) {
        text.textAdd(HeldBack.Text, "Held back: a frame takes ");
        text.textAddFixed(HeldBack.Text, s.heldMs, 1);
        text.textAdd(HeldBack.Text, " ms of GPU");
    }
    if ((s.flags & GameCut) != 0) { text.textAdd(CutAt.Text, "cut after "); addName(CutAt.Text, s.cut0, s.cut1); }
}

colour TrackLook(in ui.Box b, in TrackPosition p, Track, Pixel px)
{
    float2 at = px.local + 0.5 * b.rect.zw;
    float well = ui.boxCoverage(px.local, float2(b.rect.z, 2), 0);
    float4 c = Theme.colours[ThemeHairline];
    c.a *= well;
    if (at.x <= p.along * b.rect.z) c = lerp(c, Theme.colours[ThemeTextDim], well);
    float head = ui.boxCoverage(px.local - float2((p.along - 0.5) * (b.rect.z - 6), 0), float2(6, 12), 1);
    return lerp(c, Theme.colours[ThemeAccent], head);
}
