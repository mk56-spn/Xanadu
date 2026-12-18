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
internal sealed class SpineRunner(GraphicsDevice device, SpinePlan plan, IGpuBridgeBackend bridge, SpineRetire retire, SpineCarry? carry = null) : IDisposable
{
    private readonly SpinePlan _plan = plan;
    private readonly SpineWorldShape _shape = SpineWorldShape.Of(plan);
    private readonly SpinePools _pools = new(device, plan, retire, carry?.CarriedPoolBytes(plan) ?? 0);
    private SpineWorldGrowth? _growth;
    private SpineWorldGrowth Growth => _growth ??= new SpineWorldGrowth(device, _plan, _pools);
    private readonly SpinePipelines _pipelines = new(device, plan);
    private readonly SpineDrawPrep _drawPrep = new(device, plan);
    private readonly SpineBackdrop _backdrop = new(device, plan);
    private SpineDrawSets? _drawSets;
    private readonly SpineSync _sync = new(plan.BdaSlotCount);
    /// <summary>Each fused run's GPU scope: its first and last step.</summary>
    private readonly string[] _fusedNames = [.. plan.Fused.Select(run => $"{plan.Doll1Steps[run.Start].Name} … {plan.Doll1Steps[run.Start + run.Count - 1].Name}")];
    private readonly SpineReadbackRing _outboxes = new(device, plan.Outboxes);
    private readonly SpineInspector _inspector = new(device, plan);
    private readonly IGpuBridgeBackend _bridge = bridge;
    // Every kind's name by kind, components then tags: fixed for the plan, so a viewer rebuilds its names only on a swap.
    private readonly string[] _kinds =
        [.. plan.Components.OrderBy(c => c.Kind).Select(c => c.Name), .. plan.Tags.OrderBy(t => t.Kind).Select(t => t.Name)];
    private bool _initialised;
    private bool _restoring;
    private SpineCarry? _carry = carry;
    private ComputePass? _compute;
    private SpineWorldFeedback? _feedback;
    private SpineWorldFeedback Feedback => _feedback ??= new(_plan, _pools, Growth);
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
        Growth.Grow(cmd);
        if (_carry is not null)
            Feedback.DiscardReplay();
        if (_carry is { } parityCarry) parityCarry.ApplyHistory(_plan, _pools);
        _pools.FlipHistorySlots();
        _pools.BindFinalFrame(cmd, swapchainTarget, _bridge.FinalFrameSamples);
        // Staging can swap an inbox for a bigger buffer, so the addresses are read after it: this frame's passes read the
        // buffer this frame's rows go into, never the last one with this frame's count.
        _pools.Stage(_bridge, _bridge.TakeStagedInboxes(), _bridge.TakeStagedScalars(), _bridge.TakeStagedTextures());
        _pools.Buffers.Stage(_bridge.TakeStagedBuffers());
        _pools.StageSurfaceTables();
        _pools.CommitSceneScratch();
        if (_carry is { } carrying)
            _pools.CarryTable = carrying.Table(device, _plan, _pools);
        _pools.RefreshBdaAddresses(_drawPrep);
        var frameUniform = new SpineFrameUniform
        {
            Time = clock.Time,
            Dt = clock.Dt,
            Beat = clock.Beat,
            FrameIndex = clock.Frame,
            CpuEnd = (uint)_bridge.CpuEntities,
            ScreenWidth = swapchainTarget.Width,
            ScreenHeight = swapchainTarget.Height,
        };

        bool started = !_initialised || _restoring;
        if (started)
        {
            // A snapshot put back starts from a cleared world as a new plan does, but keeps the scalars the CPU set.
            SpineFrameUniform init = frameUniform with { Step = _restoring ? SpineCarryCodegen.KeepScalars : 0u };
            _initialised = true;
            _restoring = false;
            Dispatch(cmd, _pipelines.Init, in init, checked((uint)((_plan.InitThreads + 63) / 64)), 1u);
            EndCompute(cmd);
        }

