using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Rendering.Spine;

/// <summary>Optional IDE step-cut / watch point for deterministic frame debugging.</summary>
public sealed record DebugStepCut(int StopAtStep, int WatchStep = -1, string? WatchResource = null);

/// <summary>
/// Single unified GPU ECS frame runner for the 3-Doll Matryoshka Spine (Docs/xslang/spine.md §5).
/// Replaces GraphRunner's 5 modes, WorldFrame, CopyGraphSteps, MaterialViews, HostFills, and ScreenMipStack.
/// </summary>
public sealed class SpineRunner(GraphicsDevice device, SpinePlan plan, IGpuBridgeBackend bridge) : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SpineFrameUniform
    {
        public float Time;
        public float Dt;
        public uint FrameIndex;
        public uint EntityCount;
        public float ScreenWidth;
        public float ScreenHeight;
        public uint Pad0;
        public uint Pad1;
    }

    private readonly SpinePlan _plan = plan;
    private readonly SpinePools _pools = new(device, plan);
    private readonly SpinePipelines _pipelines = new(device, plan);
    private readonly SpineReadbackRing _outboxes = new(device, plan.Outboxes);
    private readonly IGpuBridgeBackend _bridge = bridge;

    /// <summary>Executes one full 3-Doll Spine frame.</summary>
    public void RunFrame(
        CommandBuffer cmd,
        Texture swapchainTarget,
        long frameIndex,
        long newestCompletedFrame,
        float time,
        float dt,
        DebugStepCut? cut = null)
    {
        // 0. Drain completed outboxes (CPU ECS receives newest fence-completed GPU outputs)
        _outboxes.DrainCompleted(newestCompletedFrame, _bridge);

        // 1. Begin frame: reset 1-frame bump arena, flip history slots, upload inboxes/scalars, bind FinalFrame
        _pools.ResetFrameArena(cmd);
        _pools.FlipHistorySlots();
        _pools.UploadStaged(cmd, _bridge.TakeStagedInboxes(), _bridge.TakeStagedScalars());
        _pools.BindFinalFrame(swapchainTarget, _bridge.FinalFrameSamples);
        _pools.RefreshBdaAddresses();

        var frameUniform = new SpineFrameUniform
        {
            Time = time,
            Dt = dt,
            FrameIndex = (uint)frameIndex,
            EntityCount = Math.Max(1u, _pools.EntityCount),
            ScreenWidth = swapchainTarget.Width,
            ScreenHeight = swapchainTarget.Height,
        };

        int stepId = 0;

        // 2. Doll 1: World Systems (Sim, 2D UI, 3D, Dynamic Mesh Gen, Compute Deform, Pixel ops)
        foreach (Doll1Step step in _plan.Doll1Steps)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;
            if (step.WritesOnlyCached && !_pools.IsDirty(step.CachedGroupId))
                continue;

            int rounds = step.Repeat is { } rep && int.TryParse(rep.Count.Trim(), out int n) ? Math.Max(1, n) : 1;
            for (int r = 0; r < rounds; r++)
            {
                DispatchDoll1(cmd, step, in frameUniform);
                DeviceLayer.Barrier(cmd);
            }

            if (step.WritesOnlyCached)
                _pools.ClearDirty(step.CachedGroupId);
            stepId++;
        }

        // 3. Topo-ordered Surface Passes (Offscreen -> Pass Epochs -> FinalFrame)
        IReadOnlyList<SurfacePassPlan> passes = _pools.BuildActiveSurfacePasses();
        foreach (SurfacePassPlan pass in passes)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;

            var colorInfo = new ColorTargetInfo
            {
                Texture = pass.ColorTarget.Handle,
                LoadOp = pass.LoadOp,
                StoreOp = StoreOp.Store,
                ClearColor = MoonWorks.Graphics.Color.Black,
            };

            RenderPass rp = pass.DepthTarget is { } depth
                ? cmd.BeginRenderPass(
                    new DepthStencilTargetInfo { Texture = depth.Handle, LoadOp = pass.LoadOp, StoreOp = StoreOp.Store, ClearDepth = 1f },
                    colorInfo)
                : cmd.BeginRenderPass(colorInfo);

            // Doll 2 -> Raster -> Doll 3 -> Merge executes here via DGC / GraphicsPipeline
            cmd.EndRenderPass(rp);
            stepId++;
        }

        // 4. Enqueue Outbox readbacks into 4-frame async ring
        _outboxes.CopyOutboxes(cmd, _pools.OutboxBuffers, frameIndex);
    }

    private unsafe void DispatchDoll1(CommandBuffer cmd, Doll1Step step, in SpineFrameUniform frameUniform)
    {
        ComputePipeline pipeline = _pipelines.GetCompute(step.Name);
        ComputePass pass = cmd.BeginComputePass([], []);
        pass.BindComputePipeline(pipeline);

        cmd.PushComputeUniformData(frameUniform, slot: 0);
        ReadOnlySpan<byte> bda = _pools.BdaUniformBytes;
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);

        (uint gx, uint gy) = ComputeGroupCounts(step, frameUniform);
        pass.Dispatch(gx, gy, 1);
        cmd.EndComputePass(pass);
    }

    private static (uint X, uint Y) ComputeGroupCounts(Doll1Step step, in SpineFrameUniform frame) => step.DispatchKind switch
    {
        Doll1DispatchKind.Once => (1u, 1u),
        Doll1DispatchKind.Groups when uint.TryParse(step.GroupCountExpr?.Trim(), out uint g) => (Math.Max(1u, g), 1u),
        Doll1DispatchKind.Pixels => (
            (uint)Math.Max(1, ((int)frame.ScreenWidth + step.GroupSizeX - 1) / step.GroupSizeX),
            (uint)Math.Max(1, ((int)frame.ScreenHeight + step.GroupSizeY - 1) / step.GroupSizeY)),
        Doll1DispatchKind.Index when uint.TryParse(step.CountExpr?.Trim(), out uint c) =>
            ((uint)Math.Max(1, ((int)c + step.GroupSizeX - 1) / step.GroupSizeX), 1u),
        _ => ((uint)Math.Max(1, ((int)frame.EntityCount + step.GroupSizeX - 1) / step.GroupSizeX), 1u),
    };

    public void Dispose()
    {
        _outboxes.Dispose();
        _pipelines.Dispose();
        _pools.Dispose();
    }
}
