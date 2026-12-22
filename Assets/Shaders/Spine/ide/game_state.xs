module ide.game_state;
using ide.events;

// The game as the host sees it, sent every frame (`ideGame`), and which requests it can take as it stands.

/// Flags: a run is shown; it is paused; it replays the tape; a stack waits to be played; the world stopped full; frames asked for
/// still have to run; it is a Spine world (the ways back work); SNAP kept a world; the scene is held for editing; it plays from
/// the edited scene; the paused frame is cut after a node; the stack has fixtures; it runs from one; the world's edits can be
/// undone, redone; INSPECT picked an entity; the IDE waits for a project to be picked; the world is too big to keep snapshots of.
public const uint GameRuns = 1, GamePaused = 2, GameReplaying = 4, GameWaiting = 8, GameStopped = 16, GameBusy = 32,
    GameWorld = 64, GameSnapped = 128, GameEditing = 256, GameScenePlays = 512, GameCut = 1024, GameFixtures = 2048,
    GameFixtureRuns = 4096, GameCanUndo = 8192, GameCanRedo = 16384, GamePicked = 32768, GamePicking = 65536, GameUnkept = 131072;
/// Looks: the ways of looking at the game that are on, the size it renders at, and whether it shows a graph.
public const uint LookTriangles = 1, LookUv = 2, LookInspect = 4, LookUndefined = 8, LookValues = 16, LookCost = 32,
    LookCompare = 64, LookSizeFull = 128, LookSizeHalf = 256, LookSizeQuarter = 512, LookGraph = 1024;
/// Who has the keys: nothing typed into, a text (the code, a field), the game. A shortcut takes a mask of them.
public const uint FocusNone = 1, FocusText = 2, FocusGame = 4, FocusAny = 7;

/// Names, four characters a uint, low byte first, 32 each: the game, the stack waiting, where the paused frame is cut, the
/// fixture it runs from. Then the world's area in pixels, the flags and looks, the frames run since RESET, its clock, where
/// it is on the tape and how long the tape is, the clock of the tape's last frame, the earliest second the ring reaches,
/// who has the keys, and what a frame takes on the GPU in ms while the preview is held back for it (0 while it isn't).
public struct GameState {
    uint4 game0; uint4 game1; uint4 waiting0; uint4 waiting1; uint4 cut0; uint4 cut1; uint4 fixture0; uint4 fixture1;
    float2 size; uint flags; uint looks; uint frame; float time; uint tapeAt; uint tapeCount; float tapeEnd; float reachStart;
    uint focus; float heldMs;
};

inbox GameState ideGame[1];

/// The game as the host sent it this frame, or an empty one before it has.
public GameState game()
{
    GameState s = ideGame[0];
    if (ideGame.count == 0) {
        s = (GameState)0;
        s.focus = FocusNone;
    }
    return s;
}

/// Whether the game as it stands can do what `verb` asks. A button that can't is dimmed, and its requests are dropped.
public bool can(uint verb)
{
    GameState s = game();
    uint flags = s.flags;
    bool world = (flags & GameWorld) != 0;
    if (verb >= PanelOwnVerbs) return false;
    if (verb >= ShowCodeTab || verb == ShowPanel || (verb >= Project && verb <= RunTo) || verb >= DataPick) return true;
    if (verb >= Triangles && verb <= SizeQuarter) return !((verb == Triangles || verb == Uv) && (s.looks & LookGraph) != 0);
    if (verb == Fixture) return (flags & GameFixtures) != 0;
    if ((flags & GameRuns) == 0) return verb == PlayWaiting && (flags & GameWaiting) != 0;
    if (verb == NodeBack || verb == NodeOn) return (flags & GameCut) != 0;
    if (verb == BackSecond || verb == BackFrame || verb == Replay || verb == Snap || verb == Tape || verb == SaveWorld || verb == LoadWorld) return world;
    if (verb == Restore) return world && (flags & GameSnapped) != 0;
    if (verb == PlayWaiting) return (flags & GameWaiting) != 0;
    if (verb == Edit || verb == Play || verb == Stop || verb == SaveScene) return world;
    if (verb == Undo) return world && (flags & GameCanUndo) != 0;
    if (verb == Redo) return world && (flags & GameCanRedo) != 0;
    if (verb == DeleteEntity || verb == Duplicate) return world && (flags & GamePicked) != 0;
    if (verb >= AddKind && verb <= SetField) return world;
    return true;
}

/// How far the tape's track reaches, in seconds of the game's clock: the tape's last frame, or the clock past it.
public float trackEnd() { GameState s = game(); return max(max(s.tapeEnd, s.time), 1.0 / 240); }

/// Where the track starts: the earliest second the ring reaches.
public float trackStart() { return clamp(game().reachStart, 0, trackEnd()); }
