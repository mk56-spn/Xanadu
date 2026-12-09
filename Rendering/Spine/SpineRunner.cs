using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Rendering.Spine;

/// <summary>Optional IDE step-cut / watch point for deterministic frame debugging.</summary>
public sealed record DebugStepCut(
    int StopAtStep,
    int WatchStep = -1,
    string? WatchResource = null,
    Action<CommandBuffer, Texture>? OnWatchTarget = null);

/// <summary>
/// Single unified GPU ECS frame runner for the 3-Doll Matryoshka Spine (Docs/xslang/spine.md §5, §8):
/// 0. Drain completed Outboxes
/// 1. Init the world once; reset the 1-frame arena, flip History, upload inboxes/counts/scalars/textures, bind FinalFrame
/// 2. Doll 1 systems in order, each round dispatched direct or indirect from its GPU-written args (never decided on the CPU)
/// 3. Per-Surface / Pass-Epoch GPU draw prep + DGC <c>GenerateDraw</c> (Opaque + Ordered) + Backdrop Mip Snapshot
/// 4. Enqueue Outbox readbacks into the 4-frame async ring
/// </summary>
public sealed class SpineRunner(GraphicsDevice device, SpinePlan plan, IGpuBridgeBackend bridge) : IDisposable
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

    /// <summary>Executes one full 3-Doll Spine frame.</summary>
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
        if (_outboxes.DrainCompleted(newestCompletedFrame, _bridge) is { } errors && SpineWorldFullException.From(_plan, errors) is { } full)
            throw full;
        if (_bridge.CpuEntities > _plan.CpuEntities)
            throw SpineWorldFullException.Cpu(_plan, _bridge.CpuEntities);

        _pools.BindFinalFrame(swapchainTarget, _bridge.FinalFrameSamples);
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

        if (!_initialised)
        {
            _initialised = true;
            Dispatch(cmd, _pipelines.Init, in frameUniform, checked((uint)((_plan.InitThreads + 63) / 64)), 1u);
        }

        _pools.ResetFrameArena(cmd);
        _pools.FlipHistorySlots();
        _pools.Stage(_bridge, _bridge.TakeStagedInboxes(), _bridge.TakeStagedScalars(), _bridge.TakeStagedTextures());
        _pools.StageSurfaceTables();
        _pools.Flush(cmd);
        DeviceLayer.Barrier(cmd);

        int stepId = 0;
        foreach (Doll1Step step in _plan.Doll1Steps)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;
            frameUniform.Step = (uint)step.Index;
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

            // A step owns its CommandBuffer: what it recorded plays back before the next step reads (spine.md §10.8 item 1).
            if (step.Records)
                PlayBack(cmd, in frameUniform);

            stepId++;
        }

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

            RenderPass rp = pass.DepthTarget is { } depth
                ? cmd.BeginRenderPass(
                    new DepthStencilTargetInfo { Texture = depth.Handle, LoadOp = pass.LoadOp, StoreOp = StoreOp.Store, ClearDepth = 1f },
                    colorInfo)
                : cmd.BeginRenderPass(colorInfo);

            ExecuteDrawStreams(cmd, rp, pass, sampleCount, in frameUniform);
            cmd.EndRenderPass(rp);

            if (pass.IsOffscreen)
            {
                DeviceLayer.BindlessReady(cmd, pass.ColorTarget, storage: false);
                DeviceLayer.Barrier(cmd);
            }

            // Wall #1 Pass Epoch transition: snapshot the rendered surface into the backdrop pyramid.
            if (pass.TriggersBackdropSnapshot && pass.BackdropMipTarget is { } mipTarget)
            {
                cmd.Blit(pass.ColorTarget, mipTarget, Filter.Linear);
                BuildBackdropMipChain(cmd, mipTarget);
                DeviceLayer.Barrier(cmd);
            }

            if (cut is { } watch && watch.WatchStep == stepId)
                watch.OnWatchTarget?.Invoke(cmd, pass.ColorTarget);

            stepId++;
        }

        _outboxes.CopyOutboxes(cmd, _pools.WorldMeta, _pools.OutboxBuffers, frameIndex);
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
        int fragCount = Math.Min(_plan.Shaders.Fragments.Count, SpinePlan.MaxShaders);
        if (fragCount == 0 || !DeviceLayer.GeneratedGraphics)
            return;

        // Pipeline Source * fragments + fragment, as DrawPrep numbers them: source 0 the quad, then each corner system.
        int sources = 1 + _plan.Shaders.Corners.Count;
        var pipelines = new GraphicsPipeline[sources * fragCount];
        Span<ulong> dgcHandles = stackalloc ulong[pipelines.Length];
        for (int v = 0; v < sources; v++)
        {
            Shader vertex = v == 0 ? _drawPrep.QuadVertex : _pipelines.GetCornerShader(v);
            for (int f = 0; f < fragCount; f++)
            {
                int i = v * fragCount + f;
                pipelines[i] = _pipelines.GetOrCreateGraphics(
                    vertex, geometryId: -v, _plan.Shaders.Fragments[f], pass.ColorTarget.Format, samples, pass.DepthTarget?.Format);
                dgcHandles[i] = DeviceLayer.Pipeline(pipelines[i]);
            }
        }

        rp.BindGraphicsPipeline(pipelines[0]);
        PushGraphicsUniforms(cmd, in frameUniform);
        DeviceLayer.GenerateDraw(cmd, rp, dgcHandles, DeviceLayer.Address(_drawPrep.OpaqueCommands), _drawPrep.OpaqueCountAddr, SpinePlan.MaxDraws, mesh: false);
        DeviceLayer.GenerateDraw(cmd, rp, dgcHandles, DeviceLayer.Address(_drawPrep.OrderedCommands), _drawPrep.OrderedCountAddr, SpinePlan.MaxDraws, mesh: false);

        int meshCount = Math.Min(_plan.Shaders.Geometry.Count, SpinePlan.MaxShaders);
        if (meshCount == 0)
            return;

        var meshPipelines = new GraphicsPipeline[meshCount];
        Span<ulong> meshHandles = stackalloc ulong[meshCount];
        for (int g = 0; g < meshCount; g++)
        {
            GeometryShaderEntry geom = _plan.Shaders.Geometry[g];
            FragmentShaderEntry frag = (geom.EntityComponent is { } ec ? _plan.Shaders.FindFragmentByComponent(ec) : null)
                ?? _plan.Shaders.Fragments[0];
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
        ComputePass pass = Begin(cmd, pipeline, in frameUniform);
        if (x > 0 && y > 0)
            pass.Dispatch(x, y, 1);
        cmd.EndComputePass(pass);
        DeviceLayer.Barrier(cmd);
    }

    /// <summary>Friflo's <c>CommandBuffer.Playback</c>: every playback pass in order, sized by the GPU (spine.md §10.5).</summary>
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
        ComputePass pass = Begin(cmd, pipeline, in frameUniform);
        pass.DispatchIndirect(_pools.Args, offset);
        cmd.EndComputePass(pass);
        DeviceLayer.Barrier(cmd);
    }

    private unsafe ComputePass Begin(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform)
    {
        ComputePass pass = cmd.BeginComputePass([], []);
        pass.BindComputePipeline(pipeline);
        cmd.PushComputeUniformData(frameUniform, slot: 0);
        ReadOnlySpan<byte> bda = _pools.BdaUniformBytes;
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
        return pass;
    }

    internal static void BuildBackdropMipChain(CommandBuffer cmd, Texture mipTarget)
    {
        uint w = mipTarget.Width;
        uint h = mipTarget.Height;
        for (uint m = 0; m + 1 < mipTarget.LevelCount; m++)
        {
            uint nw = Math.Max(1u, w >> 1);
            uint nh = Math.Max(1u, h >> 1);
            cmd.Blit(new BlitInfo
            {
                Source = new BlitRegion { Texture = mipTarget.Handle, MipLevel = m, W = w, H = h },
                Destination = new BlitRegion { Texture = mipTarget.Handle, MipLevel = m + 1, W = nw, H = nh },
                Filter = Filter.Linear,
            });
            w = nw;
            h = nh;
        }
    }

    public void Dispose()
    {
        _outboxes.Dispose();
        _drawPrep.Dispose();
        _pipelines.Dispose();
        _pools.Dispose();
    }
}
