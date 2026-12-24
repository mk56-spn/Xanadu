using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Shader = MoonWorks.Graphics.Shader;

using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// Single unified GPU ECS frame runner for the 3-Doll Matryoshka Spine:
/// 0. Drain completed Outboxes
/// 1. Init the world once; reset the 1-frame arena, flip History, upload inboxes/counts/scalars/textures, bind FinalFrame
/// 2. Doll 1 systems in order, each round dispatched direct or indirect from its GPU-written args (never decided on the CPU)
/// 3. Per-Surface / Pass-Epoch GPU draw prep + DGC <c>GenerateDraw</c> (Opaque + Ordered) + Backdrop Mip Snapshot
/// 4. Enqueue Outbox readbacks into the 4-frame async ring
/// </summary>
internal sealed class SpineRunner(GraphicsDevice device, SpinePlan plan, SpinePipelines pipelines, IGpuBridgeBackend bridge, SpineRetire retire, SpineCarry? carry = null) : IDisposable
{
    private readonly SpinePlan _plan = plan;
    private readonly SpineWorldShape _shape = SpineWorldShape.Of(plan);
    private readonly SpinePools _pools = new(device, plan, retire);
    private SpineWorldGrowth? _growth;
    private SpineWorldGrowth Growth => _growth ??= new SpineWorldGrowth(device, _plan, _pools);
    private readonly SpinePipelines _pipelines = pipelines;
    private SpineComputePass? _computePass;
    private SpineComputePass Passes => _computePass ??= new(_pools, _pipelines);
    private readonly SpineDrawPrep _drawPrep = new(device, plan, pipelines, retire);
    private readonly SpineBackdrop _backdrop = new(plan, pipelines);
    private SpineDrawSets? _drawSets;
    private readonly SpineSync _sync = new(plan.BdaSlotCount);
    private SpineSteps? _stepsRunner;
    private SpineSteps Steps => _stepsRunner ??= new(_plan, _pipelines, () => Passes, _sync);
    /// <summary>The last frame's uniforms: what a frame cut short by a full pool is finished with.</summary>
    private SpineFrameUniform _cutShort;
    private readonly SpineReadbackRing _outboxes = new(device, plan.Outboxes);
    private readonly SpineInspector _inspector = new(device, plan);
    private readonly SpineSurfaceReads _surfaceReads = new(device);
    private readonly IGpuBridgeBackend _bridge = bridge;
    // Every kind's name by kind, components then tags: fixed for the plan, so a viewer rebuilds its names only on a swap.
    private readonly string[] _kinds =
        [.. plan.Components.OrderBy(c => c.Kind).Select(c => c.Name), .. plan.Tags.OrderBy(t => t.Kind).Select(t => t.Name)];
    private bool _initialised;
    private bool _restoring;
    // What of a frame list's beginning this frame runs. A frame cut short keeps it for the frame that finishes it.
    private SpineBegins _begins = SpineBegins.None;
    // Whether this frame's steps are watched (SpineWatch); the frame that finishes one cut short goes on watching.
    private bool _watched;
    // The most recent frame that ran Start(), kept until its readback arrives in case Start() overflowed the pool.
    private long _startPendingRun = -1;
    private SpineBegins _startBegins = SpineBegins.None;
    private SpineFrameUniform _startUniform;
    private readonly SpineStepRounds _rounds = new(plan.StepRate);
    // The rounds of FixedStep this frame records; the frame that finishes one cut short goes on with its.
    private int _steps;
    private int _startSteps;
    private SpineCarry? _carry = carry;
    private SpineWorldFeedback? _feedback;
    private SpineWorldFeedback Feedback => _feedback ??= new(_plan, _pools, _drawPrep.Streams, Growth, _rounds);
    public SpineWorldGauges? Gauges => Feedback.Gauges;
    public SpineWorldInspection? Inspection => _inspector.Latest;
    public bool Settled => _initialised && !_restoring && _carry is null && !Feedback.ReplayPending;
    public bool CanSnapshotNow => _initialised && !Feedback.ReplayPending;
    public bool SeeThrough { get; set; }
    public void Inspect(bool active, int selectedArchetype) => _inspector.Configure(active, selectedArchetype);
    public void RunFrame(
        CommandBuffer cmd,
        Texture swapchainTarget,
        long run,
        long finishedRun,
        SpineClock clock,
        DebugStepCut? cut = null,
        bool over = false)
    {
        Listen(finishedRun);
        if (_bridge.CpuEntities > _plan.CpuEntities)
            throw SpineWorldFullException.Cpu(_plan, _bridge.CpuEntities);
        if (_carry is { } arriving)
        {
            Feedback.Drop(run);
            _startPendingRun = -1;
            Growth.EnsureAtLeast(arriving.State.PoolBytes);
            _pools.Fit(arriving.State);
            arriving.ApplyHistory(_plan, _pools);
        }
        bool started = !_initialised || _restoring;
        if (started || _carry is not null)
            _rounds.Restart();
        // A frame cut short by a full pool is finished first (spine.md §10.6): its inbox rows, event counts and arena are
        // still the world's, so nothing new is staged over them; this frame's input waits, staged, for the next.
        bool resume = Feedback.ReplayPending && !started && _carry is null;
        Growth.Grow(cmd);
        _pools.Grow(cmd, resume, run);
        _drawPrep.Streams.Grow();
        if (resume)
            Feedback.Release(run);
        if (!resume)
            _begins = started || _carry is not null ? new SpineBegins(true, _carry?.Source.Modules ?? []) : SpineBegins.None;
        if (!resume)
            _pools.FlipHistorySlots();
        _pools.BindFinalFrame(cmd, swapchainTarget, _bridge.FinalFrameSamples);
        // Staging can swap an inbox for a bigger buffer, so the addresses are read after it: this frame's passes read the
        // buffer this frame's rows go into, never the last one with this frame's count.
        int edits = 0;
        bool listed = false;
        if (!resume)
        {
            IReadOnlyList<StagedInbox> inboxes = _bridge.TakeStagedInboxes();
            edits = SpineSteps.EditRows(inboxes);
            listed = SpineSteps.Sent(inboxes, SpineWorldList.Request);
            _watched = SpineSteps.Sent(inboxes, SpineWatch.Inbox);
            _pools.Stage(_bridge, inboxes, _bridge.TakeStagedScalars(), _bridge.TakeStagedTextures());
            _pools.Buffers.Stage(_bridge.TakeStagedBuffers());
        }
        _pools.StageSurfaceTables();
        _pools.CommitSceneScratch();
        _pools.RefreshNamedTextures(_bridge);
        if (_carry is { } carrying)
            _pools.CarryTable = carrying.Table(device, _plan, _pools);
        _pools.RefreshBdaAddresses(_drawPrep.Streams);
        var frameUniform = resume ? _cutShort with { Step = 0u, Round = 0u, Phase = 0u } : new SpineFrameUniform
        {
            Time = clock.Time,
            Dt = clock.Dt,
            Beat = clock.Beat,
            FrameIndex = clock.Frame,
            CpuEnd = (uint)_bridge.CpuEntities,
            ScreenWidth = swapchainTarget.Width,
            ScreenHeight = swapchainTarget.Height,
        };
        (frameUniform.Draws, frameUniform.Meshlets) = ((uint)_drawPrep.Streams.Draws, (uint)_drawPrep.Streams.Meshlets);
        _pools.Tables.Size(ref frameUniform);
        frameUniform.PoolBytes = checked((uint)_pools.PoolBytes);
        if (!resume)
            _steps = _rounds.Next(clock, ref frameUniform);
        _cutShort = frameUniform;
        if (_begins.First)
        {
            _startPendingRun = run;
            _startBegins = _begins;
            _startUniform = frameUniform;
            _startSteps = _steps;
        }

        if (started)
        {
            // A snapshot put back starts from a cleared world as a new plan does, but keeps the scalars the CPU set.
            SpineFrameUniform init = frameUniform with { Step = _restoring ? SpineCarryCodegen.KeepScalars : 0u };
            _initialised = true;
            _restoring = false;
            Init(cmd, in init, Math.Max(_plan.InitThreads, _pools.Tables.InitThreads));
            _pools.Tables.TakeMade();
        }
        else if (_pools.Tables.TakeMade() is { } made)
        {
            Init(cmd, frameUniform with { Step = SpineWorldLayout.TablesGrew, Target = (uint)made.FirstId, Epoch = made.Fold ? 1u : 0u },
                _pools.Tables.InitThreads);
        }

        int resumeAt = 0;
        using (cmd.Scope("frame start"))
        {
            if (!resume)
                _pools.ResetFrameArena(cmd);
            if (_pools.Flush(cmd) is (var list, > 0 and var chunks))
                Passes.Dispatch(cmd, _pipelines.Upload, frameUniform with { Upload = list }, SpineUploadCodegen.Groups(chunks).X, SpineUploadCodegen.Groups(chunks).Y);
            Passes.End(cmd, always: true);
            // There is room now for what the playback waited for: it goes on from where it was held, under the step it was
            // recorded in; the steps after it then finish that frame. Nothing is run twice.
            if (resume)
            {
                using (cmd.Scope("playback replay"))
                {
                    (uint step, uint round, frameUniform.Phase) = Feedback.TakeReplay();
                    Passes.PlayBack(cmd, frameUniform with { Step = step, Round = round });
                    resumeAt = Steps.After(step);
                }
                Passes.End(cmd);
            }
            bool whole = started || _carry is not null;
            if (_carry is { } kept)
                Carry(cmd, kept, in frameUniform);
            // The batched args a frame may change (all when the world was made or carried in; playback works every one out
            // again after a change), waiting on the barrier above: the steps' own sync starts with them.
            _sync.Begin(cmd);
            if ((whole ? _plan.Runtime.BatchedArgs : _plan.Runtime.FramedArgs) is var args and > 0)
                Passes.Dispatch(cmd, _pipelines.ArgsAll, in frameUniform, (uint)args, 1u);
        }

        Steps.Run(cmd, ref frameUniform, resumeAt, _steps, cut, edits, listed, _watched, _begins);
        _sync.End(cmd);
        Passes.End(cmd);
        frameUniform.Round = 0u; // A cut among the steps still draws what they made.
        int stepId = _plan.Doll1Steps.Count;
        IReadOnlyList<SurfacePassPlan> passes = _pools.BuildActiveSurfacePasses(over);
        SampleCount sampleCount = _pools.FinalFrameSamples == 4 ? SampleCount.Four : SampleCount.One;
        foreach (SurfacePassPlan pass in passes)
        {
            if (cut is { } stop && stop.StopAtStep >= _plan.Doll1Steps.Count && stepId > stop.StopAtStep)
                break;
            frameUniform.Target = pass.SurfaceId;
            frameUniform.Epoch = (uint)pass.Epoch;
            frameUniform.ScreenWidth = pass.ColorTarget.Width;
            frameUniform.ScreenHeight = pass.ColorTarget.Height;
            frameUniform.BackdropBindless = pass.BackdropBindlessIndex;
            using (cmd.Scope("draw prep"))
                _drawPrep.Dispatch(cmd, in frameUniform, _pools.BdaUniformBytes, _pools.Args);
            if (!pass.IsOffscreen && pass.Epoch == 0)
                _inspector.CopyDraws(cmd, _pools, _drawPrep.Streams.Counts, run);

            if (pass.BackdropMipTarget is not null && pass.Epoch > 0)
                DeviceLayer.BindlessReady(cmd, pass.BackdropMipTarget, storage: false);

            var colorInfo = new ColorTargetInfo
            {
                Texture = pass.ColorTarget.Handle,
                LoadOp = pass.LoadOp,
                StoreOp = StoreOp.Store,
                ClearColor = pass.IsOffscreen || SeeThrough ? new MoonWorks.Graphics.Color(0, 0, 0, 0) : MoonWorks.Graphics.Color.Black,
            };
            GpuScope drawScope = cmd.Scope(pass.IsOffscreen ? "draw offscreen" : "draw final");
            RenderPass rp = pass.DepthTarget is { } depth
                ? cmd.BeginRenderPass(
                    // Depth is the Spine's own: a frame's first epoch starts it clear, even over another renderer's colour.
                    new DepthStencilTargetInfo { Texture = depth.Handle, LoadOp = pass.Epoch == 0 ? LoadOp.Clear : LoadOp.Load, StoreOp = StoreOp.Store, ClearDepth = 1f },
                    colorInfo)
                : cmd.BeginRenderPass(colorInfo);

            ExecuteDrawStreams(cmd, rp, pass, sampleCount, in frameUniform);
            cmd.EndRenderPass(rp);
            drawScope.Dispose();

            if (pass.IsOffscreen)
            {
                DeviceLayer.BindlessReady(cmd, pass.ColorTarget, storage: false);
                DeviceLayer.Barrier(cmd);
            }

            // Wall #1 Pass Epoch transition: snapshot the rendered surface into the backdrop pyramid.
            if (pass.TriggersBackdropSnapshot && pass.BackdropMipTarget is { } mipTarget)
            {
                using var _ = cmd.Scope("backdrop snapshot");
                SpineFrameUniform from = frameUniform with { BackdropBindless = DeviceLayer.BindlessSampled(pass.ColorTarget) };
                _backdrop.Build(cmd, mipTarget, from, _pools.BdaUniformBytes, _pools.Args);
                DeviceLayer.Barrier(cmd);
            }

            if (cut is { } watch && watch.WatchStep == stepId)
                watch.OnWatchTarget?.Invoke(cmd, pass.ColorTarget);

            stepId++;
        }

        using (cmd.Scope("outbox copy"))
        {
            _outboxes.CopyOutboxes(cmd, _pools.WorldMeta, _pools.OutboxBuffers, run, _bridge);
            _pools.Buffers.Copy(cmd, _bridge.TakeRequestedBuffers(), run);
            _surfaceReads.Copy(cmd, _bridge.TakeRequestedSurfaces(), _pools.DrawnSurface, run);
            _inspector.Copy(cmd, _pools, run);
        }
    }

