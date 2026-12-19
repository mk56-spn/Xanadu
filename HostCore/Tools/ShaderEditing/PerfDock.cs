using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the PERF panel of the IDE's world (<c>ide.perf</c>) shows, sent over <see cref="IdePerfLink"/>: the open stack's
/// passes, each its GPU time, what it ran and its change since the pin, with their last ten seconds as lanes, and the
/// picked pass's driver statistics. Carries out what the panel asks (<see cref="Request"/>), and puts the timings in the code
/// and on the graph whether it shows or not.
/// </summary>
internal sealed class PerfDock(IdePerfLink link)
{
    private const float Refresh = 0.25f;

    /// <summary>Statistics a line: more run past the list's width.</summary>
    private const int StatsALine = 3;

    /// <summary>From <c>--perf-pin</c>: pins timings once enough samples have arrived (for shots).</summary>
    public static bool StartPin { get; set; }

    /// <summary>From <c>--perf-whole</c>: starts with per-pass timing off, timing only the whole stack.</summary>
    public static bool StartWhole { get; set; }

    /// <summary>Enables silent pipeline-stat capture and invocation counting in the Vulkan layers before device creation.</summary>
    public static void EnableNative()
    {
        NativeEnvironment.Default("XANADU_GPU_STATS", "ide");
        NativeEnvironment.Default("XANADU_GPU_COUNTS", "1");
    }

    private double _nextLines, _nextOverlay;

    /// <summary>Carries out an ask of the panel's: a pass picked, PER PASS or PIN turned; false for any other.</summary>
    public bool Request(IdeRequest request, StackPlan plan, PerfTracker perf)
    {
        switch (request.Verb)
        {
            case IdeRequest.PerfPick:
                if (perf.Snapshot().ElementAtOrDefault((int)request.Key - 1) is { } pass && plan.Named(pass.Name) is { IsNull: false } found)
                    plan.Pick(found);
                break;
            case IdeRequest.PerfPasses:
                perf.SetPerPass(!perf.PerPass);
                break;
            case IdeRequest.PerfPin when perf.Pinned:
                perf.Unpin();
                break;
            case IdeRequest.PerfPin:
                perf.Pin();
                break;
            default:
                return false;
        }
        _nextLines = 0;
        return true;
    }

    public void Update(Entity session, PerfTracker perf, float time)
    {
        perf.PollStats();
        if (time >= _nextOverlay)
        {
            _nextOverlay = time + Refresh;
            session.EmitSignal(new PerfNotes(perf));
            session.GetComponent<GraphBoard>().Value.ApplyPerf(perf);
        }
        if (StartWhole)
        {
            StartWhole = false;
            perf.SetPerPass(false);
        }
        if (StartPin && perf.Samples >= 15)
        {
            StartPin = false;
            perf.Pin();
        }
        if (!link.Lines.Shows)
            return;

        List<PerfTracker.PassPerf> passes = perf.Snapshot();
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        string? pickedName = plan.Picked is { IsNull: false } at ? at.GetComponent<Name>().Value : null;
        int picked = pickedName is null ? -1 : passes.FindIndex(p => p.Name == pickedName);
        link.Show(passes, perf.FrameHead, picked);
        link.Lines.Flags = (perf.PerPass ? IdePerfLink.PerPass : 0) | (perf.Pinned ? IdePerfLink.Pinned : 0);
        if (time < _nextLines && time > _nextLines - Refresh)
            return;
        _nextLines = time + Refresh;
        link.Lines.Show(Summary(passes, perf), [.. passes.Select((pass, i) => LineOf(pass, i, i == picked, perf)),
            .. picked < 0 ? [] : StatsOf(passes[picked])]);
    }

    private static string Summary(List<PerfTracker.PassPerf> passes, PerfTracker perf)
    {
        if (passes.Count == 0)
            return GpuTimes.Enabled ? "waiting for stack frames…" : "GPU timing layer inactive: no timings";
        string clock = perf.MeanMHz > 0 ? $" · {perf.MeanMHz:0} MHz" : "";
        string mode = perf.PerPass ? "" : " · per-pass timing off";
        string pin = perf.TotalDeltaMs is { } td ? $" · vs pinned: {(td >= 0 ? "+" : "")}{td:0.000} ms" : "";
        return $"{perf.TotalMs:0.000} ms total{clock}{mode}{pin}";
    }

    private static IdeLine LineOf(PerfTracker.PassPerf pass, int place, bool picked, PerfTracker perf)
    {
        string timing = PerfTracker.FormatTiming(pass.SmoothedMs, 0, perf.DeltaMs(pass.Name));
        string ran = PerfTracker.FormatInvocations(pass.Fragments, pass.Threads);
        return IdeLine.Of(pass.Name, ran.Length > 0 ? $"{timing} · {ran}" : timing, (uint)place + 1,
            IdeLine.Clicks | (picked ? IdeLine.Lit : 0), swatch: IdeRowsBuilder.Packed(IdePerfLink.ColourOf(place)));
    }

    /// <summary>A pass's driver statistics, a few a line under their stage's name.</summary>
    private static IEnumerable<IdeLine> StatsOf(PerfTracker.PassPerf pass) =>
        from stage in pass.Stats
        from line in PerfTracker.MetricsOf(stage).Chunk(StatsALine).Select((metrics, i) => (metrics, i))
        select IdeLine.Of(line.i == 0 ? stage.Stage : "", string.Join(", ", line.metrics));
}
