using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Core.Rendering.Rhythm;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A shader stack's files being edited with their preview: the texts, their problems (Slang's and
/// <see cref="SlangLint"/>'s, marking their lines), and a compile off the frame whenever typing pauses, shown by an
/// <see cref="IEditorPreview"/>. The code is seen through one view (<see cref="EditorGroup"/>: the text editor, its
/// tabs, completion and hovers) or two side by side (SPLIT, Ctrl+\); the last one with the keys is the one the
/// files, the problems and the clips open texts in. It lives in its owner's laid-out slots
/// (<see cref="ShaderEditorSlots"/>): its UI parts are nodes in them, moving with the layout in the same frame, and
/// what it draws itself follows their boxes each <see cref="Update"/>. Shared by the shader tool and the docs.
/// <para>
/// The code's shapes have handles to drag on the preview, from the library's tags (<see cref="PreviewHandles"/>).
/// Each view's tabs are the texts open in it (Rider's way): the owner opens, adds, renames and removes the stack's files
/// (<see cref="ShowFile"/>, <see cref="AskNewFile"/>, <see cref="RenameStackFile"/>, <see cref="AskRemoveFile"/>), and the
/// editor composes them (<see cref="ShaderStack.Compose"/>) for each compile, every problem landing on its own file.
/// </para>
/// </summary>
internal sealed partial class ShaderCodeEditor : IDisposable
{
    /// <summary>How long typing has to pause before a compile starts.</summary>
    private const float Settle = 0.3f;

    private readonly EntityStore _entities;
    private readonly EditorChrome _chrome;
    private readonly EditorTuning _tuning;
    private readonly IEditorPreview _view;
    private readonly ClipTimeline _timeline;
    private readonly ShaderEditorSlots _slots;

    /// <summary>The nodes it made in its slots: the views' row, and under the preview the clips, the problems, the values' room, the key guide.</summary>
    private readonly StackGraphView _graph;
    private readonly UiNode _rest, _problemsNode, _tuningNode, _guideNode;
    private readonly TimelineColumn _column;
    private int _guideLines = -1;
    private readonly PlayStandIns _standIns = new();
    private readonly PreviewHandles _handles;
    private readonly PreviewView _camera;
    private int _clipsVersion = -1;
    private Rect2 _preview;

    /// <summary>The views of the code, side by side; the focused one last had the keys.</summary>
    private readonly EditorGroups _groups;
    private EditorGroup Focused => _groups.Focused;

    /// <summary>The library's names, read off the frame; made again when a module is saved.</summary>
    public EditorLibrary Library { get; private set; } = null!;

    /// <summary>The shader's text shown in the view with the keys.</summary>
    private Tab Main => Focused.Main;

    /// <summary>Every problem as the list under the preview shows it, and the text each is on (null: none of them).</summary>
    private List<SlangProblem> _shownProblems = [];
    private List<Tab?> _listed = [];

    /// <summary>The last compile's problems that aren't on any of the shader's lines.</summary>
    private List<SlangProblem> _global = [];

    /// <summary>Every type a local can be declared with, for the lint: Slang's and the library's.</summary>
    private readonly HashSet<string> _typeNames;
    /// <summary>Each shape's cost a pixel, from the library's @cost tags, for the cost warnings.</summary>
    private readonly Dictionary<string, float> _shapeCosts;
    private int _compiledVersion = -1;
    private float _sinceEdit;
    private bool _everCompiled;
    private Vector2 _pointer;
    private string _status = "compiling…";
    private Color _statusColour = UiRole.TextMuted;
    private Task<Compiled>? _compiling;

    /// <summary>What a compile off the frame hands back.</summary>
    private sealed record Compiled(
        int Version, string Source, List<Placed> Places, PreviewBuild? Build, string? Error, long Ms, double SlangMs, List<SlangProblem> Lint);

