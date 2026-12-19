module ide.requests;
use engine.input;
use ui.ui2d;
use ui.ui2d_press;
use ui.ui2d_menu;
use ui.ui2d_dragdrop;
use ui.ui2d_tree;
use ui.ui2d_field;

// What the shader IDE's own Spine world asks the host to do (Docs/engine.md §1.4, step 3): every way of asking, in one
// numbered list. A press of a panel's button (UiClicked on a node with `Requests`), a drag on the seek track (UiDragged), a
// menu's choice (MenuChosen, its value the verb), a key the shortcut table names (`IdeKey`), and asks the host passes on
// for CPU UI that hasn't moved yet and for the command palette (the `ideCommands` inbox) all become rows of the `ideRequests`
// outbox, numbered from 1, which the host carries out once each (Tools/Shaders/Panels/IdeRequestSystem.cs). The world
// decides: an ask the game can't take as it stands (`ideCan`) is dropped here, whoever asked. What the world knows of
// the game comes back each frame in the `ideGame` inbox; the places its panels laid out for the host's own pictures
// (the game's, and the CPU panels' not moved here yet) go out in `idePlaces`. IdeRequestShow isn't the game's: the host
// asks it (a panel's command) and the world brings that panel's tab forward (ide.layout).
//
// To add a shortcut, add a row to `ideShortcuts` (and its count to IdeShortcuts): a key, the modifiers held (exactly),
// the verb, and the focus it works under. To add a verb, give it a number below and teach the host what it does.

public const uint IdeMostRequests = 16u;   // asks the outbox holds, newest last: more in a frame than that are lost

/// What an ask asks the host to do (ideRequests' y).
public const uint IdeRequestToggle = 1u, IdeRequestStep = 2u, IdeRequestFast = 3u, IdeRequestBackSecond = 4u, IdeRequestReplay = 5u,
    IdeRequestSnap = 6u, IdeRequestRestore = 7u, IdeRequestReset = 8u, IdeRequestTape = 9u, IdeRequestPlayWaiting = 10u, IdeRequestSeek = 11u,
    IdeRequestEdit = 12u, IdeRequestPlay = 13u, IdeRequestStop = 14u, IdeRequestSaveScene = 15u,
    IdeRequestBackFrame = 16u, IdeRequestSaveWorld = 17u, IdeRequestLoadWorld = 18u,
    IdeRequestNodeBack = 19u, IdeRequestNodeOn = 20u, IdeRequestFixture = 21u,
    IdeRequestTriangles = 22u, IdeRequestUv = 23u, IdeRequestInspect = 24u, IdeRequestUndefined = 25u, IdeRequestValues = 26u,
    IdeRequestCost = 27u, IdeRequestCompare = 28u, IdeRequestSizeFit = 29u, IdeRequestSizeFull = 30u, IdeRequestSizeHalf = 31u,
    IdeRequestSizeQuarter = 32u, IdeRequestHold = 33u,
    IdeRequestUndo = 34u, IdeRequestRedo = 35u, IdeRequestDelete = 36u, IdeRequestDuplicate = 37u, IdeRequestShow = 38u,
    IdeRequestProject = 39u,
    IdeRequestExplore = 40u, IdeRequestNewStack = 41u, IdeRequestNewFolder = 42u, IdeRequestNewFile = 43u, IdeRequestRename = 44u,
    IdeRequestDeletePlace = 45u, IdeRequestRemoveFile = 46u,
    IdeRequestPickEntity = 47u,
    IdeRequestPickPlan = 48u, IdeRequestWatch = 49u, IdeRequestRunTo = 50u,
    IdeRequestAddKind = 51u, IdeRequestRemoveKind = 52u, IdeRequestSpawn = 53u, IdeRequestParentPick = 54u, IdeRequestUnparent = 55u,
    IdeRequestSetField = 56u,
    IdeRequestDataPick = 57u, IdeRequestDataClose = 58u, IdeRequestDataTurn = 59u,
    IdeRequestOutput = 60u, IdeRequestPerfPick = 61u, IdeRequestPerfPasses = 62u, IdeRequestPerfPin = 63u;
