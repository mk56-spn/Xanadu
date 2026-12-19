using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the OUTPUT panel of the IDE's world (<c>ide.output</c>) shows, sent over <see cref="IdeLinesLink"/>: the last frame's failing GPU checks of the open stack, then its prints in the order the GPU
/// made them (<see cref="DebugNodes"/>), each naming its file and line and opening there when clicked. Paused, the
/// frame holds still. Failing checks also go to the code as problems on their lines, open or not.
/// </summary>
internal sealed class OutputDock(IdeLinesLink link)
{
    /// <summary>How often the list is read again: prints change every frame, eyes don't.</summary>
    private const float Refresh = 0.25f;

    /// <summary>The Spine world's fault last shown on the bar.</summary>
    private string? _fault;

    /// <summary>Each assert site's failures as last read: one that rises pauses the run there.</summary>
    private uint[] _asserted = [];

    /// <summary>Where each line shown so far is in the code, by the key its click asks with: a click comes back some frames later.</summary>
    private readonly Dictionary<uint, DebugSite> _places = [];
    private string _checks = "";
    private double _next;

    /// <summary>
    /// The GPU's breakpoint: an assert that failed again since the last read pauses the run and opens its line, and the
    /// bar shows which entity it failed for first. The readback trails the GPU by a frame or two.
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

    /// <summary>Carries out an ask of the panel's: a line's place opened in the code; false for any other.</summary>
    public bool Request(IdeRequest request, Entity session)
    {
        if (request.Verb != IdeRequest.Output)
            return false;
        if (_places.TryGetValue(request.Key, out DebugSite? site))
            session.EmitSignal(new GoToPlace(site.Label, site.Line));
        return true;
    }

    public void Update(Entity session, float time)
    {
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
        string checksText = string.Join('\n', failed.Select(check => $"{check.Site.Line}:{check.Threads}:{check.Text}"));
        if (checksText != _checks)
        {
            _checks = checksText;
            session.EmitSignal(new ChecksFailing(failed));
        }
        if (!link.Shows)
            return;

        string summary;
        List<(DebugSite Site, string Text)> lines = [.. failed.Select(check => (check.Site, $"{check.Text}  ({check.Threads} thread{(check.Threads == 1 ? "" : "s")})"))];
        if (sites.Count == 0)
            summary = "No prints: import debug; then print(\"…{}\", value) or check(cond, \"…\") in a pass or shade.";
        else if (material?.Reports.TryGet(DebugNodes.Ring, out ReadOnlySpan<byte> bytes) != true)
            summary = build.Stack?.Build is null
                ? "print reports from a stack with a graph(); this one only shades."
                : "waiting for the GPU…";
        else
        {
            List<(DebugSite Site, string Text)> printed = [.. DebugNodes.Read(bytes, sites, out int total).Where(print => !print.Site.Format.StartsWith(PixelInspect.Mark, StringComparison.Ordinal))];
            summary = total > printed.Count
                ? $"{total} prints last frame, the first {printed.Count} shown"
                : $"{total} print{(total == 1 ? "" : "s")} last frame";
            if (failed.Count > 0)
                summary = $"{failed.Count} check{(failed.Count == 1 ? "" : "s")} failing · {summary}";
            lines.AddRange(printed);
        }

        uint bad = IdeRowsBuilder.Colour(UiPaint.Slot.Bad);
        link.Show(summary, [.. lines.Select(line => IdeLine.Of($"{line.Site.Label[(line.Site.Label.LastIndexOf('/') + 1)..]}:{line.Site.Line}", line.Text,
            KeyOf(line.Site), IdeLine.Clicks, line.Site.Check ? bad : 0))]);
    }

    private uint KeyOf(DebugSite site)
    {
        uint key = IdeRowsBuilder.KeyOf($"{site.Label}:{site.Line}");
        _places[key] = site;
        return key;
    }
}