        using (cmd.Scope("frame start"))
        {
            _pools.ResetFrameArena(cmd);
            if (_pools.Flush(cmd) is (var list, > 0 and var chunks))
                Dispatch(cmd, _pipelines.Upload, frameUniform with { Upload = list }, SpineUploadCodegen.Groups(chunks).X, SpineUploadCodegen.Groups(chunks).Y);
            EndCompute(cmd, always: true);
            // The grown world has room now (its error word was just cleared): replay the playback that overflowed,
            // late phases only, under the recording step, before this frame's systems. Nothing is re-run.
            if (Feedback.ReplayPending && !started && _carry is null)
            {
                using (cmd.Scope("playback replay"))
                {
                    (uint step, uint round) = Feedback.TakeReplay();
                    PlayBack(cmd, frameUniform with { Step = step, Round = round });
                }
                EndCompute(cmd);
            }
            bool whole = started || _carry is not null;
            if (_carry is { } kept)
                Carry(cmd, kept, in frameUniform);
            // The batched args a frame may change (all when the world was made or carried in; playback works every one out
            // again after a change), waiting on the barrier above: the steps' own sync starts with them.
            _sync.Begin(cmd);
            if ((whole ? _plan.Runtime.BatchedArgs : _plan.Runtime.FramedArgs) is var args and > 0)
                Dispatch(cmd, _pipelines.ArgsAll, in frameUniform, (uint)args, 1u);
        }

        int stepId = 0, fused = 0;
        IReadOnlyList<Doll1Step> steps = _plan.Doll1Steps;
        for (int at = 0; at < steps.Count; at++)
        {
            Doll1Step step = steps[at];
            if (cut is { } c && stepId > c.StopAtStep)
                break;
            // A fused run's steps, their playback and args in one dispatch; never while the IDE steps one at a time.
            if (cut is null && fused < _plan.Fused.Count && _plan.Fused[fused].Start == at)
            {
                using (cmd.Scope(_fusedNames[fused]))
                {
                    _sync.BeforeAll(cmd);
                    frameUniform.Step = 0u;
                    frameUniform.Round = 0u;
                    Dispatch(cmd, _pipelines.Fused[fused], in frameUniform, 1u, 1u);
                }

                at += _plan.Fused[fused].Count - 1;
                stepId += _plan.Fused[fused].Count;
                fused++;
                continue;
            }

            frameUniform.Step = (uint)step.Index;
            using (cmd.Scope(step.Name))
            for (int r = 0; r < step.Rounds; r++)
            {
                frameUniform.Round = (uint)r;
                if (step.ArgsSync is { } argsSync && (cut is not null || !_plan.ArgsAhead(at)))
                {
                    _sync.Before(cmd, argsSync);
                    Dispatch(cmd, _pipelines.GetArgs(step.Name), in frameUniform, 1u, 1u);
                }

                bool indirect = step.Args is not null || step.Batched || step.Prewritten;
                _sync.Before(cmd, step.Sync, indirect);
                if (indirect)
                    DispatchIndirect(cmd, _pipelines.GetCompute(step.Name), in frameUniform, (uint)(step.Index * SpinePlan.ArgsStride));
                else
                    Dispatch(cmd, _pipelines.GetCompute(step.Name), in frameUniform, step.DirectX, step.DirectY);
            }

            // A step owns its CommandBuffer: what it recorded plays back before the next step reads.
            if (step.Records)
            {
                using var _ = cmd.Scope("playback");
                _sync.BeforeAll(cmd);
                PlayBack(cmd, in frameUniform);
            }

            stepId++;
        }

