module ide.events;

// The IDE's events (Docs/engine.md §1.4).

/// What a request asks the host to do. The numbers are the host's (IdeRequestSystem, IdeCodeChromeLink).
public const uint Toggle = 1, Step = 2, Fast = 3, BackSecond = 4, Replay = 5, Snap = 6, Restore = 7, Reset = 8, Tape = 9,
    PlayWaiting = 10, Seek = 11, Edit = 12, Play = 13, Stop = 14, SaveScene = 15, BackFrame = 16, SaveWorld = 17, LoadWorld = 18,
    NodeBack = 19, NodeOn = 20, Fixture = 21, Triangles = 22, Uv = 23, Inspect = 24, Undefined = 25, Values = 26, Cost = 27,
    Compare = 28, SizeFit = 29, SizeFull = 30, SizeHalf = 31, SizeQuarter = 32, Hold = 33, Undo = 34, Redo = 35,
    DeleteEntity = 36, Duplicate = 37, ShowPanel = 38, Project = 39, Explore = 40, NewStack = 41, NewFolder = 42, NewFile = 43,
    Rename = 44, DeletePlace = 45, RemoveFile = 46, PickEntity = 47, PickPlan = 48, Watch = 49, RunTo = 50, AddKind = 51,
    RemoveKind = 52, SpawnEntity = 53, ParentPick = 54, Unparent = 55, SetField = 56, DataPick = 57, DataClose = 58,
    DataTurn = 59, Output = 60, PerfPick = 61, PerfPasses = 62, PerfPin = 63,
    ShowCodeTab = 64, CloseCodeTab = 65, SplitCode = 66, CloseCodeView = 67,
    FindBack = 68, FindOn = 69, BreakWhen = 70, StopFinding = 71, ShowHistory = 72, OpenChange = 73, OlderChanges = 74, CloseHistory = 75,
    Projects = 76, SearchAll = 77, RevertCode = 78, SaveCode = 79, Browse = 80, SavePicture = 81, SaveData = 82, OpenLook = 83,
    ShowCode = 84, ShowGraph = 85, ShowSpirv = 86, OpenManual = 87;
/// Verbs from here up are a panel's own: its presses carry Asks but aren't sent to the host.
public const uint PanelOwnVerbs = 96;

/// A request to the host. `buttons` are the pointer buttons of the click; `with` is what with: a seek's seconds or a
/// project's place as asuint, a code tab as view << 8 | tab.
public event Request { uint verb; uint buttons; uint with; }
