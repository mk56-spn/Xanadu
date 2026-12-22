using System;
using System.Collections.Generic;
using Xanadu.Spine;
using Xanadu.Spine.Device;
using Xanadu.Ui.Systems.Debug;

namespace Xanadu.Rendering;

/// <summary>
/// F3's GPU tab bridge: reads throttled async inspection snapshots from the world it follows — the running stack's
/// (<see cref="Follow"/>), else the host's own <see cref="ISpineWorld"/> — and times its passes from
/// <see cref="GpuTimes"/> while the tab is open. Zero overhead when <see cref="Showing"/> is false.
/// </summary>
internal sealed class SpineWorldViewer(CanvasRenderer renderer) : IGpuWorldView, IDisposable
{
    private const string HostScope = "spine";

    private readonly SpineTimings _timings = new();

    private ISpineWorld? _world;
    private int _epoch;
    private string _name = HostScope;
    private string? _scope = HostScope;
    private bool _showing;
    private bool _subscribed;
    private int _selectedArchetype = -1;
    private SpineWorldInspection? _lastRaw;
    private SpinePlanInfo? _lastPlan;
    private GpuStepInfo[] _cachedSteps = [];
    private GpuFusedInfo[] _cachedFused = [];

    /// <summary>
    /// Inspects <paramref name="world"/>, shown as <paramref name="name"/>. Its frames are timed by the GPU scope
    /// <paramref name="scope"/>, or with none by the frame's first stack (the Shader IDE names that by the open file).
    /// </summary>
    public void Follow(ISpineWorld world, string name, string? scope) => Turn(world, name, scope);

    /// <summary>Goes back to the host's own world, if <paramref name="world"/> is the one followed.</summary>
    public void Leave(ISpineWorld? world)
    {
        if (world is not null && ReferenceEquals(_world, world))
            Turn(null, HostScope, HostScope);
    }

    private void Turn(ISpineWorld? world, string name, string? scope)
    {
        (_name, _scope) = (name, scope);
        if (ReferenceEquals(_world, world))
            return;
        if (_showing)
            Target.Inspect(false, _selectedArchetype);
        _world = world;
        _epoch++;
        _lastRaw = null;
        Snapshot = null;
        _lastPlan = null;
        _timings.Clear();
        if (_showing)
            Target.Inspect(true, _selectedArchetype);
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

    public GpuWorldSnapshot? Snapshot { get; private set; }

    public string? World => Target.Active ? _name : null;

    public bool TimingOn => GpuTimes.Enabled;

    public IReadOnlyList<GpuTimingRow> Timings => _timings.Rows;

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

        _timings.Roll(delta);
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

    private void OnFrameSampled(long number, ReadOnlySpan<GpuTimes.GpuRangeSample> ranges) => _timings.Add(ranges, _scope);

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
        _timings.Clear();
    }

    public void Dispose()
    {
        Showing = false;
        Unsubscribe();
    }
}
