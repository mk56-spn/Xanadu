using Friflo.Engine.ECS;
using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What a compile reads and what it gives back (<see cref="CompileSystem"/>): the build shown, its problems and colour conversions spread back over the texts they are on.</summary>
internal sealed partial class ShaderCodeEditor
{
    private readonly DragPreview _drag;

    /// <summary>The texts as a compile reads them, and what reads them (<see cref="CompileSystem"/>).</summary>
    internal CompileInputs CompileInputs()
    {
        (string joined, List<Placed> places) = Joined();
        return new CompileInputs(Version, joined, places, _stack, Files, SitedFiles(), _view, _typeNames, _shapeCosts);
    }

    /// <summary>The preview, the handles' drag, the values and the preview's slot, for the session's systems.</summary>
    internal IEditorPreview View => _view;
    internal DragPreview Drag => _drag;
    internal EditorTuning Tuning => _tuning;
    internal UiNode PreviewSlot => _slots.Preview;
    internal UiNode PreviewPointer => _expand is { Expanded: true } ? _expand.Catcher : _slots.Preview;

    /// <summary>The shader's text was typed in this frame.</summary>
    internal bool Edited => CodeViews.Of(_session).Exists(view => view.Did.Edited && view.OnMain);

    /// <summary>Every problem as the list under the preview shows it, and each one's fixes in step with it.</summary>
    internal List<SlangProblem> ShownProblems => _shownProblems;
    internal List<List<SlangFix>> Offered => _offered;

    /// <summary>COMPARE's saved stack problem, listed with the problems; null when there is none.</summary>
    private string? _compareProblem;

    /// <summary>Puts the saved stack's problem in the list when it changed (null clears it).</summary>
    internal void ShowCompareProblem(string? problem)
    {
        if (problem == _compareProblem)
            return;
        _compareProblem = problem;
        ListProblems();
    }

    /// <summary>The preview's camera, the shapes' handles, the clips (their column and clock), the play stand-ins, for <see cref="PreviewSystem"/>.</summary>
    internal PreviewView Camera => _camera;
    internal PreviewHandles Handles => _handles;
    internal TimelineColumn Clips => _column;
    internal ClipTimeline Timeline => _timeline;
    internal PlayStandIns StandIns => _standIns;

    /// <summary>The bar, the problems and the guide, and the column under the preview they share, for <see cref="ChromeSystem"/>.</summary>
    internal EditorChrome Chrome => _chrome;
    internal UiNode Rest => _rest;
    internal UiNode Guide => _guideNode;

    /// <summary>A view of the code has the keys.</summary>
    internal bool AnyFocused => CodeViews.Of(_session).Exists(view => view.Focused);

    /// <summary>Shows on the preview's frame whether <paramref name="game"/> has the keys.</summary>
    internal void ShowKeys(bool game) => _expand?.ShowKeys(game);

    /// <summary>The handles follow the open file's shapes, when it shows and the square is up; a press on one gives the code the keys back.</summary>
    internal void FollowHandles(Rect2 preview, Vector2? pointer) =>
        _handles.Follow(preview, HandleView(preview), Focused.OnMain && SquareShown && !Inspector.On ? Texts.Buffer(Main) : null, Texts.History(Main),
            () => { if (_expand?.Expanded != true) Focus(); }, _view.Material?.Reports, pointer);

    /// <summary>The inspector's values for the picked pixel, beside the open file's lines.</summary>
    internal void ShowInspector() =>
        Inspector.Show(CodeViews.Of(_session), _view.Material?.Reports, DebugSites, _stack is null ? "" : LabelOf(Main),
            Maps.Ranges(_session, _view.Material?.Reports, (_view as EffectPreview)?.Spine));

    /// <summary>A good compile's build to the preview, and everything read from it; what the preview says of it.</summary>
    internal string Show(PreviewBuild build, string source)
    {
        string status = _view.Show(build);
        _drag.Replaced();
        _fixtures.Compiled(build.Fixtures ?? [], build.Fixture);
        var world = build.Result as Xanadu.Slang.Spine.SpinePlan;
        _session.GetComponent<LastBuild>() = new LastBuild
        {
            Stack = build.Stack, World = world, Shape = world is not null ? Xanadu.Slang.Spine.SpineGraph.Of(world) : build.Stack is { } stack ? StackGraph.Of(stack) : null, Sites = DebugNodes.Sites(build.Result as string ?? source),
        };
        FollowShape();
        return status;
    }

    /// <summary>The fixtures the stack runs from (<see cref="StackFixtures"/>), on the session as <see cref="Fixtures"/>.</summary>
    private readonly StackFixtures _fixtures = new();

