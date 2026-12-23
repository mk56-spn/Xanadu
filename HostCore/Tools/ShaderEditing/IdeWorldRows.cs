using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// An ask of the IDE's world (<c>ide.requests</c>): its number (from 1, in the order asked), what it asks (<c>IdeRequest*</c>),
/// the buttons that asked, and what with (a seek's seconds).
/// </summary>
internal readonly record struct IdeRequest(uint Number, uint Verb, uint Buttons, float Value)
{
    /// <summary>The game's transport (Docs/engine.md step 3).</summary>
    public const uint Toggle = 1, Step = 2, Fast = 3, BackSecond = 4, Replay = 5, Snap = 6, Restore = 7, Reset = 8, Tape = 9, PlayWaiting = 10, Seek = 11;
    /// <summary>Scenes (Docs/engine.md step 5): edit, play from a snapshot, stop back to it, save the scene to its file.</summary>
    public const uint Edit = 12, Play = 13, Stop = 14, SaveScene = 15;
    /// <summary>Backups (Docs/engine.md step 6): step one frame back, save the world to its file, load it back.</summary>
    public const uint BackFrame = 16, SaveWorld = 17, LoadWorld = 18;
    /// <summary>The paused frame's cut moved a node back or on; the next fixture.</summary>
    public const uint NodeBack = 19, NodeOn = 20, Fixture = 21;
    /// <summary>The look bar: the overlays and pixel maps, the compare, and the size the game renders at.</summary>
    public const uint Triangles = 22, Uv = 23, Inspect = 24, Undefined = 25, Values = 26, Cost = 27, Compare = 28,
        SizeFit = 29, SizeFull = 30, SizeHalf = 31, SizeQuarter = 32;
    /// <summary>Hold the run still (a scrub's start), where <see cref="Toggle"/> flips it.</summary>
    public const uint Hold = 33;
    /// <summary>World edits (Docs/engine.md step 4): undo, redo, and delete or duplicate the entity INSPECT picked.</summary>
    public const uint Undo = 34, Redo = 35, Delete = 36, Duplicate = 37;
    /// <summary>Bring a panel's tab forward, its value the slot (<c>IdeSlot*</c>); the world's own, never relayed back.</summary>
    public const uint Show = 38;
    /// <summary>Open a project, its value its place in the list the world was sent (<c>ide.projects</c>).</summary>
    public const uint Project = 39;
    /// <summary>
    /// The explorer (<c>ide.explorer</c>), each with a row's key in <see cref="Key"/>: open its stack or file, make a stack,
    /// folder or file by it, rename it (the name in the world's <c>ideNamed</c>), delete the place or remove the file.
    /// </summary>
    public const uint Explore = 40, NewStack = 41, NewFolder = 42, NewFile = 43, Rename = 44, DeletePlace = 45, RemoveFile = 46;

    /// <summary>The WORLD tree (<c>ide.world</c>): pick an entity for INSPECT, its id + 1 in <see cref="Key"/>.</summary>
    public const uint PickEntity = 47;

    /// <summary>
    /// INSPECT and RESOURCES (<c>ide.inspect</c>, <c>ide.resources</c>), each with a number + 1 in <see cref="Key"/>: pick a
    /// pass or resource, watch one in DATA or stop, run the paused frame to a pass; add or remove a component or tag
    /// (the kind's number + 1), spawn a child of the picked entity, make the next entity picked its parent (again: give
    /// up), make it a root, set a field (its number; the numbers in <see cref="IdePanelRows.FieldEdit"/>).
    /// </summary>
    public const uint PickPlan = 48, Watch = 49, RunTo = 50, AddKind = 51, RemoveKind = 52, Spawn = 53, ParentPick = 54,
        Unparent = 55, SetField = 56;

    /// <summary>DATA (<c>ide.data</c>): a tab picked or closed (its place + 1), the pool's image so many places on.</summary>
    public const uint DataPick = 57, DataClose = 58, DataTurn = 59;

    /// <summary>OUTPUT (<c>ide.output</c>): open a line's place in the code, the line's key in <see cref="Key"/>.</summary>
    public const uint Output = 60;

    /// <summary>PERF (<c>ide.perf</c>): pick a pass (its place + 1 in <see cref="Key"/>), time every pass or the whole stack, pin the timings or let them go.</summary>
    public const uint PerfPick = 61, PerfPasses = 62, PerfPin = 63;

    /// <summary>
    /// FIND and BREAK WHEN (<c>ide.find</c>), each on the condition typed (<see cref="IdeFindLink.Condition"/>): go to where it last
    /// became true, to where it next does, wait for it on the live run or stop waiting, give up the search. HISTORY: list the
    /// changes of INSPECT's selected value (its number), go to one listed (its place), list those before, put the list away.
    /// </summary>
    public const uint FindBack = 68, FindOn = 69, BreakWhen = 70, StopFinding = 71, ShowHistory = 72, OpenChange = 73, OlderChanges = 74, CloseHistory = 75;

    /// <summary>
    /// The masthead and the title (<c>ide.page</c>): pick a project, search everything, put the code back, save it, browse
    /// every stack, save the preview as a PNG, save the data files, the look's window, and the code, its graph or its SPIR-V.
    /// </summary>
    public const uint Projects = 76, SearchAll = 77, RevertCode = 78, SaveCode = 79, Browse = 80, SavePicture = 81, SaveData = 82,
        OpenLook = 83, ShowCode = 84, ShowGraph = 85, ShowSpirv = 86, OpenManual = 87;

    /// <summary>The ask's value as the word it was sent as: an explorer or WORLD row's key.</summary>
    public uint Key => BitConverter.SingleToUInt32Bits(Value);
}

