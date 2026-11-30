using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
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
    private string _shownPerf = "";

    public PlanInspector(UiNode slot)
    {
        _view = slot.Column().MaxHeight(MostHeight).Clip().Cross(StackCrossAlignment.Stretch).Main(StackMainAlignment.Start)
            .With(new ScrollOffset()).Backing();
        _column = _view.Column().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        _view.Hidden();
    }

    public void Show(StackPlan plan, PerfTracker? perf = null)
    {
        Entity picked = plan.Picked;
        string perfKey = !picked.IsNull && picked.Tags.Has<PlanPass>() && perf is not null
            ? PerfKey(picked.GetComponent<Name>().Value, perf)
            : "";
        if (plan.Version == _shown && perfKey == _shownPerf)
            return;
        _shown = plan.Version;
        _shownPerf = perfKey;
        UiLayout.DeleteChildren(_column.Entity);
        _view.Hidden(picked.IsNull);
        if (picked.IsNull)
            return;

        _view.Entity.GetComponent<ScrollOffset>().Value = 0;

        PlanRows.Heading(_column, "INSPECTOR");
        UiNode header = _column.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
        header.Text(picked.GetComponent<Name>().Value, UiType.Label).AccentText().Grow();
        if (StackPlan.IsWatchable(picked))
        {
            bool watched = picked.Tags.Has<Watched>();
            header.Button(watched ? "WATCHING" : "WATCH", UiType.Small).Height(PlanRows.RowHeight)
                .Chosen(watched).Tooltip(watched ? "Stop watching this resource" : "Watch its live GPU data in the DATA dock")
                .With(UiCommand.Of(PlanCommand.Watch)).With(new Subject(picked));
        }
        if (plan.ResourceOf(picked) is { } resource)
        {
            _column.Text(PlanRows.Words(resource), UiType.Small).WrapText();
            Things(_column, "WRITTEN BY", picked.GetIncomingLinks<Writes>().Entities);
            Things(_column, "READ BY", picked.GetIncomingLinks<Reads>().Entities);
        }
        else if (plan.PassOf(picked) is { } pass)
        {
            header.Button("RUN TO", UiType.Small).Height(PlanRows.RowHeight)
                .Tooltip("Run the paused frame up to and including this pass, then hold: every resource as it stood there. Again for its next run in the frame")
                .With(UiCommand.Of(PlanCommand.RunTo)).With(new Subject(picked));
            _column.Text(PlanRows.Words(pass, plan.Runs(picked)), UiType.Small).WrapText();
            if (perf is not null)
                ShowPassPerf(_column, pass.Name, perf);
            Things(_column, "WRITES", StackPlan.Targets(picked.GetRelations<Writes>()));
            Things(_column, "READS", StackPlan.Targets(picked.GetRelations<Reads>()));
        }
    }

    private static string PerfKey(string passName, PerfTracker perf)
    {
        PerfTracker.PassPerf? p = perf.Find(passName);
        int stats = perf.StatsFor(passName).Count;
        return p is null ? $"s:{stats}" : $"{p.SmoothedMs:0.00}:{p.Fragments}:{p.Threads}:{perf.Pinned}:{stats}";
    }

    private static void ShowPassPerf(UiNode column, string passName, PerfTracker perf)
    {
        PerfTracker.PassPerf? p = perf.Find(passName);
        var stats = perf.StatsFor(passName);
        if (p is null && stats.Count == 0)
            return;
        PlanRows.Heading(column, "PERF");
        if (p is not null)
        {
            string line = PerfTracker.FormatTiming(p.SmoothedMs, perf.MeanMHz, perf.DeltaMs(passName));
            string inv = PerfTracker.FormatInvocations(p.Fragments, p.Threads);
            column.Text(inv.Length > 0 ? $"{line} · {inv}" : line, UiType.Small).WrapText();
        }
        if (stats.Count > 0)
            column.Text(PerfTracker.FormatStats(stats), UiType.Small).DimText().WrapText();
    }

    private static void Things(UiNode column, string heading, IEnumerable<Entity> things)
    {
        Entity[] listed = [.. things];
        PlanRows.Heading(column, listed.Length == 0 ? heading + ": nothing" : heading);
        foreach (Entity thing in listed)
            PlanRows.Row(column, thing, thing.GetComponent<Name>().Value, "Inspect it");
    }
}