/// Verbs from here up are a panel's own: its presses wear Asks but aren't sent (DATA's moves and looks, ide.data).
public const uint IdeRequestPanelOwn = 64u;

/// What a row of INSPECT or RESOURCES (ide.inspect, ide.resources) does, as the host sends it beside the row (x of a
/// uint4): nothing; a pass or resource of the plan (y its number, z IdeThing*); an entity (y its id + 1); a component's
/// field (y its number, z how many numbers, w UiField* | IdeFieldEditable); a component or tag the entity wears (y its
/// kind's number).
public const uint IdeActNone = 0u, IdeActPlan = 1u, IdeActEntity = 2u, IdeActField = 3u, IdeActKind = 4u;
public const uint IdeThingWatchable = 1u, IdeThingWatched = 2u;
public const uint IdeFieldEditable = 256u;

/// ideGame's flags: a run is shown; it is paused; it replays the tape; a Spine stack waits to be played; the world
/// stopped full; frames asked for still have to run; it is a Spine world (the ways back work); SNAP kept a world; the
/// scene is held for editing; it plays from the edited scene; the paused frame is cut after a node; the stack has
/// fixtures; it runs from one; the world's edit journal has a step to undo, one to redo; INSPECT picked an entity; the
/// IDE waits for a project to be picked (ide.projects).
public const uint IdeGameRuns = 1u, IdeGamePaused = 2u, IdeGameReplaying = 4u, IdeGameWaiting = 8u, IdeGameStopped = 16u,
    IdeGameBusy = 32u, IdeGameWorld = 64u, IdeGameSnapped = 128u, IdeGameEditing = 256u, IdeGameScenePlays = 512u,
    IdeGameCut = 1024u, IdeGameFixtures = 2048u, IdeGameFixtureRuns = 4096u,
    IdeGameCanUndo = 8192u, IdeGameCanRedo = 16384u, IdeGamePicked = 32768u, IdeGamePicking = 65536u;

/// ideGame's looks: which ways of looking at the game are on, the size it renders at, and whether it shows a graph
/// (TRIANGLES and UV rest then).
public const uint IdeLookTriangles = 1u, IdeLookUv = 2u, IdeLookInspect = 4u, IdeLookUndefined = 8u, IdeLookValues = 16u,
    IdeLookCost = 32u, IdeLookCompare = 64u, IdeLookSizeFull = 128u, IdeLookSizeHalf = 256u, IdeLookSizeQuarter = 512u,
    IdeLookGraph = 1024u;

/// Who has the keys (ideGame's focus, one of them; a shortcut's focus, a mask of them): nothing typed into, a text
/// (the code, a field), the game.
public const uint IdeFocusNone = 1u, IdeFocusText = 2u, IdeFocusGame = 4u, IdeFocusAny = 7u;

/// The modifiers a shortcut wants held, exactly.
public const uint IdeModCtrl = 1u, IdeModShift = 2u, IdeModAlt = 4u;

/// The game as the host sees it, each frame: names (four characters a uint, low byte first, 32 each: the game, the
/// stack waiting, where the paused frame is cut, the fixture it runs from), the world's area in pixels, the flags and
/// looks, the frames run since RESET, its clock, where it is on the tape, the clock of the tape's last frame (how far
/// the track reaches), the earliest second the ring reaches, and who has the keys.
public struct IdeGameState {
    uint4 game0;
    uint4 game1;
    uint4 waiting0;
    uint4 waiting1;
    uint4 cut0;
    uint4 cut1;
    uint4 fixture0;
    uint4 fixture1;
    float2 size;
    uint flags;
    uint looks;
    uint frame;
    float time;
    uint tapeAt;
    uint tapeCount;
    float tapeEnd;
    float reachStart;
    uint focus;
    uint pad;
};

inbox IdeGameState ideGame[1];

/// The host's asks, the newest IdeMostRequests: (its number from 1, IdeRequest*, buttons, what with as asfloat).
inbox uint4 ideCommands[16];

