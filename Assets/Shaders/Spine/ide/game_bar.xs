module ide.game_bar;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;

// The game's bar: the first panel of the shader IDE's own Spine world (Docs/engine.md §1.4, step 3), beside the
// game's world and never inside it. The game is the IDE's (HostCore/Tools/ShaderEditing/IdeGame.cs), with its own
// transport: pause and play, STEP, RUN 10 s, -1 s, -1 frame, REPLAY, SNAP, BACK, RESET, TAPE, SAVE/LOAD WORLD, PLAY for
// a Spine stack opened while another is the game, and a track of the ring's reach that a press or a drag seeks on. A
// press asks; it never does. Each ask is a row of the ideAsks outbox, numbered,
// which the host carries out on the game's world once (Tools/Shaders/Panels/GameBarSystem.cs); what the bar shows of
// the game (whether it runs, its frame and clock, the tape) comes back each frame in the ideGame inbox. A ui2d tree
// spawned once, laid out by ui2d over the bar's target and drawn by ui2d_draw.

public const uint IdeButtons = 17u;
public const uint IdeNodes = 5u + 2u * IdeButtons;  // the root, each button and its words, the readout, the buttons' row, the track and its head
public const uint IdeMostAsks = 16u;                // asks the outbox holds, newest last: more in a frame than that are lost
public const float IdeEm = 11.0;
public const float IdeReadoutEm = 12.0;

/// What a press asks the host to do to the game (ideAsks' y).
public const uint IdeAskToggle = 1u, IdeAskStep = 2u, IdeAskFast = 3u, IdeAskBackSecond = 4u, IdeAskReplay = 5u,
    IdeAskSnap = 6u, IdeAskRestore = 7u, IdeAskReset = 8u, IdeAskTape = 9u, IdeAskPlayWaiting = 10u, IdeAskSeek = 11u,
    IdeAskEdit = 12u, IdeAskPlay = 13u, IdeAskStop = 14u, IdeAskSaveScene = 15u,
    IdeAskBackFrame = 16u, IdeAskSaveWorld = 17u, IdeAskLoadWorld = 18u;

/// ideGame's flags: a run is shown; it is paused; it replays the tape; a Spine stack waits to be played; the world
/// stopped full; frames asked for still have to run; it is a Spine world (the ways back work); SNAP kept a world.
public const uint IdeGameRuns = 1u, IdeGamePaused = 2u, IdeGameReplaying = 4u, IdeGameWaiting = 8u, IdeGameStopped = 16u,
    IdeGameBusy = 32u, IdeGameWorld = 64u, IdeGameSnapped = 128u;

/// The game as the host sees it, each frame: its name and the waiting stack's (four characters a uint, low byte first,
/// 32 each), the bar's size in pixels, the flags, the frames run since RESET, its clock, where it is on the tape, and
/// the clock of the tape's last frame (how far the track reaches).
public struct IdeGameState {
    uint4 game0;
    uint4 game1;
    uint4 waiting0;
    uint4 waiting1;
    float2 size;
    uint flags;
    uint frame;
    float time;
    uint tapeAt;
    uint tapeCount;
    float tapeEnd;
    float reachStart;
};

inbox IdeGameState ideGame[1];

/// The last IdeMostAsks asks: (number from 1, IdeAsk*, buttons, what with: a seek's seconds as asfloat). The host does
/// each number it hasn't yet.
outbox uint4 ideAsks[16];

[Default(0.075, 0.075, 0.08, 1)] uniform float4 ideBack;
[Default(0.17, 0.17, 0.18, 1)] uniform float4 ideButton;
[Default(0.24, 0.24, 0.26, 1)] uniform float4 ideHover;
[Default(0.12, 0.30, 0.55, 1)] uniform float4 idePressed;
[Default(0.20, 0.36, 0.62, 1)] uniform float4 ideLit;
[Default(0.88, 0.88, 0.90, 1)] uniform float4 ideText;
[Default(0.45, 0.46, 0.50, 1)] uniform float4 ideDim;
[Default(1, 0.72, 0.3, 1)] uniform float4 ideWarn;

/// What a press of this node asks: one of IdeAsk*.
public component Asks {
    uint verb;
}