    /// <summary>Takes in what the frames up to <paramref name="finishedRun"/> copied out (<see cref="ISpineWorld.Listen"/>).</summary>
    public void Listen(long finishedRun)
    {
        _inspector.Drain(finishedRun, _bridge.CpuEntities);
        _pools.Buffers.Drain(finishedRun, _bridge);
        _surfaceReads.Drain(finishedRun, _bridge);
        if (_outboxes.DrainCompleted(finishedRun, _bridge) is { } header)
        {
            bool wasPending = Feedback.ReplayPending;
            Feedback.Read(header, _outboxes.LastDrainedFrame);
            if (_startPendingRun >= 0 && _outboxes.LastDrainedFrame >= _startPendingRun)
            {
                if (!wasPending && Feedback.ReplayPending)
                    (_begins, _cutShort, _steps) = (_startBegins, _startUniform, _startSteps);
                _startPendingRun = -1;
            }
        }
    }

    public void ReserveSceneScratch(int words) => _pools.ReserveSceneScratch(words);
    /// <summary>Where this world lives on the device and how it is laid out (<see cref="SpineWorldView"/>).</summary>
    public SpineWorldView View() => new(
        _pools.WorldMetaAddress,
        DeviceLayer.Address(_pools.Archetypes),
        _pools.WorldAddress + (ulong)_plan.World.Pool,
        _plan.World.ArchWords,
        _plan.World.KeyWords,
        _pools.Tables.Ids,
        _plan.Components.Count,
        _kinds,
        (uint)_bridge.CpuEntities);