    /// <summary>The last good compile's <c>print</c> calls, numbered as its ring reports them (<see cref="DebugNodes"/>).</summary>
    private IReadOnlyList<DebugSite> DebugSites => _session.GetComponent<LastBuild>().Sites;

    private Action<Signal<GoToDeclaration>>? _onDeclaration;
    private Action<Signal<GoToPlace>>? _onPlace;
    private Action<Signal<ChecksFailing>>? _onChecks;
    private Action<Signal<WatchedValues>>? _onWatched;
    private Action<Signal<PerfNotes>>? _onPerf;
    private Action<Signal<GoToText>>? _onGoTo;

    /// <summary>Hears the panels' asks on the session while this editor is its editor; the next one hears them after it.</summary>
    private void Listen(bool on)
    {
        if (on)
        {
            _session.AddSignalHandler(_onDeclaration = signal => ShowDeclaration(signal.Event.Name));
            _session.AddSignalHandler(_onPlace = signal => ShowPlace(signal.Event.Label, signal.Event.Line));
            _session.AddSignalHandler(_onChecks = signal => ShowChecks(signal.Event.Failed));
            _session.AddSignalHandler(_onWatched = signal => UpdateWatchInlays(signal.Event.Values));
            _session.AddSignalHandler(_onPerf = signal => UpdatePerfNotes(signal.Event.Perf));
            _session.AddSignalHandler(_onGoTo = signal => GoTo(signal.Event.File, signal.Event.Line, signal.Event.Column, signal.Event.Module));
            return;
        }

        _session.RemoveSignalHandler(_onDeclaration!);
        _session.RemoveSignalHandler(_onPlace!);
        _session.RemoveSignalHandler(_onChecks!);
        _session.RemoveSignalHandler(_onWatched!);
        _session.RemoveSignalHandler(_onPerf!);
        _session.RemoveSignalHandler(_onGoTo!);
    }

    /// <summary>
    /// Shows the GPU checks failing now as problems on their lines (<see cref="TextProblems.Firing"/>), beside the compile's;
    /// an empty list clears them.
    /// </summary>
    private void ShowChecks(IReadOnlyList<FailedCheck> failed)
    {
        foreach (Entity tab in _files)
        {
            string label = LabelOf(tab);
            Texts.SetFiring(tab, [.. failed.Where(check => check.Site.Label == label)
                .Select(check => new SlangProblem(check.Site.Line, 1, Worded(check), SlangSeverity.Error))]);
        }
        _looksVersion = -1;
        ListProblems();
    }

    /// <summary>A failing check as a problem: the undefined-behaviour map's own read as what went wrong, with how often.</summary>
    private static string Worded(FailedCheck check)
    {
        string threads = $"{check.Threads} thread{(check.Threads == 1 ? "" : "s")}";
        if (check.Site.Format is Xanadu.Slang.Spine.SpineLoopHits.Mark or Xanadu.Slang.Spine.SpineAssertHits.Mark or Xanadu.Slang.Spine.SpineBoundsHits.Mark)
            return $"{check.Text} ({check.Threads} times since it started)";
        return check.Site.Format.StartsWith(UndefinedChecks.Mark, StringComparison.Ordinal)
            ? $"{check.Text} (in {threads})"
            : $"check failed in {threads}: {check.Text}";
    }

    /// <summary>Opens the stack's file Slang labels <paramref name="label"/> on <paramref name="line"/> (from 1), with the keys.</summary>
    private void ShowPlace(string label, int line)
    {
        if (_files.Find(file => LabelOf(file) == label) is not { IsNull: false } tab)
            return;
        RecordJump();
        OpenFile(tab);
        Texts.Buffer(Main).Place(line - 1, 0);
        Focus();
    }

    /// <summary>The preview's item: the backdrop, and the effect's under it.</summary>
    private Handle _previewItem;
    internal Handle PreviewItem => _previewItem;

    /// <summary>
    /// The square shows while the stack draws onto the frame. The first compile of what was opened decides; after that
    /// a stack that starts drawing grows it, and one that stops keeps it (greyed by the stale note) until it is opened
    /// again, so typing doesn't make the layout jump.
    /// </summary>
    public bool SquareShown { get; private set; } = true;

    private bool _shapeDecided;

    private void FollowShape()
    {
        StackGraph? shape = _session.GetComponent<LastBuild>().Shape;
        if (shape is not null)
            _plan.Follow(shape);
        RefreshSpirv();
        if (StartSpirv)
        {
            StartSpirv = false;
            ShowSpirv();
        }
        bool draws = shape is null || shape.DrawsFrame;
        if (!_shapeDecided || (draws && !SquareShown))
            ShowSquare(draws);
        _shapeDecided = true;
    }