const uint4 IdeSayPause = uint4(0x53554150u, 0x00000045u, 0u, 0u);        // "PAUSE"
const uint4 IdeSayPlay = uint4(0x59414C50u, 0u, 0u, 0u);                  // "PLAY"
const uint4 IdeSayStep = uint4(0x50455453u, 0u, 0u, 0u);                  // "STEP"
const uint4 IdeSayRun = uint4(0x204E5552u, 0x00733031u, 0u, 0u);          // "RUN 10s"
const uint4 IdeSayBackSecond = uint4(0x7320312Du, 0u, 0u, 0u);            // "-1 s"
const uint4 IdeSayReplay = uint4(0x4C504552u, 0x00005941u, 0u, 0u);       // "REPLAY"
const uint4 IdeSaySnap = uint4(0x50414E53u, 0u, 0u, 0u);                  // "SNAP"
const uint4 IdeSayBack = uint4(0x4B434142u, 0u, 0u, 0u);                  // "BACK"
const uint4 IdeSayReset = uint4(0x45534552u, 0x00000054u, 0u, 0u);        // "RESET"
const uint4 IdeSayTape = uint4(0x45504154u, 0u, 0u, 0u);                  // "TAPE"
const uint4 IdeSayPlayIt = uint4(0x59414C50u, 0x00000020u, 0u, 0u);       // "PLAY "
const uint4 IdeSayGame = uint4(0x454D4147u, 0x00000020u, 0u, 0u);         // "GAME "
const uint4 IdeSayFrame = uint4(0x72662020u, 0x20656D61u, 0u, 0u);        // "  frame "
const uint4 IdeSaySeconds = uint4(0x00007320u, 0u, 0u, 0u);               // " s"
const uint4 IdeSayTapeAt = uint4(0x61742020u, 0x00206570u, 0u, 0u);       // "  tape "
const uint4 IdeSayOf = uint4(0x00202F20u, 0u, 0u, 0u);                    // " / "
const uint4 IdeSayReplaying = uint4(0x45522020u, 0x59414C50u, 0x00474E49u, 0u); // "  REPLAYING"
const uint4 IdeSayStopped = uint4(0x54532020u, 0x4550504Fu, 0x00000044u, 0u);   // "  STOPPED"
const uint4 IdeSayNoGame = uint4(0x67206F6Eu, 0x20656D61u, 0x00746579u, 0u);    // "no game yet"
const uint4 IdeSayHeld = uint4(0x65682020u, 0x0000646Cu, 0u, 0u);         // "  held"
const uint4 IdeSayPreview = uint4(0x56455250u, 0x00574549u, 0u, 0u);      // "PREVIEW"
const uint4 IdeSayEdit = uint4(0x54494445u, 0u, 0u, 0u);                   // "EDIT"
const uint4 IdeSayStop = uint4(0x504F5453u, 0u, 0u, 0u);                   // "STOP"
const uint4 IdeSaySaveScene = uint4(0x45564153u, 0x45435320u, 0x0000454Eu, 0u); // "SAVE SCENE"
const uint4 IdeSayBackFrame = uint4(0x6620312Du, 0u, 0u, 0u);             // "-1 f"
const uint4 IdeSaySaveWorld = uint4(0x45564153u, 0x524F5720u, 0x0000444Cu, 0u); // "SAVE WORLD"
const uint4 IdeSayLoadWorld = uint4(0x44414F4Cu, 0x524F5720u, 0x0000444Cu, 0u); // "LOAD WORLD"

/// Up to sixteen characters, four a uint low byte first, to the first 0.
void ideSay(inout TextLine t, uint4 words)
{
    for (uint i = 0u; i < 16u; i++) {
        uint c = (words[i >> 2] >> ((i & 3u) * 8u)) & 0xFFu;
        if (c == 0u) return;
        textPut(t, c);
    }
}

/// The ask each button makes, in the order they stand.
uint ideVerbOf(uint button)
{
    uint verbs[17] = { IdeAskToggle, IdeAskStep, IdeAskFast, IdeAskBackSecond, IdeAskReplay, IdeAskSnap, IdeAskRestore,
        IdeAskReset, IdeAskTape, IdeAskPlayWaiting, IdeAskEdit, IdeAskPlay, IdeAskStop, IdeAskSaveScene,
        IdeAskBackFrame, IdeAskSaveWorld, IdeAskLoadWorld };
    return verbs[min(button, IdeButtons - 1u)];
}