    private void ExecuteDrawStreams(CommandBuffer cmd, RenderPass rp, SurfacePassPlan pass, SampleCount samples, in SpineFrameUniform frameUniform)
    {
        if (!DeviceLayer.GeneratedGraphics)
            return;
        SpineDrawSets sets = _drawSets ??= new SpineDrawSets(_pipelines, _drawPrep);
        (SpineDrawSets.Set? quads, GraphicsPipeline[] meshes) = sets.For(new(pass.ColorTarget.Format, samples, pass.DepthTarget?.Format));
        PushGraphicsUniforms(cmd, in frameUniform);
        if (quads is not null)
        {
            rp.BindGraphicsPipeline(quads.First);
            DeviceLayer.GenerateDraw(cmd, rp, quads.Draws);
        }
        sets.DrawMeshes(rp, meshes);
    }

    private unsafe void PushGraphicsUniforms(CommandBuffer cmd, in SpineFrameUniform frameUniform)
    {
        cmd.PushVertexUniformData(frameUniform, slot: 0);
        cmd.PushFragmentUniformData(frameUniform, slot: 0);
        fixed (byte* p = _pools.BdaUniformBytes)
        {
            cmd.PushVertexUniformData(p, (uint)_pools.BdaUniformBytes.Length, ListReach.Slot);
            cmd.PushFragmentUniformData(p, (uint)_pools.BdaUniformBytes.Length, ListReach.Slot);
        }
    }

