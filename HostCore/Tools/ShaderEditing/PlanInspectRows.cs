using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// INSPECT's rows for the pass or resource picked in the plan (<c>ide.inspect</c>): a resource's kind, size and life and
/// the passes that write and read it; a pass's kind and runs, its timing and pipeline stats, and what it writes and reads.
/// Every pass or resource named is a row that picks it.
/// </summary>
internal static class PlanInspectRows
{
    public static void Add(IdeRowsBuilder b, StackPlan plan, Entity picked, IReadOnlyList<Entity> things, PerfTracker? perf)
    {
        string name = picked.GetComponent<Name>().Value;
        if (plan.ResourceOf(picked) is { } resource)
        {
            int top = b.Add($"RESOURCE   {name}", -1, "plan");
            b.Add(PlanRows.Words(resource), top, "words");
            Things(b, top, "WRITTEN BY", StackPlan.Users(picked, GraphAccess.Write), things);
            Things(b, top, "READ BY", StackPlan.Users(picked, GraphAccess.Read), things);
        }
        else if (plan.PassOf(picked) is { } pass)
        {
            int top = b.Add($"PASS   {name}", -1, "plan");
            b.Add(PlanRows.Words(pass, plan.Runs(picked)), top, "words");
            int timing = b.Add("PERF", top, "perf");
            PerfTracker.PassPerf? p = perf?.Find(name);
            string line = "not timed yet";
            if (p is not null)
            {
                string time = PerfTracker.FormatTiming(p.SmoothedMs, perf!.MeanMHz, perf.DeltaMs(name));
                string inv = PerfTracker.FormatInvocations(p.Fragments, p.Threads);
                line = inv.Length > 0 ? $"{time}, {inv}" : time;
            }
            b.Add(line, timing, "line");
            foreach (DeviceLayer.PipelineStageStat stage in perf?.StatsFor(name) ?? [])
            {
                int under = b.Add(stage.Stage, timing, stage.Stage);
                foreach (string metric in PerfTracker.MetricsOf(stage))
                    b.Add(metric, under, metric[..metric.LastIndexOf(' ')], flags: IdeFileRow.Dimmed);
            }
            Things(b, top, "WRITES", StackPlan.Used(picked, GraphAccess.Write), things);
            Things(b, top, "READS", StackPlan.Used(picked, GraphAccess.Read), things);
        }
    }

    /// <summary>The pass or resource's head words and its number + 1 among <paramref name="things"/> (0: not one of them).</summary>
    public static uint NumberOf(Entity picked, IReadOnlyList<Entity> things)
    {
        for (int i = 0; i < things.Count; i++)
            if (things[i] == picked)
                return (uint)i + 1;
        return 0;
    }

    private static void Things(IdeRowsBuilder b, int top, string heading, IEnumerable<Entity> listed, IReadOnlyList<Entity> things)
    {
        int at = -1, count = 0;
        foreach (Entity thing in listed)
        {
            if (at < 0)
                at = b.Add(heading, top, heading);
            string name = thing.GetComponent<Name>().Value;
            b.Add(name, at, $"{count++}:{name}", new IdeRowAct(IdeRowAct.Plan, NumberOf(thing, things), 0, 0));
        }
        if (at < 0)
            b.Add(heading + ": nothing", top, heading, flags: IdeFileRow.Dimmed);
    }
}
