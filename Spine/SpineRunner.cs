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
internal sealed class SpineRunner(GraphicsDevice device, SpinePlan plan, IGpuBridgeBackend bridge, SpineCarry? carry = null) : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SpineFrameUniform
    {
        public float Time;
        public float Dt;
        public uint FrameIndex;
        public uint CpuEnd;
        public float ScreenWidth;
        public float ScreenHeight;
        public uint Round;
        public uint BackdropBindless;
        public uint Target;
        public uint Epoch;
        public uint Step;
        public float Beat;
    }

    private readonly SpinePlan _plan = plan;
    private readonly SpinePools _pools = new(device, plan);
    private readonly SpinePipelines _pipelines = new(device, plan);
    private readonly SpineDrawPrep _drawPrep = new(device, plan);
    private readonly SpineReadbackRing _outboxes = new(device, plan.Outboxes);
    private readonly IGpuBridgeBackend _bridge = bridge;
    // Every kind's name by kind, components then tags: fixed for the plan, so a viewer rebuilds its names only on a swap.
    private readonly string[] _kinds =
        [.. plan.Components.OrderBy(c => c.Kind).Select(c => c.Name), .. plan.Tags.OrderBy(t => t.Kind).Select(t => t.Name)];
    private bool _initialised;
    private bool _restoring;
    private SpineCarry? _carry = carry;
    private ComputePass? _compute;

    /// <summary>Executes one full 3-Doll Spine frame.</summary>
    /// <summary>How full the world's caps were, a few frames back; null before the first frame came back.</summary>
    public SpineWorldGauges? Gauges { get; private set; }

    public void RunFrame(
        CommandBuffer cmd,
        Texture swapchainTarget,
        long frameIndex,
        long newestCompletedFrame,
        float time,
        float dt,
        float beat,
        DebugStepCut? cut = null,
        bool over = false)
    {
        if (_outboxes.DrainCompleted(newestCompletedFrame, _bridge) is { } header)
        {
            Gauges = SpineWorldGauges.Read(_plan.World, header);
            if (SpineWorldFullException.From(_plan, header.AsSpan(0, SpineWorldLayout.ErrorWords)) is { } full)
                throw full;
        }
        _pools.Buffers.Drain(newestCompletedFrame, _bridge);
        if (_bridge.CpuEntities > _plan.CpuEntities)
            throw SpineWorldFullException.Cpu(_plan, _bridge.CpuEntities);

        _pools.BindFinalFrame(swapchainTarget, _bridge.FinalFrameSamples);
        // Staging can swap an inbox for a bigger buffer, so the addresses are read after it: this frame's passes read the
        // buffer this frame's rows go into, never the last one with this frame's count.
        _pools.Stage(_bridge, _bridge.TakeStagedInboxes(), _bridge.TakeStagedScalars(), _bridge.TakeStagedTextures());
        _pools.Buffers.Stage(_bridge.TakeStagedBuffers());
        _pools.StageSurfaceTables();
        if (_carry is { } carrying)
            _pools.CarryTable = carrying.Table(device, _plan);
        _pools.RefreshBdaAddresses(_drawPrep);
        var frameUniform = new SpineFrameUniform
        {
            Time = time,
            Dt = dt,
            Beat = beat,
            FrameIndex = (uint)frameIndex,
            CpuEnd = (uint)_bridge.CpuEntities,
            ScreenWidth = swapchainTarget.Width,
            ScreenHeight = swapchainTarget.Height,
        };

        if (!_initialised || _restoring)
        {
            // A snapshot put back starts from a cleared world as a new plan does, but keeps the scalars the CPU set.
            SpineFrameUniform init = frameUniform with { Step = _restoring ? SpineCarryCodegen.KeepScalars : 0u };
            _initialised = true;
            _restoring = false;
            Dispatch(cmd, _pipelines.Init, in init, checked((uint)((_plan.InitThreads + 63) / 64)), 1u);
            EndCompute(cmd);
        }

        _pools.ResetFrameArena(cmd);
        _pools.FlipHistorySlots();
        _pools.Flush(cmd);
        DeviceLayer.Barrier(cmd);
        if (_carry is { } kept)
            Carry(cmd, kept, in frameUniform);

        int stepId = 0;
        foreach (Doll1Step step in _plan.Doll1Steps)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;
            frameUniform.Step = (uint)step.Index;
            using (cmd.Scope(step.Name))
            for (int r = 0; r < step.Rounds; r++)
            {
                frameUniform.Round = (uint)r;
                if (step.Args is not null)
                {
                    Dispatch(cmd, _pipelines.GetArgs(step.Name), in frameUniform, 1u, 1u);
                    DispatchIndirect(cmd, _pipelines.GetCompute(step.Name), in frameUniform, (uint)(step.Index * SpinePlan.ArgsStride));
                }
                else
                    Dispatch(cmd, _pipelines.GetCompute(step.Name), in frameUniform, step.DirectX, step.DirectY);
            }

            // A step owns its CommandBuffer: what it recorded plays back before the next step reads.
            if (step.Records)
            {
                using var _ = cmd.Scope("playback");
                PlayBack(cmd, in frameUniform);
            }

            stepId++;
        }

        EndCompute(cmd);
        frameUniform.Round = 0u;
        IReadOnlyList<SurfacePassPlan> passes = _pools.BuildActiveSurfacePasses(over);
        SampleCount sampleCount = _pools.FinalFrameSamples == 4 ? SampleCount.Four : SampleCount.One;
        foreach (SurfacePassPlan pass in passes)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;

            frameUniform.Target = pass.SurfaceId;
            frameUniform.Epoch = (uint)pass.Epoch;
            frameUniform.ScreenWidth = pass.ColorTarget.Width;
            frameUniform.ScreenHeight = pass.ColorTarget.Height;
            frameUniform.BackdropBindless = pass.BackdropBindlessIndex;
            using (cmd.Scope("draw prep"))
                _drawPrep.Dispatch(cmd, in frameUniform, _pools.BdaUniformBytes, _pools.Args);

            if (pass.BackdropMipTarget is not null && pass.Epoch > 0)
                DeviceLayer.BindlessReady(cmd, pass.BackdropMipTarget, storage: false);

            var colorInfo = new ColorTargetInfo
            {
                Texture = pass.ColorTarget.Handle,
                LoadOp = pass.LoadOp,
                StoreOp = StoreOp.Store,
                ClearColor = pass.IsOffscreen ? new MoonWorks.Graphics.Color(0, 0, 0, 0) : MoonWorks.Graphics.Color.Black,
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
                cmd.Blit(pass.ColorTarget, mipTarget, Filter.Linear);
                MipChain.Build(cmd, mipTarget);
                DeviceLayer.Barrier(cmd);
            }

            if (cut is { } watch && watch.WatchStep == stepId)
                watch.OnWatchTarget?.Invoke(cmd, pass.ColorTarget);

            stepId++;
        }

        _outboxes.CopyOutboxes(cmd, _pools.WorldMeta, _pools.OutboxBuffers, frameIndex);
        _pools.Buffers.Copy(cmd, _bridge.TakeAskedBuffers(), frameIndex);
    }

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

    private unsafe void ExecuteDrawStreams(CommandBuffer cmd, RenderPass rp, SurfacePassPlan pass, SampleCount samples, in SpineFrameUniform frameUniform)
    {
        IReadOnlyList<SpinePair> pairs = _plan.Shaders.Pairs;
        if (pairs.Count == 0 || !DeviceLayer.GeneratedGraphics)
            return;

        // A pipeline a pair, as draw prep numbers them: the source (0 the quad, then each corner system) with the look.
        var pipelines = new GraphicsPipeline[pairs.Count];
        Span<ulong> dgcHandles = stackalloc ulong[pipelines.Length];
        for (int i = 0; i < pairs.Count; i++)
        {
            (int v, int f) = pairs[i];
            Shader vertex = v == 0 ? _drawPrep.QuadVertex : _pipelines.GetCornerShader(v);
            pipelines[i] = _pipelines.GetOrCreateGraphics(
                vertex, geometryId: -v, _plan.Shaders.Fragments[f], pass.ColorTarget.Format, samples, pass.DepthTarget?.Format);
            dgcHandles[i] = DeviceLayer.Pipeline(pipelines[i]);
        }

        rp.BindGraphicsPipeline(pipelines[0]);
        PushGraphicsUniforms(cmd, in frameUniform);
        DeviceLayer.GenerateDraw(cmd, rp, dgcHandles, DeviceLayer.Address(_drawPrep.OpaqueCommands), _drawPrep.OpaqueCountAddr, SpinePlan.MaxDraws, mesh: false);
        DeviceLayer.GenerateDraw(cmd, rp, dgcHandles, DeviceLayer.Address(_drawPrep.OrderedCommands), _drawPrep.OrderedCountAddr, SpinePlan.MaxDraws, mesh: false);

        int meshCount = _plan.Shaders.Geometry.Count;
        if (meshCount == 0)
            return;

        var meshPipelines = new GraphicsPipeline[meshCount];
        Span<ulong> meshHandles = stackalloc ulong[meshCount];
        for (int g = 0; g < meshCount; g++)
        {
            GeometryShaderEntry geom = _plan.Shaders.Geometry[g];
            FragmentShaderEntry frag = _plan.Shaders.Fragments[geom.Fragment];
            meshPipelines[g] = _pipelines.GetOrCreateGraphics(
                _pipelines.GetGeometryShader(geom.Id), geometryId: geom.Id + 1, frag, pass.ColorTarget.Format, samples, pass.DepthTarget?.Format);
            meshHandles[g] = DeviceLayer.Pipeline(meshPipelines[g]);
        }

        rp.BindGraphicsPipeline(meshPipelines[0]);
        PushGraphicsUniforms(cmd, in frameUniform);
        DeviceLayer.GenerateDraw(cmd, rp, meshHandles, DeviceLayer.Address(_drawPrep.OpaqueMeshCommands), _drawPrep.OpaqueMeshCountAddr, (uint)meshCount, mesh: true);
        DeviceLayer.GenerateDraw(cmd, rp, meshHandles, DeviceLayer.Address(_drawPrep.OrderedMeshCommands), _drawPrep.OrderedMeshCountAddr, (uint)meshCount, mesh: true);
    }

    private unsafe void PushGraphicsUniforms(CommandBuffer cmd, in SpineFrameUniform frameUniform)
    {
        cmd.PushVertexUniformData(frameUniform, slot: 0);
        cmd.PushFragmentUniformData(frameUniform, slot: 0);
        ReadOnlySpan<byte> bda = _pools.BdaUniformBytes;
        fixed (byte* p = bda)
        {
            cmd.PushVertexUniformData(p, (uint)bda.Length, ListReach.Slot);
            cmd.PushFragmentUniformData(p, (uint)bda.Length, ListReach.Slot);
        }
    }

    private unsafe void Dispatch(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform, uint x, uint y)
    {
        ComputePass pass = Bind(cmd, pipeline, in frameUniform);
        if (x > 0 && y > 0)
            pass.Dispatch(x, y, 1);
    }

    /// <summary>Friflo's <c>CommandBuffer.Playback</c>: every playback pass in order, sized by the GPU.</summary>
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
            PlayBack(cmd, in frameUniform);
            EndCompute(cmd);
        }
        kept.Release(_pools);
    }

    private void PlayBack(CommandBuffer cmd, in SpineFrameUniform frameUniform)
    {
        for (int i = 0; i < _plan.Playback.Count; i++)
        {
            if (_plan.Playback[i].ArgsIndex(_plan) is { } args)
                DispatchIndirect(cmd, _pipelines.Playback[i], in frameUniform, (uint)(args * SpinePlan.ArgsStride));
            else
                Dispatch(cmd, _pipelines.Playback[i], in frameUniform, 1u, 1u);
        }
    }

    private unsafe void DispatchIndirect(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform, uint offset)
    {
        ComputePass pass = Bind(cmd, pipeline, in frameUniform);
        pass.DispatchIndirect(_pools.Args, offset);
    }

    /// <summary>
    /// The compute pass the recording steps share, opened on first use with the world's addresses pushed once: a pass,
    /// a push of both blocks and a barrier of our own a dispatch cost more than an empty step's work. Each dispatch pushes only the frame
    /// uniform (its step and round). <see cref="EndCompute"/> closes it before anything else records.
    /// </summary>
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
    /// Closes the shared pass, with one barrier after its last dispatch. Between dispatches none is recorded here: the
    /// device layer puts one before every dispatch once the world's addresses are out, as they always are here.
    /// </summary>
    private void EndCompute(CommandBuffer cmd)
    {
        if (_compute is not { } pass)
            return;
        cmd.EndComputePass(pass);
        DeviceLayer.Barrier(cmd);
        _compute = null;
    }

    /// <summary>
    /// What a plan loaded after this one keeps of its world (<see cref="SpineCarry"/>): this world, or, when this one has
    /// not run a frame yet, what it was going to keep itself. Hands this runner's disposal to the carry.
    /// </summary>
    /// <summary>A copy of this world as the last frame left it, recorded into <paramref name="cmd"/> before this frame's work.</summary>
    public SpineSnapshot Snapshot(CommandBuffer cmd) => SpineSnapshot.Take(device, cmd, _plan, _pools);

    /// <summary>Puts <paramref name="snapshot"/> back on the next frame, by the carry (by name when it came from another plan).</summary>
    public void Restore(SpineSnapshot snapshot)
    {
        _carry?.Release(_pools);
        _carry = new SpineCarry(snapshot.Plan, snapshot, null);
        _restoring = _initialised;
    }

    public SpineCarry? TakeCarry()
    {
        if (_initialised)
            return new SpineCarry(_plan, _pools, this);
        SpineCarry? pending = _carry;
        _carry = null;
        return pending;
    }

    public void Dispose()
    {
        _carry?.Release(_pools);
        _carry = null;
        _outboxes.Dispose();
        _drawPrep.Dispose();
        _pipelines.Dispose();
        _pools.Dispose();
    }
}