/// The last IdeMostRequests asks: (number from 1, IdeRequest*, buttons, what with: a seek's seconds as asfloat). The host does
/// each number it hasn't yet.
outbox uint4 ideRequests[16];

/// x: the newest of the host's asks heard (relayed or dropped); y: 1 while the world holds the pointer wherever it goes
/// (a menu is open, a node is pressed, a drag is under way); z: 1 while the world has the keys (a tree of its panels is
/// typed into), so the host keeps them from the game.
outbox uint4 ideAck[1];

/// Where each IdeSlot was laid out this frame, in the world's pixels: (left, top, width, height); all 0 while hidden.
outbox float4 idePlaces[9];

/// A menu whose choices its own panel asks (with what it knows of where it was opened), not ide_requests_chosen.
public tag RequestsOwnMenu;

/// What a press of this node asks: one of IdeRequest*.
public component Requests {
    uint verb;
}

/// What a press of an `Requests` node asks with (a project's place in the list); 0 without it.
public component RequestsWith {
    float value;
}

/// A shortcut: a key (engine.input's scancodes), the modifiers held exactly (IdeMod*), the verb, the focus it works under.
public component IdeKey {
    uint key;
    uint mods;
    uint verb;
    uint focus;
}

/// A place the host fills with a picture of its own: where it was laid out goes out in idePlaces[which].
public component IdeSlot {
    uint which;
}
/// The game's viewport, then the CPU panels the host still draws, each in a dock tab of its own (ide.layout).
public const uint IdeSlotViewport = 0u, IdeSlotExplorer = 1u, IdeSlotResources = 2u, IdeSlotCode = 3u,
    IdeSlotInspect = 4u, IdeSlotData = 5u, IdeSlotPerf = 6u, IdeSlotOutput = 7u, IdeSlotWorld = 8u, IdeSlots = 9u;

/// The shortcuts: F8 pause or play, Shift+F8 back a second, F10 step, Shift+F10 back a frame, wherever the keys are;
/// and, while the code doesn't have the keys, the world's edits: Ctrl+Z undo, Ctrl+Shift+Z or Ctrl+Y redo, Delete and
/// Ctrl+D the entity INSPECT picked.
const uint IdeShortcuts = 9u;
uint4 ideShortcut(uint i)
{
    uint4 rows[9] = {
        uint4(KeyF1 + 7u, 0u, IdeRequestToggle, IdeFocusAny),
        uint4(KeyF1 + 7u, IdeModShift, IdeRequestBackSecond, IdeFocusAny),
        uint4(KeyF1 + 9u, 0u, IdeRequestStep, IdeFocusAny),
        uint4(KeyF1 + 9u, IdeModShift, IdeRequestBackFrame, IdeFocusAny),
        uint4(KeyZ, IdeModCtrl, IdeRequestUndo, IdeFocusNone | IdeFocusGame),
        uint4(KeyZ, IdeModCtrl | IdeModShift, IdeRequestRedo, IdeFocusNone | IdeFocusGame),
        uint4(KeyY, IdeModCtrl, IdeRequestRedo, IdeFocusNone | IdeFocusGame),
        uint4(KeyDelete, 0u, IdeRequestDelete, IdeFocusNone | IdeFocusGame),
        uint4(KeyD, IdeModCtrl, IdeRequestDuplicate, IdeFocusNone | IdeFocusGame) };
    return rows[min(i, IdeShortcuts - 1u)];
}

/// The game as the host sent it, or nothing yet.
public IdeGameState ideState(IdeGameState sent, uint count)
{
    IdeGameState s = sent;
    if (count == 0u) {
        s = (IdeGameState)0;
        s.size = float2(1000.0, 600.0);
        s.focus = IdeFocusNone;
    }
    s.size = max(s.size, float2(8.0, 8.0));
    return s;
}