    /// <summary>The tab the stack's SPIR-V shows in.</summary>
    private const string SpirvLabel = "SPIR-V";

    /// <summary>From <c>--spirv</c>: the SPIR-V tab opens after the first good compile.</summary>
    public static bool StartSpirv { get; set; }

    /// <summary>Whether the focused view is currently showing the generated SPIR-V tab.</summary>
    public bool ShowsSpirv => !ShowsGraph && Texts.IsGenerated(Focused.Shown) && Texts.Label(Focused.Shown) == SpirvLabel;

    /// <summary>Returns to the normal code editor view, leaving the render graph or SPIR-V tab.</summary>
    public void ShowCode()
    {
        ShowsGraph = false;
        if (Texts.IsGenerated(Focused.Shown))
            Focused.ShowMain();
    }

    /// <summary>
    /// Opens the last good compile's SPIR-V, every stage disassembled (<see cref="SpirvText.Stack"/>), in a read-only tab
    /// of the view with the keys; it follows each good compile after while it is open.
    /// </summary>
    public void ShowSpirv()
    {
        if (_compiledStack is not { } stack)
        {
            _session.AddComponent(new CompileStatus("nothing has compiled yet: no SPIR-V to show", UiRole.Warn));
            return;
        }

        ShowsGraph = false;
        Focused.ShowGenerated(SpirvLabel, SpirvText.Stack(stack), open: true);
    }

    /// <summary>Updates inline watched-value inlays on every open editor group whose shown document declares a watched buffer.</summary>
    private void UpdateWatchInlays(IReadOnlyDictionary<string, string> values)
    {
        foreach (EditorGroup group in CodeViews.Of(_session))
        {
            var lines = new Dictionary<int, string>();
            if (values.Count > 0 && group.OnMain)
            {
                foreach (OutlineEntry decl in SlangOutline.Find(Texts.Buffer(group.Shown).Text))
                {
                    if (values.TryGetValue(decl.Name, out string? direct))
                        lines[decl.Line] = direct;
                    else
                    {
                        string prefix = decl.Name + "_";
                        foreach ((string name, string text) in values)
                            if (name.StartsWith(prefix, StringComparison.Ordinal))
                            {
                                lines[decl.Line] = $"{name[prefix.Length..]}: {text}";
                                break;
                            }
                    }
                }
            }
            group.Host.SetWatchInlays(lines);
        }
    }