/// <summary>
/// <c>ui.ui2d_tree</c>'s <c>TreeItem</c>, as the explorer sends it (<c>ide.explorer</c>'s <c>ideFiles</c>): its name, its
/// parent's place in the list (<see cref="None"/> at the top), its key, its flags and its label's colour (RGBA8; 0 the
/// theme's text).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeFileRow
{
    public const uint None = uint.MaxValue;

    /// <summary>
    /// The tree's flags (it has items under it; open it, select it when it arrives; a click opens it; its name dimmed;
    /// edit its name when it arrives), then the explorer's (its menu).
    /// </summary>
    public const uint Branch = 1, Reveal = 2, Current = 4, Pickable = 8, Dimmed = 16, Rename = 32, MenuPlace = 256, MenuFile = 512;

    /// <summary>Where a paged tree's row (<c>ide.world</c>'s) says how deep it sits, in its flags.</summary>
    public const int DepthShift = 16;

    public Name48 Name;
    public uint Parent, Key, Flags, Colour;

    /// <summary>Forty-eight characters, four a uint, low byte first; past them cut.</summary>
    [InlineArray(12)]
    public struct Name48
    {
        private uint _word;

        public static Name48 Of(string text)
        {
            var words = new Name48();
            for (int i = 0; i < Math.Min(text.Length, 48); i++)
                words[i >> 2] |= (uint)(text[i] is >= ' ' and <= '~' ? text[i] : '?') << ((i & 3) * 8);
            return words;
        }
    }
}

/// <summary><c>ide.projects</c>' <c>IdeProjectRow</c>: a project the picker lists, its name, a line about it, and whether it was opened last.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeProjectRow
{
    public const uint Last = 1;

    public IdeGameRow.Words Name, NoteHead, NoteTail;
    public uint Flags;
    private uint _pad0, _pad1, _pad2;

    public static IdeProjectRow Of(string name, string note, bool last) => new()
    {
        Name = IdeGameRow.Words.Of(name),
        NoteHead = IdeGameRow.Words.Of(note),
        NoteTail = IdeGameRow.Words.Of(note.Length > 32 ? note[32..] : null),
        Flags = last ? Last : 0,
    };
}