/// Whether the game as it stands can do what `verb` asks; a button that can't is dimmed and its asks dropped.
public bool ideCan(uint verb, IdeGameState s)
{
    uint flags = s.flags;
    if (verb >= IdeRequestPanelOwn) return false;
    if (verb == IdeRequestShow || (verb >= IdeRequestProject && verb <= IdeRequestRunTo) || verb >= IdeRequestDataPick) return true;
    if (verb >= IdeRequestTriangles && verb <= IdeRequestSizeQuarter)
        return !((verb == IdeRequestTriangles || verb == IdeRequestUv) && (s.looks & IdeLookGraph) != 0u);
    if (verb == IdeRequestFixture) return (flags & IdeGameFixtures) != 0u;
    if ((flags & IdeGameRuns) == 0u) return verb == IdeRequestPlayWaiting && (flags & IdeGameWaiting) != 0u;
    bool world = (flags & IdeGameWorld) != 0u;
    if (verb == IdeRequestNodeBack || verb == IdeRequestNodeOn) return (flags & IdeGameCut) != 0u;
    if (verb == IdeRequestBackSecond || verb == IdeRequestBackFrame || verb == IdeRequestReplay || verb == IdeRequestSnap
        || verb == IdeRequestTape || verb == IdeRequestSaveWorld || verb == IdeRequestLoadWorld) return world;
    if (verb == IdeRequestRestore) return world && (flags & IdeGameSnapped) != 0u;
    if (verb == IdeRequestPlayWaiting) return (flags & IdeGameWaiting) != 0u;
    if (verb == IdeRequestEdit || verb == IdeRequestPlay || verb == IdeRequestStop || verb == IdeRequestSaveScene) return world;
    if (verb == IdeRequestUndo) return world && (flags & IdeGameCanUndo) != 0u;
    if (verb == IdeRequestRedo) return world && (flags & IdeGameCanRedo) != 0u;
    if (verb == IdeRequestDelete || verb == IdeRequestDuplicate) return world && (flags & IdeGamePicked) != 0u;
    if (verb >= IdeRequestAddKind && verb <= IdeRequestSetField) return world;
    return true;
}

/// How far the track reaches, in seconds of the game's clock: the tape's last frame, or the clock past it.
public float ideSpan(IdeGameState s)
{
    return max(max(s.tapeEnd, s.time), 1.0 / 240.0);
}

/// Where the track starts: the earliest second the ring reaches, clamped into the run's span.
public float ideReach(IdeGameState s)
{
    return clamp(s.reachStart, 0.0, ideSpan(s));
}

// The asks, kept between frames: the last IdeMostRequests by number % IdeMostRequests, how many were made, and the newest of
// the host's heard. The shortcut table is spawned once.
system ide_requests
    once
{
    list uint4 requested[16];
    list uint count[1];
    list uint ack[1];
    list uint shown[1];      // a panel the host asked to show (IdeSlot*), plus 1; ide.layout takes it
    list uint holds[1];      // 1 while a node is pressed this frame
    list uint built[1];
    if (built[0] != 0u) return;
    built[0] = 1u;
    for (uint i = 0u; i < IdeShortcuts; i++) {
        uint4 row = ideShortcut(i);
        let key = spawn;
        add IdeKey(key: row.x, mods: row.y, verb: row.z, focus: row.w) to key;
    }
}

// A press let go over a node that asks.
system ide_requests_clicked
    after ide_requests
    each event c of UiClicked
{
    if (!has<Requests>(c.entity) || (c.buttons & 1u) == 0u) return;
    uint verb = get<Requests>(c.entity).verb;
    if (verb == IdeRequestSeek || !ideCan(verb, ideState(ideGame[0], ideGame.count))) return;
    float with = has<RequestsWith>(c.entity) ? get<RequestsWith>(c.entity).value : 0.0;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, verb, c.buttons, asuint(with));
}

// A menu's item chosen: its value is the verb.
system ide_requests_chosen
    after ide_requests_clicked
    each event m of MenuChosen
{
    if (m.value == 0u || has<RequestsOwnMenu>(m.menu) || !ideCan(m.value, ideState(ideGame[0], ideGame.count))) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, m.value, 1u, 0u);
}