        _sync.End(cmd);
        EndCompute(cmd);
        frameUniform.Round = 0u; // A cut among the steps still draws what they made.
        stepId = steps.Count;
        IReadOnlyList<SurfacePassPlan> passes = _pools.BuildActiveSurfacePasses(over);
        SampleCount sampleCount = _pools.FinalFrameSamples == 4 ? SampleCount.Four : SampleCount.One;
        foreach (SurfacePassPlan pass in passes)
        {
            if (cut is { } stop && stop.StopAtStep >= steps.Count && stepId > stop.StopAtStep)
                break;
            frameUniform.Target = pass.SurfaceId;
            frameUniform.Epoch = (uint)pass.Epoch;
            frameUniform.ScreenWidth = pass.ColorTarget.Width;
            frameUniform.ScreenHeight = pass.ColorTarget.Height;
            frameUniform.BackdropBindless = pass.BackdropBindlessIndex;
            using (cmd.Scope("draw prep"))
                _drawPrep.Dispatch(cmd, in frameUniform, _pools.BdaUniformBytes, _pools.Args);
            if (!pass.IsOffscreen && pass.Epoch == 0)
                _inspector.CopyDraws(cmd, _drawPrep.Counts, run);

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
            _pools.Buffers.Copy(cmd, _bridge.TakeAskedBuffers(), run);
            _inspector.Copy(cmd, _pools, run);
        }
    }

    /// <summary>Takes in what the frames up to <paramref name="finishedRun"/> copied out (<see cref="ISpineWorld.Listen"/>).</summary>
    public void Listen(long finishedRun)
    {
        _inspector.Drain(finishedRun, _bridge.CpuEntities);
        _pools.Buffers.Drain(finishedRun, _bridge);
        if (_outboxes.DrainCompleted(finishedRun, _bridge) is { } header)
            Feedback.Read(header);
    }

    public void ReserveSceneScratch(int words) => _pools.ReserveSceneScratch(words);
    /// <summary>Where this world lives on the device and how it is laid out (<see cref="SpineWorldView"/>).</summary>
    public SpineWorldView View() => new(
        _pools.WorldMetaAddress,
        _pools.WorldAddress + (ulong)_plan.World.Archs,
        _pools.WorldAddress + (ulong)_plan.World.Pool,
        _plan.World.ArchWords,
        _plan.World.KeyWords,
        _plan.WorldEntities,
        _plan.Components.Count,
        _kinds,
        (uint)_bridge.CpuEntities);

    private void ExecuteDrawStreams(CommandBuffer cmd, RenderPass rp, SurfacePassPlan pass, SampleCount samples, in SpineFrameUniform frameUniform)
    {
        if (!DeviceLayer.GeneratedGraphics)
            return;
        SpineDrawSets sets = _drawSets ??= new SpineDrawSets(_plan, _pipelines, _drawPrep);
        (SpineDrawSets.Set? quads, GraphicsPipeline[] meshes) = sets.For(pass.ColorTarget.Format, samples, pass.DepthTarget?.Format);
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

    private unsafe void Dispatch(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform, uint x, uint y)
    {
        ComputePass pass = Bind(cmd, pipeline, in frameUniform);
        if (x > 0 && y > 0)
            pass.Dispatch(x, y, 1);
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
            Dispatch(cmd, _pipelines.Carry, in frameUniform, x, y);
            PlayBack(cmd, frameUniform with { Step = SpineChangeEvents.SuppressedStep }); // a world carried in raises no change events
            EndCompute(cmd);
        }
        kept.Detach(_pools);
        retire.Defer(kept);
    }

    /// <summary>Friflo's <c>CommandBuffer.Playback</c>: one dispatch, every phase in one workgroup (SpinePlaybackCodegen).</summary>
    private void PlayBack(CommandBuffer cmd, in SpineFrameUniform frameUniform) =>
        Dispatch(cmd, _pipelines.Playback, in frameUniform, 1u, 1u);

    private unsafe void DispatchIndirect(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform, uint offset)
    {
        ComputePass pass = Bind(cmd, pipeline, in frameUniform);
        pass.DispatchIndirect(_pools.Args, offset);
    }

    /// <summary>Shared compute pass opened on first use with world addresses pushed once; <see cref="EndCompute"/> closes it.</summary>
    private unsafe ComputePass Bind(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform)
    {
        if (_compute is not { } pass)
        {
            pass = cmd.BeginComputePass([], []);
            ReadOnlySpan<byte> bda = _pools.BdaUniformBytes;
            fixed (byte* p = bda)
                cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
            _compute = pass;
        }
        pass.BindComputePipeline(pipeline);
        cmd.PushComputeUniformData(frameUniform, slot: 0);
        return pass;
    }

    /// <summary>
    /// Closes the shared pass, with one barrier after its last dispatch (<paramref name="always"/>: with no pass open too). Between
    /// dispatches none is recorded here: the device layer puts one before every dispatch once the world's addresses are out.
    /// </summary>
    private void EndCompute(CommandBuffer cmd, bool always = false)
    {
        if (_compute is { } pass)
            cmd.EndComputePass(pass);
        else if (!always)
            return;
        DeviceLayer.Barrier(cmd);
        _compute = null;
    }

    public SpineSnapshot TakeSnapshot(CommandBuffer cmd, SpineClock clock) => SpineSnapshot.Take(device, cmd, _shape, clock, _pools);

    public SpineSnapshot Materialize(SpineSnapshotImage image) => SpineSnapshot.Materialize(device, image, _pools.StageUpload, _pools.StageTextureUpload);

    public string? Restore(SpineSnapshot snapshot, IReadOnlySet<string> filled)
    {
        if (snapshot.PoolBytes > _pools.PoolBytes)
            Growth.EnsureAtLeast(snapshot.PoolBytes);
        _carry?.Detach(_pools);
        retire.Defer(_carry);
        (_carry, _restoring) = (new SpineCarry(snapshot.Shape, snapshot, new SpineSnapshotLease(snapshot, retire.Defer)) { Filled = filled }, _initialised);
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
        _outboxes.Dispose();
        _drawPrep.Dispose();
        _backdrop.Dispose();
        _pipelines.Dispose();
        _pools.Dispose();
    }
}
