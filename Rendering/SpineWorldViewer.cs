using System;
using System.Collections.Generic;
using Xanadu.Spine;
using Xanadu.Spine.Device;
using Xanadu.Ui.Systems.Debug;

namespace Xanadu.Rendering;

/// <summary>
/// F3's GPU tab bridge: reads throttled async inspection snapshots from <see cref="World"/> — the host's
/// <see cref="ISpineWorld"/>, or the one the Shader IDE is running when its preview shows a Spine stack — and captures
/// the <c>spine</c> (or preview stack) subtree from <see cref="GpuTimes"/> while the tab is open. Zero overhead when
/// <see cref="Showing"/> is false.
/// </summary>
internal sealed class SpineWorldViewer(CanvasRenderer renderer) : IGpuWorldView, IDisposable
{
    private const float LiveWindow = 0.1f;
    private const float AverageWindow = 1.0f;
    private const float HeavyShare = 0.25f;

    private sealed class ScopeAccum
    {
        public int Depth;
        public string Name = "";
        public double LiveMs;
        public int LiveFrames;
        public double AvgMs;
        public int AvgFrames;
        public float ShownLive = float.NaN;
        public float ShownAvg = float.NaN;
        public bool Heavy;
    }

    private static readonly IReadOnlyDictionary<string, int> NoWaiting = new Dictionary<string, int>();

    private readonly Dictionary<string, ScopeAccum> _scopes = [];
    private readonly List<string> _scopeOrder = [];
    private readonly List<GpuTimingRow> _timings = [];

    private ISpineWorld? _world;
    private int _epoch;
    private string? _rootKey;
    private bool _showing;
    private bool _subscribed;
    private int _selectedArchetype = -1;
    private SpineWorldInspection? _lastRaw;
    private SpinePlanInfo? _lastPlan;
    private GpuStepInfo[] _cachedSteps = [];
    private GpuFusedInfo[] _cachedFused = [];
    private float _liveClock;
    private float _avgClock;

    /// <summary>The world F3 inspects: null for the host's own, or another (the Shader IDE's running stack).</summary>
    public ISpineWorld? World
    {
        get => _world;
        set
        {
            if (ReferenceEquals(_world, value))
                return;
            ISpineWorld old = Target;
            if (_showing)
                old.Inspect(false, _selectedArchetype);
            _world = value;
            _epoch++;
            _lastRaw = null;
            Snapshot = null;
            _lastPlan = null;
            ClearTimings();
            if (_showing)
                Target.Inspect(true, _selectedArchetype);
        }
    }

    private ISpineWorld Target => _world ?? renderer.Spine;

    public bool Showing
    {
        get => _showing;
        set
        {
            if (_showing == value)
                return;
            _showing = value;
            Target.Inspect(_showing, _selectedArchetype);
            if (_showing)
                Subscribe();
            else
                Unsubscribe();
        }
    }

    public int SelectedArchetype
    {
        get => _selectedArchetype;
        set
        {
            if (_selectedArchetype == value)
                return;
            _selectedArchetype = value;
            if (_showing)
                Target.Inspect(true, _selectedArchetype);
        }
    }

    public string? Problem => Target.Problem;

    public GpuWorldSnapshot? Snapshot { get; private set; }

    public IReadOnlyList<GpuTimingRow> Timings => _timings;

    public IReadOnlyDictionary<string, int> WaitingLooks => _world is null ? renderer.Looks.Waiting : NoWaiting;

    public void Refresh(float delta)
    {
        if (!_showing)
            return;

        Target.Inspect(true, _selectedArchetype);

        SpineWorldInspection? raw = Target.Inspection;
        if (!ReferenceEquals(raw, _lastRaw) && raw is not null)
        {
            _lastRaw = raw;
            Snapshot = Convert(raw);
        }

        RefreshTimings(delta);
    }

    private GpuWorldSnapshot Convert(SpineWorldInspection raw)
    {
        SpinePlanInfo p = raw.Plan;
        if (!ReferenceEquals(p, _lastPlan))
        {
            _lastPlan = p;
            _epoch++;
            _cachedSteps = new GpuStepInfo[p.Steps.Count];
            for (int i = 0; i < p.Steps.Count; i++)
            {
                SpineStepInfo s = p.Steps[i];
                _cachedSteps[i] = new GpuStepInfo(s.Name, s.Index, s.Rounds, s.Records, s.Indirect, s.FusedRun);
            }
            _cachedFused = new GpuFusedInfo[p.FusedRuns.Count];
            for (int i = 0; i < p.FusedRuns.Count; i++)
            {
                SpineFusedInfo f = p.FusedRuns[i];
                _cachedFused[i] = new GpuFusedInfo(f.Index, f.Start, f.Count, f.Name);
            }
        }

        var archs = new GpuArchetypeInfo[raw.Archetypes.Count];
        for (int i = 0; i < raw.Archetypes.Count; i++)
        {
            SpineArchetypeInfo a = raw.Archetypes[i];
            archs[i] = new GpuArchetypeInfo(a.Index, a.Count, a.Capacity, a.RowBytes, a.BlockOffset, a.Components, a.ComponentsDetailed, a.Tags);
        }

        return new GpuWorldSnapshot(
            raw.Live, raw.CpuEntities, raw.SequenceId, raw.FreeIds, raw.ArchetypeCount,
            raw.PoolCursor, raw.CommandPeak, raw.ValuePeak, raw.FrameArenaUsed,
            raw.OpaqueQuads, raw.OrderedQuads, raw.MeshDraws, raw.DrawnQuads,
            p.MaxIds, p.MaxCpuIds, p.MaxArchetypes, p.PoolCap, p.CommandCap, p.ValueCap, p.FrameArenaCap,
            p.WorldBufferBytes, p.PoolBufferBytes,
            p.ComponentCount, p.TagCount, p.InboxCount, p.OutboxCount, p.ListCount, p.BufferCount,
            p.SurfacePoolCount, p.LookCount, p.PairCount, p.MeshPairCount,
            archs, _cachedSteps, _cachedFused, raw.SelectedArchetype, raw.SelectedEntityIds, _epoch);
    }

