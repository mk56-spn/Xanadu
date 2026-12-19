using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Commands on the OUTPUT footer dock.</summary>
internal enum OutputDockCommand { PickLine }

/// <summary>
/// The footer OUTPUT dock: the last frame's failing GPU checks of the open stack, then its prints in the order the GPU
/// made them (<see cref="DebugNodes"/>), each naming its file and line and opening it there when pressed. Paused, the
/// frame holds still. Failing checks also go to the code as problems on their lines, open or not.
/// </summary>
internal sealed class OutputDock : IDisposable
{
    /// <summary>How often the list is read again: prints change every frame, eyes don't.</summary>
    private const float Refresh = 0.25f;

    /// <summary>The Spine world's fault last said on the bar.</summary>
    private string? _fault;

    /// <summary>Each assert site's failures as last read: one that rises pauses the run there.</summary>
    private uint[] _asserted = [];

    /// <summary>One shown line: the button naming its file and line, and its words.</summary>
    private readonly record struct Line(UiNode Row, UiNode Place, UiNode Words);

    private readonly UiNode _root, _summary;
    private UiNode _checkRows, _printRows;
    private readonly List<Line> _checkLines = [], _printLines = [];
    private readonly IDisposable _presses;
    private List<(DebugSite Site, string Text)> _shown = [];
    private string _checks = "";
    private int? _picked;
    private double _next;
    private string _signature = "";

