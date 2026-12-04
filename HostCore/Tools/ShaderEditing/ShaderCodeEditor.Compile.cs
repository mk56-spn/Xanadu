using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The compile off the frame, and its problems and colour conversions spread back over the texts they are on.</summary>
internal sealed partial class ShaderCodeEditor
{
    private readonly DragPreview _drag;

    /// <summary>Compiles the text off the frame, so typing never waits on Slang; a stack is composed there too.</summary>
    private void Compile()
    {
        int version = Version;
        (string joined, List<Placed> places) = Joined();
        string? stack = _stack;
        List<StackFile> files = Files, sited = SitedFiles();

        if (!_everCompiled)
            (_status, _statusColour) = ("compiling…", UiRole.TextMuted);
        IEditorPreview view = _view;
        // The warnings are read beside the compile, off the frame too; the type names and costs are never changed after start.
        HashSet<string> typeNames = _typeNames;
        Dictionary<string, float> shapeCosts = _shapeCosts;
        Task<List<SlangProblem>> lint = Task.Run(() => SlangLint.Check(joined, typeNames, shapeCosts));
        _compiling = Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            SlangShaders.ResetSlangTime();
            string source = joined;
            try
            {
                // Composing checks the stack's shape (each entry once, the files named plainly), worded as Slang's errors are.
                if (stack is not null)
                    source = ShaderStack.Compose(stack, files);
                // The open file's shapes marked, so the GPU reports where it put them; what the marks break (or a
                // problem of the code's own, worded at its real columns) compiles unmarked.
                string marked = stack is null ? sited[0].Text : ShaderStack.Compose(stack, sited);
                PreviewBuild? build;
                try { build = (PreviewBuild?)view.Compile(marked); }
                catch (Exception) when (marked != source) { build = (PreviewBuild?)view.Compile(source); }
                return new Compiled(version, source, places, build, null, clock.ElapsedMilliseconds, SlangShaders.SlangMilliseconds, lint.Result);
            }
            catch (Exception exception)
            {
                return new Compiled(version, source, places, null, exception.Message, clock.ElapsedMilliseconds, SlangShaders.SlangMilliseconds, lint.Result);
            }
        });
    }

    private int _watchedVersion, _fixtureVersion;

    /// <summary>The fixtures the stack runs from (<see cref="StackFixtures"/>).</summary>
    public StackFixtures Fixtures { get; } = new();

    /// <summary>The last good compile's shader (with its reflected <see cref="CompiledShader.BufferLayouts"/>).</summary>
    public CompiledShader? CompiledStack => _compiledStack;

    /// <summary>The last good compile's <c>print</c> calls, numbered as its ring reports them (<see cref="DebugNodes"/>).</summary>
    public IReadOnlyList<DebugSite> DebugSites { get; private set; } = [];

    /// <summary>
    /// Shows the GPU checks failing now as problems on their lines (<see cref="Tab.Firing"/>), beside the compile's;
    /// an empty list clears them.
    /// </summary>
    public void ShowChecks(IReadOnlyList<FailedCheck> failed)
    {
        foreach (Tab tab in _files.Where(file => file.File is not null))
        {
            string label = LabelOf(tab);
            tab.Firing = [.. failed.Where(check => check.Site.Label == label)
                .Select(check => new SlangProblem(check.Site.Line, 1, $"check failed in {check.Threads} thread{(check.Threads == 1 ? "" : "s")}: {check.Text}", SlangSeverity.Error))];
        }
        _looksVersion = -1;
        ListProblems();
    }

    /// <summary>Opens the stack's file Slang labels <paramref name="label"/> on <paramref name="line"/> (from 1), with the keys.</summary>
    public void ShowPlace(string label, int line)
    {
        if (_files.Find(file => file.File is not null && LabelOf(file) == label) is not { } tab)
            return;
        RecordJump();
        OpenFile(tab);
        Main.Buffer.Place(line - 1, 0);
        Focus();
    }

    /// <summary>The preview's live material, for reading <c>[Reported]</c> buffers and setting watch uniforms.</summary>
    public CanvasMaterial? Material => _view.Material;

    /// <summary>
    /// Once a frame: shows a finished compile and starts the next, except while a handle is held,
    /// when the preview runs the drag's own compile and only its values change (<see cref="DragPreview"/>).
    /// </summary>
    private void CompileOrHold(int version)
    {
        Finish();
        if (Plan.WatchVersion != _watchedVersion)
        {
            _watchedVersion = Plan.WatchVersion;
            _view.UseWatches(Plan.WatchedBuffers, Plan.WatchedImage);
            (_compiledVersion, _sinceEdit) = (-1, Settle);
        }
        if (Fixtures.Version != _fixtureVersion)
        {
            _fixtureVersion = Fixtures.Version;
            _view.UseFixture(Fixtures.Asked);
            (_compiledVersion, _sinceEdit) = (-1, Settle);
        }
        if (_drag.TakeReleased())
            (_compiledVersion, _sinceEdit) = (-1, Settle);
        if (_drag.Holds)
            _drag.Show();
        else if (_compiling is null && _compiledVersion != version)
        {
            if (_sinceEdit >= Settle)
                Compile();
        }
        else if (_compiling is null && _everCompiled)
            _drag.Warm(version);

        // A spinner over the preview until the text now loaded has had its first compile, good or bad.
        _loading &= _compiledVersion != version;
        _slots.Preview.Busy(_loading);
    }

    /// <summary>Set while a stack just opened is still compiling.</summary>
    private bool _loading = true;

    private void Finish()
    {
        if (_compiling is not { IsCompleted: true } done)
            return;

        _compiling = null;
        Compiled compiled = done.Result;
        _compiledVersion = compiled.Version;
        string? error = compiled.Error;
        SpreadConversions(compiled.Places, compiled.Source, SlangShaders.ColourConversionsOf(compiled.Source));
        string said = "";
        if (error is null)
        {
            try
            {
                said = _view.Show(compiled.Build!);
                _drag.Replaced();
                _compiledStack = compiled.Build!.Stack;
                DebugSites = DebugNodes.Sites(compiled.Build!.Result as string ?? compiled.Source);
                Fixtures.Compiled(compiled.Build!.Fixtures ?? [], compiled.Build!.Fixture);
                FollowShape();
            }
            catch (Exception exception)
            {
                error = $"{_view.Label}(1): error: the GPU refused it: {exception.Message}";
            }
        }

        SpreadProblems(compiled.Places, compiled.Source, error, compiled.Lint);
        ListProblems();
        if (error is not null)
        {
            int count = _shownProblems.Count(problem => problem.Severity == SlangSeverity.Error);
            (_status, _statusColour) = ($"{count} problem{(count == 1 ? "" : "s")}", UiRole.Bad);
            return;
        }

        _tuning.Use(compiled.Build!.Params);
        _everCompiled = true;
        int warnings = _shownProblems.Count;
        string warned = warnings == 0 ? "" : $" · {warnings} warning{(warnings == 1 ? "" : "s")}";
        long ms = compiled.Ms;
        double slangMs = compiled.SlangMs;
        // Slang's own share apart from ours (wrapping, rewrites, reflection); none at all when the cache had it.
        string split = slangMs > 0 ? $" (ours {Math.Max(0, ms - (long)slangMs)} · slang {(long)slangMs})" : " (cached)";
        // The library from source is the slow path: say why it couldn't be precompiled.
        if (SlangShaders.ModuleProblem is { } unbuilt)
            split += $" · library not precompiled: {unbuilt}";
        (_status, _statusColour) = ($"compiled in {ms} ms{split}{warned}{said}", warnings == 0 ? UiRole.Good : UiRole.Warn);
    }

    /// <summary>The preview's item: the backdrop, and the effect's under it.</summary>
    private Handle _previewItem;

    /// <summary>
    /// The square shows while the stack draws onto the frame. The first compile of what was opened decides; after that
    /// a stack that starts drawing grows it, and one that stops keeps it (greyed by the stale note) until it is opened
    /// again, so typing doesn't make the layout jump.
    /// </summary>
    public bool SquareShown { get; private set; } = true;

    private bool _shapeDecided;

    /// <summary>The last good compile's graph, as the renderer runs it with the values at their defaults; null before one.</summary>
    public StackGraph? Shape { get; private set; }

    private void FollowShape()
    {
        Shape = _compiledStack is { } stack ? StackGraph.Of(stack) : null;
        if (Shape is not null)
            Plan.Follow(Shape);
        RefreshSpirv();
        if (StartSpirv)
        {
            StartSpirv = false;
            ShowSpirv();
        }
        bool draws = Shape is null || Shape.DrawsFrame;
        if (!_shapeDecided || (draws && !SquareShown))
            ShowSquare(draws);
        _shapeDecided = true;
    }

    /// <summary>The tab the stack's SPIR-V shows in.</summary>
    private const string SpirvLabel = "SPIR-V";

    /// <summary>From <c>--spirv</c>: the SPIR-V tab opens after the first good compile.</summary>
    public static bool StartSpirv { get; set; }

    /// <summary>Whether the focused view is currently showing the generated SPIR-V tab.</summary>
    public bool ShowsSpirv => !ShowsGraph && Focused.Shown.Generated && Focused.Shown.Label == SpirvLabel;

    /// <summary>Returns to the normal code editor view, leaving the render graph or SPIR-V tab.</summary>
    public void ShowCode()
    {
        ShowsGraph = false;
        if (Focused.Shown.Generated)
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
            (_status, _statusColour) = ("nothing has compiled yet: no SPIR-V to show", UiRole.Warn);
            return;
        }

        ShowsGraph = false;
        Focused.ShowGenerated(SpirvLabel, SpirvText.Stack(stack), open: true);
    }

    /// <summary>Updates inline watched-value inlays on every open editor group whose shown document declares a watched buffer.</summary>
    public void UpdateWatchInlays(IReadOnlyDictionary<string, string> values)
    {
        foreach (EditorGroup group in _groups.All)
        {
            var lines = new Dictionary<int, string>();
            if (values.Count > 0 && group.OnMain)
            {
                foreach (OutlineEntry decl in SlangOutline.Find(group.Shown.Buffer.Text))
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
    public void UpdatePerfNotes(PerfTracker perf)
    {
        double[] laps = perf.LapRates();
        foreach (EditorGroup group in _groups.All)
        {
            var notes = new Dictionary<int, (string Text, Color Colour)>();
            if (group.OnMain)
            {
                string text = group.Shown.Buffer.Text;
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
                    var lines = group.Shown.Buffer.Lines;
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
        if (_compiledStack is not { } stack || !_groups.All.Any(group => group.HasGenerated(SpirvLabel)))
            return;
        string text = SpirvText.Stack(stack);
        foreach (EditorGroup group in _groups.All)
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
    private void SpreadConversions(List<Placed> places, string source, IReadOnlyList<ColourConversion> conversions)
    {
        foreach (Tab file in _files)
            file.Conversions = [];
        string[] lines = source.Split('\n');
        foreach (ColourConversion conversion in conversions)
        {
            if (conversion.Line >= lines.Length || Unjoin(places, conversion.Line + 1) is not ({ } tab, int own))
                continue;
            string line = lines[conversion.Line];
            string covered = line[Math.Min(conversion.Column, line.Length)..Math.Min(line.Length, conversion.Column + conversion.Length)];
            tab.Conversions.Add((conversion with { Line = own - 1 }, covered));
        }
    }

    /// <summary>
    /// The last compile's problems, each on the text whose label it carries (a file's own
    /// lines), with the warnings read over the whole; the ones on none of them are global.
    /// </summary>
    private void SpreadProblems(List<Placed> places, string source, string? error, List<SlangProblem> lint)
    {
        foreach (Tab file in _files)
            file.Compiled = [];
        _looksVersion = -1;
        string[] lines = source.Split('\n');
        // Slang's wording of each problem a text took, before a missing ; is moved and reworded.
        var placed = new List<string>();
        foreach (Placed place in places)
        {
            if (!_files.Contains(place.Tab))
                continue;
            string[] own = lines[Math.Min(place.Start, lines.Length)..Math.Min(lines.Length, place.Start + place.Count)];
            List<SlangProblem> slang = error is null ? [] : [.. SlangProblems.Parse(error, LabelOf(place.Tab), own).Where(problem => problem.Line > 0)];
            IEnumerable<SlangProblem> warnings = lint
                .Select(warning => (Place: Unjoin(places, warning.Line), Warning: warning))
                .Where(found => found.Place?.Tab == place.Tab)
                .Select(found => found.Warning with { Line = found.Place!.Value.Line });
            place.Tab.Compiled = WithLint(slang, warnings);
            if (error is not null)
                placed.AddRange(SlangProblems.Parse(error, LabelOf(place.Tab)).Where(problem => problem.Line > 0).Select(problem => problem.Message));
        }

        // Parsed under no label, every problem is at line 0: the ones no text took are the global ones.
        _global = error is null ? [] : [.. SlangProblems.Parse(error, "").Where(problem => !placed.Contains(problem.Message))];
    }
}