    private void OnFrameSampled(long number, ReadOnlySpan<GpuTimes.GpuRangeSample> ranges)
    {
        int spineDepth = -1;
        string[] path = new string[16];
        for (int i = 0; i < ranges.Length; i++)
        {
            GpuTimes.GpuRangeSample r = ranges[i];
            if (r.Counted)
                continue;
            if (spineDepth < 0)
            {
                // The host's world draws under "spine"; an IDE preview's stack under "stack <label>".
                bool root = _world is null ? r.Name == "spine" : r.Name.StartsWith("stack ", StringComparison.Ordinal);
                if (root)
                {
                    spineDepth = r.Depth;
                    _rootKey = r.Name;
                    path[0] = r.Name;
                    RecordScope(r.Name, 0, r.Name, r.Ms);
                }
                continue;
            }
            if (r.Depth <= spineDepth)
                break;

            int rel = Math.Min(r.Depth - spineDepth, path.Length - 1);
            path[rel] = r.Name;
            string key = string.Join(" / ", path, 0, rel + 1);
            RecordScope(key, rel, r.Name, r.Ms);
        }
    }

    private void RecordScope(string key, int depth, string name, double ms)
    {
        if (!_scopes.TryGetValue(key, out ScopeAccum? acc))
        {
            acc = new ScopeAccum { Depth = depth, Name = name };
            _scopes[key] = acc;
            _scopeOrder.Add(key);
        }
        acc.LiveMs += ms;
        acc.LiveFrames++;
        acc.AvgMs += ms;
        acc.AvgFrames++;
    }

    private void RefreshTimings(float delta)
    {
        if (_scopeOrder.Count == 0)
            return;

        _liveClock += delta;
        _avgClock += delta;
        bool rollLive = _liveClock >= LiveWindow;
        bool rollAvg = _avgClock >= AverageWindow;
        if (!rollLive && !rollAvg)
            return;

        if (rollLive)
            _liveClock = 0;
        if (rollAvg)
            _avgClock = 0;

        float spineAvg = _rootKey is { } rootKey && _scopes.TryGetValue(rootKey, out ScopeAccum? root) && root.AvgFrames > 0
            ? (float)(root.AvgMs / root.AvgFrames)
            : 0f;

        _timings.Clear();
        foreach (string key in _scopeOrder)
        {
            ScopeAccum acc = _scopes[key];
            if (rollLive)
            {
                acc.ShownLive = acc.LiveFrames > 0 ? (float)(acc.LiveMs / acc.LiveFrames) : float.NaN;
                acc.LiveMs = 0;
                acc.LiveFrames = 0;
            }
            if (rollAvg)
            {
                acc.ShownAvg = acc.AvgFrames > 0 ? (float)(acc.AvgMs / acc.AvgFrames) : float.NaN;
                acc.Heavy = acc.Depth > 0 && spineAvg > 0.05f && !float.IsNaN(acc.ShownAvg) && acc.ShownAvg / spineAvg >= HeavyShare;
                acc.AvgMs = 0;
                acc.AvgFrames = 0;
            }
            _timings.Add(new GpuTimingRow(acc.Depth, acc.Name, acc.ShownLive, acc.ShownAvg, acc.Heavy));
        }
    }

    private void Subscribe()
    {
        if (_subscribed || !GpuTimes.Enabled)
            return;
        _subscribed = true;
        GpuTimes.FrameSampled += OnFrameSampled;
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
            return;
        _subscribed = false;
        GpuTimes.FrameSampled -= OnFrameSampled;
        ClearTimings();
    }

    private void ClearTimings()
    {
        _scopes.Clear();
        _scopeOrder.Clear();
        _timings.Clear();
        _rootKey = null;
        _liveClock = 0;
        _avgClock = 0;
    }

    public void Dispose()
    {
        Showing = false;
        Unsubscribe();
    }
}