    /// <summary>Edits a shader stack's files; <paramref name="stack"/> names it, as <see cref="ShaderStack.Compose"/> labels them.</summary>
    /// <param name="preview">Makes the preview, drawing under the item it is given.</param>
    public ShaderCodeEditor(EntityStore entities, Handle parent, ShaderEditorSlots slots, string stack, IReadOnlyList<StackFile> files,
        Func<Handle, IEditorPreview> preview)
    {
        (_entities, _stack, _slots) = (entities, stack, slots);
        if (files.Count == 0)
            files = [ShaderStack.NewStack()];
        _preview = UiLayout.Box(slots.Preview.With(new PointerAt()).Input().Entity);
        _pointer = _preview.GetCenter();
        // The text as opened is usually in the shader cache; the first edit isn't, and shouldn't wait for Slang to start.
        SlangShaders.Prepare();

        // The code's column: the files, then the views of the code side by side taking the rest.
        slots.Code.Cross(StackCrossAlignment.Stretch);
        (UiNode groupsRow, _graph, _fileColumn) = FileColumn.Beside(slots.Code, slots.Files && slots.Column);
        // Under the preview: the clips, then the rest on the column's own background.
        slots.Side.Gap(UnderGap).Cross(StackCrossAlignment.Stretch);
        _column = new TimelineColumn(slots.Side);
        _rest = slots.Side.Column().Grow().Cross(StackCrossAlignment.Stretch).Fill(EditorChrome.ColumnColour);
        _problemsNode = _rest.Column().Height(EditorChrome.ProblemsHeight);
        _tuningNode = _rest.Add(new Scroll(grow: 1, stretch: true)).Node;
        _guideNode = _rest.Column();

        // Every library folder: the API's (xanadu/) and the game's (rhythm/).
        string library = SlangShaders.LibraryPath ?? "";
        SlangHints hints = SlangHints.FromLibrary(library);
        // The first view is made first, so everything after draws over the code.
        MakeFiles(files);
        _groups = new EditorGroups(this, entities, groupsRow.Cross(StackCrossAlignment.Stretch), parent, hints, SlangColours.FromLibrary(library), slots.Files);
        _groups.Start(_files.Find(file => file.File == FirstOpen(files).Name) ?? _files[0]);
        _view = preview(Expandable(CanvasChildren.Child(parent), entities));
        _view.Place(_preview);
        _timeline = _column.Make(entities, parent, _view.TakesClock);
        _timeline.Jump += (line, column) =>
        {
            if (Unjoin(_clipPlaces, line + 1) is not ({ } tab, int own))
                return;
            OpenFile(tab);
            Main.Buffer.Place(own - 1, column);
            Focus();
        };
        _timeline.Released += Focus;
        _chrome = new EditorChrome(entities, slots.Bar, slots.Divider, _problemsNode, _guideNode);
        _chrome.Help = [.. _view.Help, .. _chrome.Help];
        _tuning = new EditorTuning(_tuningNode, TuningPad, _view.Provided.Select(value => value.Name).Append(SlangShaders.ClockOverride).Append(ProbeNodes.Window).Append(ShapeSites.Canvas).Append(PixelInspect.Uniform));
        Inspector = new PixelInspector(entities);
        _typeNames = [.. SlangSyntax.BuiltInTypes, .. hints.Types, .. hints.Aliases, .. _view.Types];
        _shapeCosts = hints.Costs;
        _drag = new DragPreview(_view, _tuning, () => _handles!.Lift(Main.Buffer.Text), ComposedWith);
        _handles = new PreviewHandles(entities, (name, index) => Library.Completions.ParameterNames(name, index), _tuning, _drag);
        _handles.Tags = (Library = new EditorLibrary(_view)).Tags;
        _camera = new PreviewView(entities);
        Plan = new StackPlan(entities);
    }

    /// <summary>The last good compile's passes and resources as entities, and which one is selected.</summary>
    public StackPlan Plan { get; }

    /// <summary>Whether the stack runs (pause, step); null for a preview without run control.</summary>
    public PreviewRun? Run => _view.Run;

    /// <summary>Drops the stack's kept state and starts its clock again, without compiling.</summary>
    public void ResetRun() => _view.Reset();

    /// <summary>The GRAPH board: the plan as boxes, sharing its selection.</summary>
    public StackGraphView Board => _graph;

    /// <summary>The plan's nodes with the tuned values, as run to pass names them (<see cref="RunNodes"/>); none before a good compile.</summary>
    public string?[] RunNodes() => _compiledStack is { } stack ? ShaderEditing.RunNodes.Of(stack, name => stack.ScheduleValue(name, _tuning.Value(name))) : [];

    /// <summary>Ctrl+S on the shader's own text: the owner saves the stack. Without a handler the key does nothing.</summary>
    public void SaveShader() => SaveRequested?.Invoke();

    /// <summary>Ctrl+S on a library tab: writes its module, and the shader compiles again.</summary>
    public void SaveModule(Tab tab)
    {
        if (!SlangShaders.WriteLibraryModule(tab.Path!, tab.Buffer.Text, out string? error))
        {
            (_status, _statusColour) = ($"{tab.Label} not saved: {error}", UiRole.Bad);
            return;
        }

        tab.Saved();
        _handles.Tags = (Library = new EditorLibrary(_view)).Tags;
        // The shader imports what was just written: compile it again.
        _compiledVersion = -1;
        _sinceEdit = Settle;
    }

    /// <summary>The pixel inspector: the open file's values at a pixel picked on the preview.</summary>
    public PixelInspector Inspector { get; }

    /// <summary>A stack's files as they are now, by name.</summary>
    public List<StackFile> Files => [.. _files.Select(file => new StackFile(file.File ?? "shade.slang", file.Buffer.Text))];