/// Whether the game as it stands can do what `verb` asks; a button that can't is dimmed.
bool ideCan(uint verb, uint flags)
{
    if ((flags & IdeGameRuns) == 0u) return verb == IdeAskPlayWaiting && (flags & IdeGameWaiting) != 0u;
    bool world = (flags & IdeGameWorld) != 0u;
    if (verb == IdeAskBackSecond || verb == IdeAskBackFrame || verb == IdeAskReplay || verb == IdeAskSnap
        || verb == IdeAskTape || verb == IdeAskSaveWorld || verb == IdeAskLoadWorld) return world;
    if (verb == IdeAskRestore) return world && (flags & IdeGameSnapped) != 0u;
    if (verb == IdeAskPlayWaiting) return (flags & IdeGameWaiting) != 0u;
    if (verb == IdeAskEdit || verb == IdeAskPlay || verb == IdeAskStop || verb == IdeAskSaveScene) return world;
    return true;
}

/// How far the track reaches, in seconds of the game's clock: the tape's last frame, or the clock past it.
float ideSpan(IdeGameState s)
{
    return max(max(s.tapeEnd, s.time), 1.0 / 240.0);
}

// Where the track starts: the earliest second the ring reaches, clamped into the run's span.
float ideReach(IdeGameState s)
{
    return clamp(s.reachStart, 0.0, ideSpan(s));
}

IdeGameState ideState(IdeGameState sent, uint count)
{
    IdeGameState s = sent;
    if (count == 0u) {
        s.game0 = uint4(0u, 0u, 0u, 0u);
        s.game1 = s.game0;
        s.waiting0 = s.game0;
        s.waiting1 = s.game0;
        s.size = float2(1000.0, 40.0);
        s.flags = 0u;
        s.frame = 0u;
        s.time = 0.0;
        s.tapeAt = 0u;
        s.tapeCount = 0u;
        s.tapeEnd = 0.0;
        s.reachStart = 0.0;
    }
    s.size = max(s.size, float2(8.0, 8.0));
    return s;
}

// The tree, once: a column over the whole target holding a row of the buttons (each a fill with its words in it), the
// track under it (its head placed by hand on it) and the readout. ui[]: 0 the root, then each button and its words,
// then the readout, the row, the track and its head. Also where the asks are kept.
system ide_bar_build
    once
{
    list uint ui[39];
    list uint built[1];
    list uint4 asked[16];       // the last IdeMostAsks asks, by number % IdeMostAsks
    list uint asks[1];          // asks made since the world started
    if (built[0] != 0u) return;
    built[0] = 1u;

    float2 size = ideState(ideGame[0], ideGame.count).size;
    let root = spawn;
    add UiNode(box: float4(-size * 0.5, size * 0.5), position: size * 0.5, turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStart, columns: 0u,
        padding: 4.0, spacing: 3.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: ideBack, radius: 0.0) to root;
    add DrawOrder(1u) to root;
    ui[0] = root.id;

    let row = spawn;
    add child row to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to row;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
        cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 4.0, rowSpacing: 0.0, skew: 0.0) to row;
    ui[2u + 2u * IdeButtons] = row.id;

    for (uint b = 0u; b < IdeButtons; b++) {
        let button = spawn;
        add child button to row;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 1u + b, flags: UiFlagTakesInput) to button;
        add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
            cross: UiAlignCenter, columns: 0u, padding: 3.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: ideButton, radius: 3.0) to button;
        add UiTakesInput to button;
        add DrawOrder(2u) to button;
        add Asks(verb: ideVerbOf(b)) to button;
        ui[1u + 2u * b] = button.id;

        let words = spawn;
        add child words to button;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: IdeEm, colour: ideText) to words;
        add DrawOrder(3u) to words;
        ui[2u + 2u * b] = words.id;
    }

    let track = spawn;
    add child track to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 1u + IdeButtons, flags: UiFlagTakesInput) to track;
    add UiFill(colour: ideButton, radius: 2.0) to track;
    add UiTakesInput to track;
    add UiDrags to track;
    add DrawOrder(2u) to track;
    add Asks(verb: IdeAskSeek) to track;
    ui[3u + 2u * IdeButtons] = track.id;

    let head = spawn;
    add child head to track;
    add UiNode(box: float4(-2.0, -7.0, 2.0, 7.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: UiFlagIgnores) to head;
    add UiFill(colour: ideText, radius: 1.0) to head;
    add DrawOrder(3u) to head;
    ui[4u + 2u * IdeButtons] = head.id;

    let readout = spawn;
    add child readout to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
        owner: 0u, paintRank: 0u, flags: 0u) to readout;
    add TextLine(count: 0u, size: IdeReadoutEm, colour: ideDim) to readout;
    add DrawOrder(3u) to readout;
    ui[1u + 2u * IdeButtons] = readout.id;
}

