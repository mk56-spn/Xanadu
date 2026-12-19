using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The INSPECTOR: what the selected pass or resource of the plan is. A resource shows its kind, size and life, the
/// passes that write it and the ones that read it; a pass shows what it is and runs, and what it writes and reads.
/// Every pass or resource named is a row that selects it. Hidden while nothing is selected; no taller than
/// <see cref="MostHeight"/>, scrolling past it, so a long list never pushes the panels under it away.
/// </summary>
internal sealed class PlanInspector
{
    private const float MostHeight = 320;

    private readonly UiNode _view, _column;
    private int _shown = -1;
    private Entity _shownPick;
    private string _shownPerf = "";
    private UiNode _perfLine, _perfStats;

    public PlanInspector(UiNode slot)
    {
        _view = slot.Column().MaxHeight(MostHeight).Clip().Cross(StackCrossAlignment.Stretch).Main(StackMainAlignment.Start)
            .With(new ScrollOffset()).Fill(UiRole.Surface);
        _column = _view.Column().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        _view.Hidden();
    }

    public void Show(StackPlan plan, PerfTracker? perf = null)
    {
        Entity picked = plan.Picked;
        string perfKey = !picked.IsNull && picked.Tags.Has<PlanPass>() && perf is not null
            ? PerfKey(picked.GetComponent<Name>().Value, perf)
            : "";
        if (plan.Version == _shown && picked == _shownPick)
        {
            // Only the numbers moved: rewrite the perf lines in place, never rebuild (a rebuilt subtree flickers).
            if (perfKey != _shownPerf && perf is not null && !picked.IsNull)
                ShowPassPerf(picked.GetComponent<Name>().Value, perf);
            _shownPerf = perfKey;
            return;
        }
        _shown = plan.Version;
        _shownPick = picked;
        _shownPerf = perfKey;
        _perfLine = _perfStats = default;
        UiLayout.DeleteChildren(_column.Entity);
        _view.Hidden(picked.IsNull);
        if (picked.IsNull)
            return;

        _view.Entity.GetComponent<ScrollOffset>().Value = 0;

        PlanRows.Heading(_column, "INSPECTOR");
        UiNode header = _column.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
        header.Text(picked.GetComponent<Name>().Value, UiType.Label).AccentText().Grow();
        if (plan.CanWatch(picked))
        {
            bool watched = picked.Tags.Has<Watched>();
            header.Button(watched ? "WATCHING" : "WATCH", UiType.Small).Height(PlanRows.RowHeight)
                .QuietChosen(watched).Border(UiRole.EdgeSubtle, 1).Tooltip(watched ? "Stop watching this resource" : "Watch its live GPU data in the DATA dock")
                .With(UiCommand.Of(PlanCommand.Watch)).With(new Subject(picked));
        }
        if (plan.ResourceOf(picked) is { } resource)
        {
            _column.Text(PlanRows.Words(resource), UiType.Small).WrapText();
            Things(_column, "WRITTEN BY", StackPlan.Users(picked, GraphAccess.Write));
            Things(_column, "READ BY", StackPlan.Users(picked, GraphAccess.Read));
        }
        else if (plan.PassOf(picked) is { } pass)
        {
            header.Button("RUN TO", UiType.Small).Height(PlanRows.RowHeight)
                .Tooltip("Run the paused frame up to and including this pass, then hold: every resource as it stood there. Again for its next run in the frame")
                .With(UiCommand.Of(PlanCommand.RunTo)).With(new Subject(picked));
            _column.Text(PlanRows.Words(pass, plan.Runs(picked)), UiType.Small).WrapText();
            PlanRows.Heading(_column, "PERF");
            _perfLine = _column.Text("not timed yet", UiType.Small).WrapText();
            _perfStats = _column.Text("…", UiType.Small).DimText().WrapText();
            ShowPassPerf(pass.Name, perf);
            Things(_column, "WRITES", StackPlan.Used(picked, GraphAccess.Write));
            Things(_column, "READS", StackPlan.Used(picked, GraphAccess.Read));
        }
    }

    private static string PerfKey(string passName, PerfTracker perf)
    {
        PerfTracker.PassPerf? p = perf.Find(passName);
        int stats = perf.StatsFor(passName).Count;
        return p is null ? $"s:{stats}" : $"{p.SmoothedMs:0.00}:{p.Fragments}:{p.Threads}:{perf.Pinned}:{stats}";
    }

    /// <summary>Writes the picked pass's timing and pipeline stats into the PERF lines made with it.</summary>
    private void ShowPassPerf(string passName, PerfTracker? perf)
    {
        if (_perfLine.Entity.IsNull)
            return;
        PerfTracker.PassPerf? p = perf?.Find(passName);
        var stats = perf?.StatsFor(passName);
        string line = "not timed yet";
        if (p is not null)
        {
            string timing = PerfTracker.FormatTiming(p.SmoothedMs, perf!.MeanMHz, perf.DeltaMs(passName));
            string inv = PerfTracker.FormatInvocations(p.Fragments, p.Threads);
            line = inv.Length > 0 ? $"{timing} · {inv}" : timing;
        }
        _perfLine.SetText(line);
        bool hasStats = stats is { Count: > 0 };
        _perfStats.SetText(hasStats ? PerfTracker.FormatStats(stats!) : "").Hidden(!hasStats);
    }

    private static void Things(UiNode column, string heading, IEnumerable<Entity> things)
    {
        Entity[] listed = [.. things];
        PlanRows.Heading(column, listed.Length == 0 ? heading + ": nothing" : heading);
        foreach (Entity thing in listed)
            PlanRows.Row(column, thing, thing.GetComponent<Name>().Value, "Inspect it");
    }
}