    /// <summary><see cref="Files"/> with the open file's shapes marked for the GPU to report (<see cref="ShapeSites"/>).</summary>
    private List<StackFile> SitedFiles() =>
        [.. _files.Select(file => new StackFile(file.File ?? "shade.slang", file == Main ? Inspector.Instrument(_handles.Sited(file.Buffer.Text)) : file.Buffer.Text))];

    /// <summary>The source a compile would read with <paramref name="text"/> in place of the open file's.</summary>
    private string ComposedWith(string text) =>
        _stack is null
            ? text
            : ShaderStack.Compose(_stack, [.. _files.Select(file => new StackFile(file.File!, file == Main ? text : file.Buffer.Text))]);

    /// <summary>Changes with every edit of the shader's text, and every file added, renamed or removed.</summary>
    public int Version => _files.Aggregate(_structure, (version, file) => unchecked(version * 31 + file.Buffer.Version));

    /// <summary>Ctrl+S in the code. Without a handler the key does nothing.</summary>
    public event Action? SaveRequested;

    /// <summary>
    /// Whether the stack's render graph stands where the code is: its passes, the data
    /// they share and who reads and writes what, as of the last compile that worked.
    /// </summary>
    public bool ShowsGraph
    {
        get => _showsGraph;
        set
        {
            _showsGraph = value;
            _groups.Hide(value);
            _graph.Node.Hidden(!value);
        }
    }

    private bool _showsGraph;

    /// <summary>The last stack that compiled: its graph is read again each frame, with the values as they are tuned now.</summary>
    private CompiledShader? _compiledStack;

    /// <summary>Where the editor says what it couldn't do (a name refused); nothing is said without one.</summary>
    public ToastSystem? Toasts { get; set; }

    /// <summary>Puts the code back in its box and focused, after a press elsewhere took its focus.</summary>
    public void Focus() => Focused.Focus();

    /// <summary>Opens the find bar (with the replace row) over the view with the keys.</summary>
    public void Find(bool replace) => Focused.Find.Show(replace);

    /// <summary>Goes to a place (from 0) in the stack's file <paramref name="file"/> (null: the text shown), or in a library module, with the keys.</summary>
    public void GoTo(string? file, int line, int column, LibraryPlace? module = null)
    {
        RecordJump();
        if (module is { } place)
            Focused.Open(place);
        else if (file is not null && _files.Find(tab => tab.File == file) is { } tab)
            OpenFile(tab);
        if (module is null)
            Focused.Place(line, column);
        Focus();
    }

    /// <summary>The text shown in the view with the keys.</summary>
    public TextBuffer ShownBuffer => Focused.Shown.Buffer;

    /// <summary>Space between the clips and the column under them, and round the values.</summary>
    private const float UnderGap = 8, TuningPad = 12;

    /// <summary>
    /// What it draws itself follows its nodes' boxes as this frame laid them out: the
    /// preview quad (so the shader sees its new size), the chrome, the clips, the popups'
    /// bounds and the question over the code. The key guide gives way, a line at a time
    /// from its end, so the values keep room.
    /// </summary>
    private void Follow()
    {
        Rect2 preview = PreviewArea();
        _groups.Follow();
        if (preview != _preview && preview.Size.X > 0 && _preview.Size.X > 0)
        {
            // The pointer keeps its place on the preview as a fraction of it.
            Vector2 at = (_pointer - _preview.Position) / _preview.Size;
            _pointer = preview.Position + at * preview.Size;
        }

        if (preview != _preview)
        {
            _preview = preview;
            _view.Place(preview);
        }

        _column.Place();
        _chrome.Place(preview);
        _tuning.Follow();

        float room = UiLayout.Box(_rest.Entity).Size.Y - EditorChrome.ProblemsHeight - TuningPad * 2
                     - EditorChrome.MinTuningRows * EditorChrome.RowHeight;
        int lines = _chrome.HelpFitting(room);
        if (lines != _guideLines)
        {
            _guideLines = lines;
            _guideNode.Height(EditorChrome.HelpHeight(lines));
            _chrome.ShowHelp(lines);
        }
    }

    public void Render(MoonWorks.Graphics.CommandBuffer commands) => _view.Render(commands);

    /// <summary>The view the handles are shown through: the camera's, and a [Target]'s pixels scaled up to where they show in the square.</summary>
    private PanZoom HandleView()
    {
        PanZoom view = _camera.View;
        _handles.Target = null;
        if (_view.Target is var (width, height))
        {
            _handles.Target = new Vector2(width, height);
            view.Zoom *= PreviewSize.Fit(_preview, width, height).Size.X / width;
        }

        return view;
    }