    /// <summary>The init pass over <paramref name="threads"/> threads.</summary>
    private void Init(CommandBuffer cmd, in SpineFrameUniform frame, long threads)
    {
        Passes.Dispatch(cmd, _pipelines.Init, in frame, checked((uint)((threads + 63) / 64)), 1u);
        Passes.End(cmd);
    }

    /// <summary>The old world copied in, or made again by the carry pass and played back, before the first step.</summary>
    private void Carry(CommandBuffer cmd, SpineCarry kept, in SpineFrameUniform frameUniform)
    {
        _carry = null;
        int ids = kept.Record(cmd, _plan, _pools);
        DeviceLayer.Barrier(cmd);
        if (ids > 0)
        {
            using var _ = cmd.Scope("carry");
            (uint x, uint y) = SpineCarryCodegen.Groups(ids);
            Passes.Dispatch(cmd, _pipelines.Carry, in frameUniform, x, y);
            Passes.PlayBack(cmd, frameUniform with { Step = SpineChangeEvents.SuppressedStep }); // a world carried in raises no change events
            Passes.End(cmd);
        }
        kept.Detach(_pools);
        retire.Defer(kept);
    }

    public long SnapshotBytes => SpineSnapshot.BytesOf(_shape, _pools);

    public SpineSnapshot TakeSnapshot(CommandBuffer cmd, SpineClock clock) => SpineSnapshot.Take(device, cmd, _shape, clock, _pools);