// A press let go over a button asks what the button asks: numbered and kept, newest last.
system ide_bar_asks
    after ide_bar_build
    each event c of UiClicked
{
    if (!has<Asks>(c.entity) || (c.buttons & 1u) == 0u || get<Asks>(c.entity).verb == IdeAskSeek) return;
    uint n;
    InterlockedAdd(ide_bar_build.asks[0], 1u, n);
    ide_bar_build.asked[n % IdeMostAsks] = uint4(n + 1u, get<Asks>(c.entity).verb, c.buttons, 0u);
}

// A press or a drag on the track asks to seek where the pointer is along the run so far.
system ide_bar_seek
    after ide_bar_asks
    each event d of UiDragged
{
    if (!has<Asks>(d.entity) || (d.buttons & 1u) == 0u || get<Asks>(d.entity).verb != IdeAskSeek) return;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    float from = ideReach(s);
    float seconds = from + saturate(d.along.x) * max(ideSpan(s) - from, 1.0 / 240.0);
    uint n;
    InterlockedAdd(ide_bar_build.asks[0], 1u, n);
    ide_bar_build.asked[n % IdeMostAsks] = uint4(n + 1u, IdeAskSeek, d.buttons, asuint(seconds));
}

system ide_bar_send
    after ide_bar_seek
    once
{
    for (uint i = 0u; i < IdeMostAsks; i++) ideAsks[i] = ide_bar_build.asked[i];
}