// A press or a drag on the track asks to seek where the pointer is along the ring's reach.
system ide_requests_seek
    after ide_requests_chosen
    each event d of UiDragged
{
    if (!has<Requests>(d.entity) || (d.buttons & 1u) == 0u || get<Requests>(d.entity).verb != IdeRequestSeek) return;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    if (!ideCan(IdeRequestSeek, s)) return;
    float from = ideReach(s);
    float seconds = from + saturate(d.along.x) * max(ideSpan(s) - from, 1.0 / 240.0);
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestSeek, d.buttons, asuint(seconds));
}

// A shortcut pressed this frame, with exactly its modifiers held, while the keys are where it works.
system ide_requests_keys
    after ide_requests_seek, input_ingest
    each entity e (in IdeKey k)
{
    uint input = input_ingest.state[0];
    if (input == 0u || !has<KeyBits>(input - 1u)) return;
    KeyBits bits = get<KeyBits>(input - 1u);
    if (!keyPressed(bits, k.key)) return;
    uint mods = 0u;
    if (keyHeld(bits, KeyLeftCtrl) || keyHeld(bits, KeyRightCtrl)) mods |= IdeModCtrl;
    if (keyHeld(bits, KeyLeftShift) || keyHeld(bits, KeyRightShift)) mods |= IdeModShift;
    if (keyHeld(bits, KeyLeftAlt) || keyHeld(bits, KeyRightAlt)) mods |= IdeModAlt;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    if (mods != k.mods || (k.focus & s.focus) == 0u || !ideCan(k.verb, s)) return;
    if (ui2dTreeAnyTyping() && k.focus != IdeFocusAny) return;   // the explorer has the keys
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, k.verb, 1u, 0u);
}

// The host's asks (the palette, CPU UI not moved yet, a script), each once, in its order: kept if the game can take them.
system ide_requests_commands
    after ide_requests_keys
    once
{
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    uint ack = ide_requests.ack[0];
    for (uint i = 0u; i < ideCommands.count && i < IdeMostRequests; i++) {
        uint4 command = ideCommands[i];
        if (command.x <= ack) continue;
        ack = command.x;
        if (command.y == IdeRequestShow) { ide_requests.shown[0] = uint(asfloat(command.w)) + 1u; continue; }
        if (!ideCan(command.y, s)) continue;
        uint n = ide_requests.count[0];
        ide_requests.count[0] = n + 1u;
        ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, command.y, command.z, command.w);
    }
    ide_requests.ack[0] = ack;
}

// A node pressed this frame: the world keeps the pointer until it lets go (a splitter, a tab, a button dragged off).
system ide_requests_pressed
    after ide_requests_commands
    each entity e with UiPressed
{
    ide_requests.holds[0] = 1u;
}

system ide_requests_send
    after ide_requests_pressed, ui2d_menu_lists
    once
{
    for (uint i = 0u; i < IdeMostRequests; i++) ideRequests[i] = ide_requests.requested[i];
    bool picking = (ideState(ideGame[0], ideGame.count).flags & IdeGamePicking) != 0u;
    bool holds = ui2dMenuIsOpen() || ide_requests.holds[0] != 0u || ui2dDragActive() != 0u || picking;
    ideAck[0] = uint4(ide_requests.ack[0], holds ? 1u : 0u, ui2dTreeAnyTyping() || ui2dFieldTyping() ? 1u : 0u, 0u);
    ide_requests.holds[0] = 0u;
}

// Every frame, once laid out: where each slot is, for the host to put its picture there; nothing while it is hidden (its
// tab isn't the one in front).
system ide_places
    after ui2d_settle
    each entity e (in IdeSlot slot, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    if (slot.which >= IdeSlots) return;
    if ((n.flags & UiFlagHidden) != 0u) { idePlaces[slot.which] = float4(0.0, 0.0, 0.0, 0.0); return; }
    float4 b = uiUnpackWorld(lw).place.bounds(l.box);
    idePlaces[slot.which] = float4(b.xy, b.zw - b.xy);
}