    /// <summary>After the UI's systems: follows what they did, compiles, and draws the shader's parts. The keys are for the stand-ins and the questions.</summary>
    public void Update(float delta, float time, MoonWorks.Input.Inputs? inputs)
    {
        var laps = TickLaps.Start();
        Follow();
        if (_showsGraph && _compiledStack is { } stack)
            _graph.Show(stack, _tuning.Version, name => stack.ScheduleValue(name, _tuning.Value(name)));
        _graph.Update();
        bool asking = _groups.Answer(inputs, _files);
        laps.Lap("editor: layout, graph");
        _camera.Follow(_preview);
        _view.UseCamera(_camera.Camera(_preview));
        // The pointer counts only over the preview; elsewhere the shader keeps where it last was (the middle at first).
        PointerAt at = _slots.Preview.Entity.TryGetComponent(out PointerAt found) ? found : default;
        Vector2 mouse = at.In(UiLayout.Box(_slots.Preview.Entity));
        bool over = at.Over && _preview.HasPoint(mouse);
        _handles.Follow(_preview, HandleView(), Focused.OnMain && SquareShown && !Inspector.On ? Main.Buffer : null, Main.History,
            () => { if (_expand?.Expanded != true) Focus(); }, _view.Material?.Reports, over ? mouse : null);
        _view.UseProbe(ShapeSites.Canvas, _handles.Probe);
        _compiledVersion = Inspector.Follow(_view, _preview, HandleView(), _handles.Probe, at.Held && over) ? -1 : _compiledVersion;
        Inspector.Show(_groups.All, _view.Material?.Reports, DebugSites, _stack is null ? "" : LabelOf(Main));
        laps.Lap("editor: shape handles");
        if (!asking)
            Point();

        _groups.FollowPopups(Library, delta);
        _sinceEdit = _groups.Edited ? 0 : _sinceEdit + delta;
        laps.Lap("editor: pointer, popups, hover");

        int version = Version;
        CompileOrHold(version);

        // The clips follow the shader's text as it is typed, not the last compile.
        if (_clipsVersion != version)
        {
            _clipsVersion = version;
            (string joined, _clipPlaces) = Joined();
            _column.Use(joined);
            _tuning.UseStandIns(PlayStandIns.Needed(joined));
        }

        laps.Lap("editor: compile, clips");
        // While the code doesn't have the keys (a press on the preview took them), the play keys are the shader's.
        if (inputs is not null && !_groups.AnyFocused)
            _standIns.PressKeys(inputs);
        // A preview with run control runs the stack on its own clock, which the clips show; others keep the host's time.
        _timeline.Run = _view.Run;
        _view.Run?.Tick(delta);
        _timeline.Advance(delta, _view.TakesClock ? null : _view.Run?.Clock.Time ?? time);
        (float seconds, float beats) = _timeline.Clock;
        _view.UseClock(seconds, beats);
        _view.UseProbe(ProbeNodes.Window, _column.ProbeWindow);

        if (_preview.HasPoint(mouse))
            _pointer = mouse;
        _standIns.Update(delta, _pointer, _preview, _timeline.Progress, seconds, beats, _tuning);
        UpdateView();
        laps.Lap("editor: clock, stand-ins, view");

        TextBuffer buffer = Focused.Shown.Buffer;
        _chrome.Show(new EditorState(
            buffer.Line, buffer.Column, _status, _statusColour,
            PreviewStale: SquareShown && (_shownProblems.Exists(problem => problem.Severity == SlangSeverity.Error) || !_everCompiled),
            PreviewNote: _everCompiled ? "showing the last version that compiled" : "nothing has compiled yet",
            _shownProblems, _offered));
        laps.Lap("editor: draw chrome (bar, problems, guide)");
        _column.Draw();
        laps.Lap("editor: draw clips");
        _groups.Draw();
        laps.Lap("editor: draw hover, completion, tabs");
        DrawFiles(inputs);
        laps.Lap("editor: files");
    }

    /// <summary>The files, and a press on a problem jumping the shader's text to it; nothing while a handle is held.</summary>
    private void Point()
    {
        if (_handles.Dragging || PressFiles())
            return;
        if (_chrome.TakeJump() is { } problem && _shownProblems.IndexOf(problem) is >= 0 and int index && _listed[index] is { } on)
        {
            OpenFile(on);
            Main.Buffer.Place(problem.Line - 1, problem.Column - 1);
            Focus();
        }
    }

    public void Dispose()
    {
        _groups.Dispose();
        _tuning.Dispose();
        DisposeFiles();
        _column.Dispose();
        Plan.Dispose();
        _view.Dispose();
        _graph.Delete(); _expand?.Delete(); _handles.Delete(); _camera.Delete(); _chrome.Delete();
        UiLayout.DeleteSubtree(_rest.Entity);
    }
}