    public OutputDock(EntityStore entities, UiNode footerSlot)
    {
        _root = footerSlot.Column().Grow().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode header = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
        _summary = header.Text("", UiType.Small).DimText().Grow();
        _root.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
        _root.Add(new Scroll(grow: 1, stretch: true)
        {
            new Column(gap: 2, stretch: true, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p => _checkRows = p.Column().Gap(2).Cross(StackCrossAlignment.Stretch)),
                new Custom(p => _printRows = p.Column().Gap(2).Cross(StackCrossAlignment.Stretch)),
            },
        });
        _presses = UiCommandEvents.OnPressed<OutputDockCommand>(entities, (_, press, _) => _picked = press.Arg);
    }

    /// <summary>
    /// The GPU's breakpoint: an assert that failed again since the last read pauses the run and opens its line, and the
    /// bar says which entity it failed for first. The readback trails the GPU by a frame or two.
    /// </summary>
    private void Break(Entity session, EffectPreview fx)
    {
        List<(XSlang.Compiler.SpineSite Site, uint Threads, uint? Entity)> hits = fx.Spine.AssertHits();
        IReadOnlyList<XSlang.Compiler.SpineSite> sites = fx.Spine.Plan?.AssertSites ?? [];
        if (_asserted.Length != sites.Count)
            _asserted = new uint[sites.Count];
        foreach ((XSlang.Compiler.SpineSite site, uint threads, uint? entity) in hits)
        {
            int at = IndexOf(sites, site);
            if (at < 0 || threads <= _asserted[at])
                continue;
            _asserted[at] = threads;
            if (fx.Run.Paused)
                continue;
            fx.Run.Pause();
            session.EmitSignal(new GoToPlace(site.Label, site.Line));
            string who = entity is { } id ? $" (first for entity {id})" : "";
            session.AddComponent(new CompileStatus($"paused: assert failed on line {site.Line}{who}. Play to go on.", UiRole.Bad));
        }
        for (int i = 0; i < _asserted.Length; i++)
        {
            if (!hits.Any(hit => ReferenceEquals(hit.Site, sites[i])))
                _asserted[i] = 0;
        }
    }

    private static int IndexOf(IReadOnlyList<XSlang.Compiler.SpineSite> sites, XSlang.Compiler.SpineSite site)
    {
        for (int i = 0; i < sites.Count; i++)
        {
            if (ReferenceEquals(sites[i], site))
                return i;
        }
        return -1;
    }

    public void Update(Entity session, bool open, float time)
    {
        if (_picked is { } picked)
        {
            _picked = null;
            if (picked >= 0 && picked < _shown.Count)
                session.EmitSignal(new GoToPlace(_shown[picked].Site.Label, _shown[picked].Site.Line));
        }
        if (session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } running)
            Break(session, running);
        if (time < _next)
            return;
        _next = time + Refresh;

        LastBuild build = session.GetComponent<LastBuild>();
        IReadOnlyList<DebugSite> sites = build.Sites;
        CanvasMaterial? material = session.GetComponent<ShaderPreview>().View.Material;
        List<FailedCheck> failed = material?.Reports.TryGet(DebugNodes.Checks, out ReadOnlySpan<byte> checks) == true
            ? DebugNodes.ReadChecks(checks, sites)
            : [];
        if (session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } spine)
        {
            if (spine.Spine.Fault is { } fault && fault != _fault)
                session.AddComponent(new CompileStatus("stopped: " + fault + " RESET runs it again.", UiRole.Bad));
            _fault = spine.Spine.Fault;
            failed.AddRange(spine.Spine.LoopHits().Select(hit => new FailedCheck(
                new DebugSite(hit.Site.Label, hit.Site.Line, SpineLoopHits.Mark, 0, Check: true), (int)hit.Threads,
                $"this loop ran {SpineLoopHits.Budget} times in one thread without ending, so it was stopped")));
            failed.AddRange(spine.Spine.AssertHits().Select(hit => new FailedCheck(
                new DebugSite(hit.Site.Label, hit.Site.Line, SpineAssertHits.Mark, 0, Check: true), (int)hit.Threads,
                hit.Entity is { } id ? $"assert failed, first for entity {id}" : "assert failed")));
            failed.AddRange(spine.Spine.BoundsHits().Select(hit => new FailedCheck(
                new DebugSite(hit.Site.Label, hit.Site.Line, SpineBoundsHits.Mark, 0, Check: true), (int)hit.Times,
                $"index {(int)hit.Index} is out of range, so the last row was used instead")));
        }
        string checksSaid = string.Join('\n', failed.Select(check => $"{check.Site.Line}:{check.Threads}:{check.Text}"));
        if (checksSaid != _checks)
        {
            _checks = checksSaid;
            session.EmitSignal(new ChecksFailing(failed));
        }
        if (!open)
            return;

        string said;
        List<(DebugSite Site, string Text)> lines = [.. failed.Select(check => (check.Site, $"✕ {check.Text}  ({check.Threads} thread{(check.Threads == 1 ? "" : "s")})"))];
        if (sites.Count == 0)
            said = "No prints: import debug; then print(\"…{}\", value) or check(cond, \"…\") in a pass or shade.";
        else if (material?.Reports.TryGet(DebugNodes.Ring, out ReadOnlySpan<byte> bytes) != true)
            said = build.Stack?.Build is null
                ? "print reports from a stack with a graph(); this one only shades."
                : "waiting for the GPU…";
        else
        {
            List<(DebugSite Site, string Text)> printed = [.. DebugNodes.Read(bytes, sites, out int total).Where(print => !print.Site.Format.StartsWith(PixelInspect.Mark, StringComparison.Ordinal))];
            said = total > printed.Count
                ? $"{total} prints last frame, the first {printed.Count} shown"
                : $"{total} print{(total == 1 ? "" : "s")} last frame";
            if (failed.Count > 0)
                said = $"{failed.Count} check{(failed.Count == 1 ? "" : "s")} failing · {said}";
            lines.AddRange(printed);
        }

        _summary.SetText(said);
        string signature = said + "\n" + string.Join('\n', lines.Select(line => line.Text));
        if (signature == _signature)
            return;
        _signature = signature;
        _shown = lines;
        Show();
    }

    /// <summary>
    /// Puts <see cref="_shown"/> on the rows, the failing checks in theirs (in the bad colour) and the prints in
    /// theirs, made only when more are needed and hidden when fewer are: rows made again each refresh would flicker.
    /// </summary>
    private void Show()
    {
        int checks = _shown.Count(line => line.Site.Check);
        for (int k = 0; k < _shown.Count; k++)
        {
            bool check = k < checks;
            (List<Line> pool, int at) = check ? (_checkLines, k) : (_printLines, k - checks);
            if (at == pool.Count)
                pool.Add(Made(check ? _checkRows : _printRows, check));
            (DebugSite site, string text) = _shown[k];
            Line line = pool[at];
            line.Row.Hidden(false);
            line.Place.SetText($"{site.Label[(site.Label.LastIndexOf('/') + 1)..]}:{site.Line}").With(UiCommand.Of(OutputDockCommand.PickLine, k));
            line.Words.SetText(text);
        }
        for (int at = checks; at < _checkLines.Count; at++)
            _checkLines[at].Row.Hidden(true);
        for (int at = _shown.Count - checks; at < _printLines.Count; at++)
            _printLines[at].Row.Hidden(true);
    }

    private static Line Made(UiNode list, bool check)
    {
        UiNode row = list.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
        // Sized for a long name: a text box is measured from what it holds when made.
        UiNode place = row.Button("shade_and_more.slang:0000", UiType.Small).Height(PlanRows.RowHeight).Quiet().Align(TextAlign.Left)
            .Tooltip("Open its line");
        UiNode words = row.Text("", UiType.Small).Grow();
        if (check)
            words.BadText();
        return new Line(row, place, words);
    }

    public void Dispose() => _presses.Dispose();
}