    public SpineSnapshot Materialize(SpineSnapshotImage image) => SpineSnapshot.Materialize(device, image, _pools.StageUpload, _pools.StageTextureUpload);

    public string? Restore(SpineSnapshot snapshot, IReadOnlySet<string> filled)
    {
        _carry?.Detach(_pools);
        retire.Defer(_carry);
        (_carry, _restoring) = (new SpineCarry(snapshot.Shape, snapshot, new SpineSnapshotLease(snapshot, retire.Defer)) { Filled = filled }, _initialised);
        // What the snapshot doesn't hold starts as in a new world, not as the world it replaces left it.
        foreach (SpineBufferSlot slot in _plan.Buffers)
            if (slot.File is null && slot.Asset is null && !snapshot.Shape.Buffers.Any(was => SpineBufferMatch.Whole(was, slot)))
                _pools.Buffers.Clear(slot.Name);
        return _carry.SurfacesStartClear(_plan, _pools) is { } clear ? $"surfaces started clear: {clear}" : null;
    }
    public SpineCarry? TakeCarry()
    {
        if (_initialised) return new SpineCarry(_shape, _pools, this);
        (SpineCarry? pending, _carry) = (_carry, null);
        return pending;
    }
    public void Dispose()
    {
        _carry?.Detach(_pools);
        _carry?.Dispose();
        _carry = null;
        _inspector.Dispose();
        _surfaceReads.Dispose();
        _outboxes.Dispose();
        _drawPrep.Dispose();
        _pipelines.Dispose();
        _pools.Dispose();
    }
}