/// <summary>
/// <c>ide.page</c>'s <c>HeadRow</c>: the project's name, the open stack's, what the disk refused, the stack's folder, what a frame takes on the
/// GPU and what it may, and the flags.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeHeadRow
{
    /// <summary>The code has unsaved edits; the code's place shows its graph, or its SPIR-V.</summary>
    public const uint Unsaved = 1, Graph = 2, Spirv = 4;

    public IdeGameRow.Words Project, StackHead, StackTail, NoteHead, NoteTail, Folder;
    public float FrameMs, BudgetMs;
    public uint Flags;
    private uint _pad0;

    /// <summary>The stack's own name is the title, and its folder goes under it.</summary>
    public void Stack(string path)
    {
        int cut = path.LastIndexOf('/');
        (StackHead, StackTail) = Split(path[(cut + 1)..]);
        Folder = IdeGameRow.Words.Of(cut > 0 ? path[..cut] : null);
    }

    public void Note(string words) => (NoteHead, NoteTail) = Split(words);

    private static (IdeGameRow.Words, IdeGameRow.Words) Split(string text) =>
        (IdeGameRow.Words.Of(text), IdeGameRow.Words.Of(text.Length > 32 ? text[32..] : null));
}

/// <summary>
/// <c>ide.explorer</c>'s <c>ideFilesAt</c> (a <c>uint4</c>): the number of the list of rows and how many it holds; and a
/// row of <c>ide.world</c>'s <c>ideEntitiesAt</c> (<see cref="IdeWorldTree.Send"/>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct IdeFilesAt(uint Number, uint Count, uint Pad0, uint Pad1);

/// <summary>A row of <c>ide.page</c>'s <c>idePageWas</c> inbox (a <c>uint4</c>; <see cref="IdePageKeep"/> fills them as words).</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct IdeDockRow(uint X, uint Y, uint Z, uint W);

/// <summary>A row of <c>ide.requests</c>' <c>ideCommands</c> inbox (a <c>uint4</c>): an ask the host passes on, as <see cref="IdeRequest"/>'s words.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct IdeCommand(uint Number, uint Verb, uint Buttons, uint Value);

/// <summary><c>ide.requests</c>' <c>IdeGameState</c>: the game as the IDE's world shows it (<see cref="IdeWorld.State"/>).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeGameRow
{
    public const uint Runs = 1, Paused = 2, Replaying = 4, Waiting = 8, Stopped = 16, Busy = 32, World = 64, Snapped = 128,
        Editing = 256, ScenePlays = 512, Cut = 1024, Fixtures = 2048, FixtureRuns = 4096,
        CanUndo = 8192, CanRedo = 16384, Picked = 32768, Picking = 65536, Unkept = 131072;

    /// <summary><see cref="Looks"/>: what the look bar has on.</summary>
    public const uint Triangles = 1, Uv = 2, Inspect = 4, Undefined = 8, Values = 16, Cost = 32, Compare = 64,
        SizeFull = 128, SizeHalf = 256, SizeQuarter = 512, Graph = 1024;

    /// <summary><see cref="Focus"/>: who has the keys.</summary>
    public const uint FocusNone = 1, FocusText = 2, FocusGame = 4;

    /// <summary>
    /// The game's name, the waiting stack's, where the paused frame is cut and the fixture it runs from: four characters a
    /// uint, low byte first; 32 each, cut there.
    /// </summary>
    public Words GameName, WaitingName, CutWords, FixtureName;
    public Vector2 Size;
    public uint Flags, Looks, Frame;
    public float Time;
    public uint TapeAt, TapeCount;
    public float TapeEnd;
    public float ReachStart;
    public uint Focus;
    /// <summary>What a frame of the preview takes on the GPU, in ms, while it is held back for it (<see cref="PreviewPace.Held"/>); 0 while it isn't.</summary>
    public float HeldMs;

    [InlineArray(8)]
    public struct Words
    {
        private uint _word;

        public static Words Of(string? text)
        {
            var words = new Words();
            for (int i = 0; text is not null && i < Math.Min(text.Length, 32); i++)
                words[i >> 2] |= (uint)(text[i] is >= ' ' and <= '~' ? text[i] : '?') << ((i & 3) * 8);
            return words;
        }
    }
}