// Every frame, before ui2d lays the tree out: the root over the target, each button's words, fill and whether it
// shows (by last frame's hover and press), and the readout.
system ide_bar_show
    after ide_bar_build
    each n < IdeNodes
{
    if (ide_bar_build.built[0] == 0u || n == 2u + 2u * IdeButtons) return;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    uint id = ide_bar_build.ui[n];
    if (n == 0u) {
        UiNode* root = at<UiNode>(id);
        root->box = float4(-s.size * 0.5, s.size * 0.5);
        root->position = s.size * 0.5;
        return;
    }

    if (n >= 3u + 2u * IdeButtons) {
        // The track over the bar's width, its head where the clock is along the run so far; hidden with no run.
        float width = max(s.size.x - 8.0, 8.0);
        uint hidden = (s.flags & IdeGameRuns) == 0u ? UiFlagHidden : 0u;
        UiNode* node = at<UiNode>(id);
        if (n == 3u + 2u * IdeButtons) {
            node->box = float4(-width * 0.5, -4.0, width * 0.5, 4.0);
            node->flags = UiFlagTakesInput | hidden;
            at<UiFill>(id)->colour = has<UiPressed>(id) ? idePressed : (has<UiHovered>(id) ? ideHover : ideButton);
        } else {
            float from = ideReach(s);
            float along = saturate((s.time - from) / max(ideSpan(s) - from, 1.0 / 240.0));
            node->position = float2((along - 0.5) * width, 0.0);
            node->flags = UiFlagIgnores | hidden;
        }
        return;
    }

    if (n == 1u + 2u * IdeButtons) {
        // The readout: the game, its frame and clock, the tape, and what it is doing.
        TextLine t = get<TextLine>(id);
        textClear(t);
        t.colour = ideDim;
        if ((s.flags & IdeGameRuns) == 0u) {
            ideSay(t, IdeSayNoGame);
        } else {
            if ((s.flags & IdeGameWorld) != 0u) {
                ideSay(t, IdeSayGame);
                ideSay(t, s.game0);
                ideSay(t, s.game1);
                t.colour = ideText;
            } else {
                ideSay(t, IdeSayPreview);
            }
            ideSay(t, IdeSayFrame);
            textUint(t, s.frame);
            textPut(t, 32u);
            textFixed(t, s.time, 2u);
            ideSay(t, IdeSaySeconds);
            if ((s.flags & IdeGameWorld) != 0u) {
                ideSay(t, IdeSayTapeAt);
                textUint(t, s.tapeAt);
                ideSay(t, IdeSayOf);
                textUint(t, s.tapeCount);
            }
            if ((s.flags & IdeGameStopped) != 0u) { ideSay(t, IdeSayStopped); t.colour = ideWarn; }
            else if ((s.flags & IdeGameReplaying) != 0u) ideSay(t, IdeSayReplaying);
            else if ((s.flags & IdeGamePaused) != 0u) ideSay(t, IdeSayHeld);
        }
        set<TextLine>(id, t);
        at<UiNode>(id)->box = uiTextBox(t.count, t.size);
        return;
    }

    uint button = (n - 1u) / 2u;
    uint verb = ideVerbOf(button);
    bool can = ideCan(verb, s.flags);
    bool hidden = verb == IdeAskPlayWaiting && (s.flags & IdeGameWaiting) == 0u;
    if (((n - 1u) & 1u) == 0u) {
        // The button: its fill by press, hover and whether it is lit; hidden out of the row when it has nothing to ask.
        bool paused = (s.flags & IdeGamePaused) != 0u;
        float4 colour = ideButton;
        if (has<UiPressed>(id)) colour = idePressed;
        else if (has<UiHovered>(id) && can) colour = ideHover;
        else if (verb == IdeAskPlayWaiting || (verb == IdeAskToggle && paused && can)) colour = ideLit;
        at<UiFill>(id)->colour = colour;
        at<UiNode>(id)->flags = hidden ? (UiFlagTakesInput | UiFlagHidden) : UiFlagTakesInput;
        return;
    }

    // The button's words.
    TextLine t = get<TextLine>(id);
    textClear(t);
    t.colour = can ? ideText : ideDim;
    if (verb == IdeAskToggle) ideSay(t, (s.flags & IdeGamePaused) != 0u ? IdeSayPlay : IdeSayPause);
    else if (verb == IdeAskStep) ideSay(t, IdeSayStep);
    else if (verb == IdeAskFast) ideSay(t, IdeSayRun);
    else if (verb == IdeAskBackSecond) ideSay(t, IdeSayBackSecond);
    else if (verb == IdeAskBackFrame) ideSay(t, IdeSayBackFrame);
    else if (verb == IdeAskReplay) ideSay(t, IdeSayReplay);
    else if (verb == IdeAskSnap) ideSay(t, IdeSaySnap);
    else if (verb == IdeAskRestore) ideSay(t, IdeSayBack);
    else if (verb == IdeAskReset) ideSay(t, IdeSayReset);
    else if (verb == IdeAskTape) ideSay(t, IdeSayTape);
    else if (verb == IdeAskEdit) ideSay(t, IdeSayEdit);
    else if (verb == IdeAskPlay) ideSay(t, IdeSayPlay);
    else if (verb == IdeAskStop) ideSay(t, IdeSayStop);
    else if (verb == IdeAskSaveScene) ideSay(t, IdeSaySaveScene);
    else if (verb == IdeAskSaveWorld) ideSay(t, IdeSaySaveWorld);
    else if (verb == IdeAskLoadWorld) ideSay(t, IdeSayLoadWorld);
    else {
        ideSay(t, IdeSayPlayIt);
        ideSay(t, s.waiting0);
        ideSay(t, s.waiting1);
    }
    set<TextLine>(id, t);
    UiNode* words = at<UiNode>(id);
    words->box = uiTextBox(t.count, t.size);
    words->flags = hidden ? UiFlagHidden : 0u;
}