    /// <summary>Updates right-aligned GPU timing and <c>xanadu.cycles</c> lap notes on every open editor group.</summary>
    private void UpdatePerfNotes(PerfTracker perf)
    {
        double[] laps = perf.LapRates();
        foreach (EditorGroup group in CodeViews.Of(_session))
        {
            var notes = new Dictionary<int, (string Text, Color Colour)>();
            if (group.OnMain)
            {
                string text = Texts.Buffer(group.Shown).Text;
                foreach (OutlineEntry decl in SlangOutline.Find(text))
                {
                    if (perf.Find(decl.Name) is not { } pass)
                        continue;
                    double? delta = perf.DeltaMs(pass.Name);
                    Color colour = delta is { } d && Math.Abs(d) >= 0.002
                        ? (d < 0 ? UiRole.Good : UiRole.Bad)
                        : PerfTracker.HeatColour(pass.SmoothedMs, perf.TotalMs);
                    notes[decl.Line] = (PerfTracker.FormatTiming(pass.SmoothedMs, perf.MeanMHz, delta), colour);
                }

                if (laps.Length > 0)
                {
                    var lines = Texts.Buffer(group.Shown).Lines;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        int at = lines[i].IndexOf("add(laps,", StringComparison.Ordinal);
                        if (at < 0)
                            continue;
                        int start = at + "add(laps,".Length;
                        int comma = lines[i].IndexOf(',', start);
                        if (comma > start && int.TryParse(lines[i].AsSpan(start, comma - start).Trim(), out int slot)
                            && slot >= 0 && slot < laps.Length && laps[slot] > 0)
                            notes[i] = ($"lap {slot}: {laps[slot] / 1000.0:0.0}k cyc", UiRole.Warn);
                    }
                }
            }
            group.Host.SetPerfNotes(notes);
        }
    }

    private void RefreshSpirv()
    {
        if (_compiledStack is not { } stack || !CodeViews.Of(_session).Exists(group => group.HasGenerated(SpirvLabel)))
            return;
        string text = SpirvText.Stack(stack);
        foreach (EditorGroup group in CodeViews.Of(_session))
            group.ShowGenerated(SpirvLabel, text, open: false);
    }

    private void ShowSquare(bool shown)
    {
        SquareShown = shown;
        _slots.Preview.Hidden(!shown);
        _expand?.Hide(!shown);
        _camera.Hide(!shown);
        CanvasServer.Current.SetVisible(_previewItem, shown);
    }

    /// <summary>Slang's problems and the editor's warnings together, by line; Slang's first on a shared line.</summary>
    private static List<SlangProblem> WithLint(List<SlangProblem> problems, IEnumerable<SlangProblem> lint)
    {
        var all = new List<SlangProblem>(problems);
        foreach (SlangProblem warning in lint)
        {
            if (!problems.Exists(problem => problem.Line == warning.Line))
                all.Add(warning);
        }

        all.Sort((a, b) => a.Line.CompareTo(b.Line));
        return all;
    }

    /// <summary>The last compile's colour conversions, each on the text it is in, at its own line.</summary>
    internal void SpreadConversions(List<Placed> places, string source, IReadOnlyList<ColourConversion> conversions)
    {
        foreach (Entity file in _files)
            file.GetComponent<TextProblems>().Conversions = [];
        string[] lines = source.Split('\n');
        foreach (ColourConversion conversion in conversions)
        {
            if (conversion.Line >= lines.Length || Unjoin(places, conversion.Line + 1) is not ({ IsNull: false } tab, int own))
                continue;
            string line = lines[conversion.Line];
            string covered = line[Math.Min(conversion.Column, line.Length)..Math.Min(line.Length, conversion.Column + conversion.Length)];
            tab.GetComponent<TextProblems>().Conversions.Add((conversion with { Line = own - 1 }, covered));
        }
    }

    /// <summary>
    /// The last compile's problems, each on the text whose label it carries (a file's own
    /// lines), with the warnings read over the whole; the ones on none of them are global.
    /// </summary>
    internal void SpreadProblems(List<Placed> places, string source, string? error, List<SlangProblem> lint,
        IReadOnlyList<XSlang.XsError> warned)
    {
        List<Entity> files = _files;
        foreach (Entity file in files)
            Texts.SetCompiled(file, []);
        _looksVersion = -1;
        string[] lines = source.Split('\n');
        // Slang's wording of each problem a text took, before a missing ; is moved and reworded.
        var placed = new List<string>();
        foreach (Placed place in places)
        {
            if (!files.Contains(place.Text))
                continue;
            string[] own = lines[Math.Min(place.Start, lines.Length)..Math.Min(lines.Length, place.Start + place.Count)];
            List<SlangProblem> slang = error is null ? [] : [.. SlangProblems.Parse(error, LabelOf(place.Text), own).Where(problem => problem.Line > 0)];
            IEnumerable<SlangProblem> warnings = lint
                .Select(warning => (Place: Unjoin(places, warning.Line), Warning: warning))
                .Where(found => found.Place?.Text == place.Text)
                .Select(found => found.Warning with { Line = found.Place!.Value.Line })
                .Concat(warned.Where(warning => warning.Label == LabelOf(place.Text))
                    .Select(warning => new SlangProblem(warning.Line, 1, warning.Problem, SlangSeverity.Warning)));
            Texts.SetCompiled(place.Text, WithLint(slang, warnings));
            if (error is not null)
                placed.AddRange(SlangProblems.Parse(error, LabelOf(place.Text)).Where(problem => problem.Line > 0).Select(problem => problem.Message));
        }

        // A problem in a Spine module the stack uses but doesn't hold is on that module, opened read-only.
        List<(SlangProblem Problem, Entity Text)> elsewhere = error is null ? [] : Elsewhere(error, places, placed);
        // Parsed under no label, every problem is at line 0: the ones no text took are the global ones.
        _global = [.. elsewhere.Select(found => found.Problem), .. error is null ? [] : SlangProblems.Parse(error, "").Where(problem => !placed.Contains(problem.Message))];
        _globalAt = [.. elsewhere.Select(found => found.Text), .. _global.Skip(elsewhere.Count).Select(_ => default(Entity))];
    }

    private List<(SlangProblem Problem, Entity Text)> Elsewhere(string error, List<Placed> places, List<string> placed)
    {
        var found = new List<(SlangProblem Problem, Entity Text)>();
        var held = new HashSet<string>(places.Where(place => _files.Contains(place.Text)).Select(place => LabelOf(place.Text)));
        foreach (string label in SlangProblems.Labels(error))
        {
            string path = System.IO.Path.Combine(SpineSources.Root, label);
            if (held.Contains(label) || !SpineSources.Holds(path) || Texts.Module(_session, path) is not { IsNull: false } module)
                continue;
            foreach (SlangProblem problem in SlangProblems.Parse(error, label).Where(problem => problem.Line > 0))
            {
                found.Add((problem with { Message = $"{label} · {problem.Message}" }, module));
                placed.Add(problem.Message);
            }
        }
        return found;
    }
}
