using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Per-pass GPU timings, a 10 s history in 600 slots of a sixtieth of a second each (by the clock, not by frame: a slot
/// keeps the slowest frame that landed in it, and one no frame reached repeats the slot before), shader invocations, driver pipeline statistics,
/// <c>xanadu.cycles</c> lap rates, and pinned-baseline deltas for the open stack in the shader IDE.
/// </summary>
internal sealed class PerfTracker : IDisposable
{
    public const int HistoryLength = 600;

    /// <summary>Slots a second: the history spans <see cref="HistoryLength"/> of them whatever the frame rate.</summary>
    private const long SlotsPerSecond = 60;

    /// <summary>The one row timed while <see cref="GpuTimes.PerPass"/> is off: the stack's scopes, end to end.</summary>
    public const string WholeStack = "whole stack";

    /// <summary>Live measurements for one pass of the open stack.</summary>
    public sealed class PassPerf
    {
        public required string Name { get; init; }
        public double SmoothedMs { get; set; }
        public double LastMs { get; set; }
        public int Calls { get; set; }
        public ulong Fragments { get; set; }
        public ulong Threads { get; set; }
        public readonly float[] History = new float[HistoryLength];
        public int WriteHead { get; set; }
        public int Samples { get; set; }
        public List<DeviceLayer.PipelineStageStat> Stats { get; } = [];
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, PassPerf> _passes = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly Dictionary<string, List<DeviceLayer.PipelineStageStat>> _allStats = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _pinned = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Ms, int Calls, ulong Frags, ulong Threads)> _frameScratch = new(StringComparer.Ordinal);

    private string _stackPath = "", _shortPath = "", _stackScope = "", _effectScope = "";
    private double _pinnedTotal;
    private int _frameHead;
    private long _slot = -1;
    private int _samples;
    private bool _perPass = true;

    public bool Pinned { get; private set; }
    public double TotalMs { get; private set; }
    public double MeanMHz => GpuTimes.MeanMHz;
    public int FrameHead => _frameHead;
    public int Samples => _samples;
    public string StackPath => _stackPath;

    public PerfTracker() => GpuTimes.FrameSampled += OnFrameSampled;

    /// <summary>Switches tracking to <paramref name="stackPath"/>, resetting per-pass history (and clearing any pin).</summary>
    public void SetStack(string stackPath)
    {
        lock (_lock)
        {
            if (_stackPath == stackPath)
                return;
            _stackPath = stackPath;
            _shortPath = GpuTimes.ShortPath(stackPath);
            _stackScope = GpuTimes.StackScope(stackPath);
            _effectScope = "effect " + _shortPath;
            ResetLocked();
        }
    }

    /// <summary>Times every pass (the default) or only the whole stack, so it runs as it would in the game.</summary>
    public void SetPerPass(bool on)
    {
        lock (_lock)
        {
            if (_perPass == on)
                return;
            _perPass = on;
            GpuTimes.PerPass = on;
            ResetLocked();
        }
    }

    public bool PerPass => _perPass;

    private void ResetLocked()
    {
        _passes.Clear();
        _order.Clear();
        _pinned.Clear();
        Pinned = false;
        _pinnedTotal = 0;
        TotalMs = 0;
        _frameHead = 0;
        _slot = -1;
        _samples = 0;
    }

    /// <summary>Drains newly compiled pipeline statistics from <see cref="DeviceLayer"/>.</summary>
    public void PollStats()
    {
        IReadOnlyList<DeviceLayer.PipelineStageStat> fresh = DeviceLayer.ReadStats();
        if (fresh.Count == 0)
            return;
        lock (_lock)
        {
            foreach (DeviceLayer.PipelineStageStat stat in fresh)
            {
                if (!_allStats.TryGetValue(stat.Pipeline, out List<DeviceLayer.PipelineStageStat>? list))
                    _allStats[stat.Pipeline] = list = [];
                // Replace same stage name when recompiled.
                list.RemoveAll(s => s.Stage == stat.Stage);
                list.Add(stat);
            }
            AttachStatsLocked();
        }
    }

    private void OnFrameSampled(long number, ReadOnlySpan<GpuTimes.GpuRangeSample> ranges)
    {
        lock (_lock)
        {
            if (_stackScope.Length == 0)
                return;
            _frameScratch.Clear();
            int insideDepth = -1;
            bool counted = false;
            for (int i = 0; i < ranges.Length; i++)
            {
                ref readonly GpuTimes.GpuRangeSample r = ref ranges[i];
                if (r.Counted)
                    counted = true;
                if (insideDepth >= 0 && r.Depth <= insideDepth)
                    insideDepth = -1;
                if (insideDepth < 0)
                {
                    if (r.Name != _stackScope && r.Name != _effectScope)
                        continue;
                    insideDepth = r.Depth;
                    // Per pass off, only the stack's own scopes are timed: each outermost one adds to the whole.
                    if (!_perPass)
                    {
                        var whole = _frameScratch.GetValueOrDefault(WholeStack);
                        _frameScratch[WholeStack] = (whole.Ms + r.Ms, whole.Calls + 1, 0, 0);
                    }
                    continue;
                }
                if (!_perPass)
                    continue;
                if (r.Depth == insideDepth + 1)
                {
                    string name = r.Name;
                    if (name.StartsWith("xanadu", StringComparison.Ordinal))
                        continue;
                    if (name.StartsWith("picked ", StringComparison.Ordinal))
                        name = name["picked ".Length..].TrimEnd('…');
                    var prev = _frameScratch.GetValueOrDefault(name);
                    _frameScratch[name] = (prev.Ms + r.Ms, prev.Calls + 1, prev.Frags + r.Fragments, prev.Threads + r.Threads);
                }
            }

            if (_frameScratch.Count == 0)
                return;

            if (!counted)
                Advance();

            double total = 0;
            foreach ((string name, (double ms, int calls, ulong frags, ulong threads)) in _frameScratch)
            {
                if (!_passes.TryGetValue(name, out PassPerf? pass))
                {
                    pass = new PassPerf { Name = name };
                    _passes[name] = pass;
                    _order.Add(name);
                    AttachStatsForLocked(pass);
                }
                if (counted)
                {
                    pass.Fragments = frags;
                    pass.Threads = threads;
                    continue;
                }
                pass.Calls = calls;
                pass.LastMs = ms;
                pass.SmoothedMs = pass.Samples == 0 ? ms : pass.SmoothedMs * 0.85 + ms * 0.15;
                pass.History[_frameHead] = MathF.Max(pass.History[_frameHead], (float)ms);
                pass.WriteHead = _frameHead;
                pass.Samples++;
            }

            if (!counted)
            {
                foreach (PassPerf pass in _passes.Values)
                    total += pass.SmoothedMs;
                TotalMs = total;
                _samples++;
            }
        }
    }

    /// <summary>
    /// Moves the head to the slot of now: each slot passed over repeats the one before it, and the new one starts empty
    /// for this frame's timings.
    /// </summary>
    private void Advance()
    {
        long slot = Stopwatch.GetTimestamp() / (Stopwatch.Frequency / SlotsPerSecond);
        int steps = _slot < 0 ? 1 : (int)Math.Min(slot - _slot, HistoryLength);
        _slot = slot;
        for (int step = 1; step <= steps; step++)
        {
            int previous = _frameHead;
            _frameHead = (_frameHead + 1) % HistoryLength;
            foreach (PassPerf pass in _passes.Values)
                pass.History[_frameHead] = step < steps ? pass.History[previous] : 0;
        }
    }

    /// <summary>Snapshot of tracked passes in run order.</summary>
    public List<PassPerf> Snapshot()
    {
        lock (_lock)
            return [.. _order.Select(name => _passes[name])];
    }

    public PassPerf? Find(string name)
    {
        lock (_lock)
            return _passes.GetValueOrDefault(name);
    }

    /// <summary>Pins current per-pass smoothed timings for before/after comparison.</summary>
    public void Pin()
    {
        lock (_lock)
        {
            _pinned.Clear();
            foreach ((string name, PassPerf pass) in _passes)
                _pinned[name] = pass.SmoothedMs;
            _pinnedTotal = TotalMs;
            Pinned = true;
        }
    }

    public void Unpin()
    {
        lock (_lock)
        {
            _pinned.Clear();
            _pinnedTotal = 0;
            Pinned = false;
        }
    }

    public double? PinnedMs(string pass)
    {
        lock (_lock)
            return Pinned && _pinned.TryGetValue(pass, out double v) ? v : null;
    }

    public double? DeltaMs(string pass)
    {
        lock (_lock)
            return Pinned && _pinned.TryGetValue(pass, out double baseMs) && _passes.TryGetValue(pass, out PassPerf? cur)
                ? cur.SmoothedMs - baseMs
                : null;
    }

    public double? TotalDeltaMs => Pinned ? TotalMs - _pinnedTotal : null;

    /// <summary>Smoothed <c>xanadu.cycles</c> lap rates (cycles/frame) for the open stack.</summary>
    public double[] LapRates()
    {
        ReadOnlySpan<double> rates = GpuLaps.Rates(_stackPath);
        return rates.Length == 0 ? [] : rates.ToArray();
    }

    /// <summary>Driver pipeline statistics for <paramref name="passName"/>, even before the pass has timed frames.</summary>
    public List<DeviceLayer.PipelineStageStat> StatsFor(string passName)
    {
        lock (_lock)
        {
            var list = new List<DeviceLayer.PipelineStageStat>();
            CollectStatsLocked(passName, list);
            return list;
        }
    }

    private void AttachStatsLocked()
    {
        foreach (PassPerf pass in _passes.Values)
            AttachStatsForLocked(pass);
    }

    private void AttachStatsForLocked(PassPerf pass)
    {
        pass.Stats.Clear();
        CollectStatsLocked(pass.Name, pass.Stats);
    }

    private void CollectStatsLocked(string passName, List<DeviceLayer.PipelineStageStat> dest)
    {
        if (_allStats.TryGetValue(passName, out List<DeviceLayer.PipelineStageStat>? direct))
            dest.AddRange(direct);
        if (_allStats.TryGetValue("build pass " + passName, out List<DeviceLayer.PipelineStageStat>? build))
            dest.AddRange(build);
        if (_allStats.TryGetValue("draw " + passName, out List<DeviceLayer.PipelineStageStat>? draw))
            dest.AddRange(draw);
        if (passName == "shade")
        {
            foreach ((string key, List<DeviceLayer.PipelineStageStat> stages) in _allStats)
                if (key == "effect " + _stackPath || key == "effect " + _shortPath)
                    dest.AddRange(stages);
        }
    }

    /// <summary>Formats a pass's driver pipeline statistics for hover tooltips or the inspector.</summary>
    public static string FormatStats(IReadOnlyList<DeviceLayer.PipelineStageStat> stats)
    {
        if (stats.Count == 0)
            return "No pipeline stats (driver may not expose VK_KHR_pipeline_executable_properties)";
        var lines = new List<string>();
        foreach (DeviceLayer.PipelineStageStat stage in stats)
        {
            string metrics = string.Join(" · ", stage.Metrics.Select(m => $"{ShortMetric(m.Name)}: {m.Value}"));
            lines.Add($"{stage.Stage}: {metrics}");
        }
        return string.Join("\n", lines);
    }

    private static string ShortMetric(string name) => name
        .Replace(" Size", "", StringComparison.Ordinal)
        .Replace(" Count", "", StringComparison.Ordinal);

    /// <summary>Heat colour for a pass's share of total GPU time (cool teal -> warm amber -> hot red).</summary>
    public static Color HeatColour(double ms, double totalMs)
    {
        float share = totalMs > 1e-6 ? (float)Math.Clamp(ms / totalMs, 0, 1) : 0f;
        Color cool = new("#45c4b0"), warm = new("#f2b84b"), hot = new("#f05454");
        return share < 0.45f
            ? Lerp(cool, warm, share / 0.45f)
            : Lerp(warm, hot, (share - 0.45f) / 0.55f);
    }

    private static Color Lerp(Color a, Color b, float t) =>
        new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, 1f);

    /// <summary>Formats GPU invocations compactly.</summary>
    public static string FormatInvocations(ulong frags, ulong threads)
    {
        string f = frags == 0 ? "" : frags < 10_000 ? $"{frags} frag" : $"{frags / 1000.0:0.#}k frag";
        string t = threads == 0 ? "" : threads < 10_000 ? $"{threads} thr" : $"{threads / 1000.0:0.#}k thr";
        return f.Length > 0 && t.Length > 0 ? $"{f} · {t}" : f + t;
    }

    /// <summary>A pass's ms, its GPU clock cycles in thousands (ms × MHz) when the clock is known, and its change since the pin.</summary>
    public static string FormatTiming(double ms, double mhz, double? deltaMs)
    {
        string core = mhz > 0 ? $"{ms:0.000} ms · {ms * mhz:0.#}k cycles" : $"{ms:0.000} ms";
        if (deltaMs is not { } d)
            return core;
        string sign = d >= 0 ? "+" : "";
        return $"{core} ({sign}{d:0.000})";
    }

    public void Dispose() => GpuTimes.FrameSampled -= OnFrameSampled;
}
