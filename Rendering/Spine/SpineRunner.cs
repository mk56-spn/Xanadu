using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Rendering.Spine;

/// <summary>Optional IDE step-cut / watch point for deterministic frame debugging.</summary>
public sealed record DebugStepCut(
    int StopAtStep,
    int WatchStep = -1,
    string? WatchResource = null,
    Action<CommandBuffer, Texture>? OnWatchTarget = null);

/// <summary>
/// Single unified GPU ECS frame runner for the 3-Doll Matryoshka Spine (Docs/xslang/spine.md §5):
/// 0. Drain completed Outboxes
/// 1. Reset 1-frame Bump Arena, flip History slots, upload Inboxes/Scalars/Textures, bind FinalFrame
/// 2. Doll 1 World Systems (with repeat rounds, cached dirty-bit elision, and barriers)
/// 3. Per-Surface / Pass-Epoch GPU Draw Prep + DGC <c>GenerateDraw</c> (Opaque + Ordered) + Backdrop Mip Snapshot
/// 4. Enqueue Outbox readbacks into 4-frame async ring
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
        public uint Round;
        public uint BackdropBindless;
    }

    private readonly SpinePlan _plan = plan;
    private readonly SpinePools _pools = new(device, plan);
    private readonly SpinePipelines _pipelines = new(device, plan);
    private readonly SpineDrawPrep _drawPrep = new(device);
    private readonly SpineReadbackRing _outboxes = new(device, plan.Outboxes);
    private readonly IGpuBridgeBackend _bridge = bridge;

    /// <summary>Executes one full 3-Doll Spine frame.</summary>
    public unsafe void RunFrame(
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

        // 1. Begin frame: reset 1-frame bump arena, flip history slots, upload staged inputs, bind FinalFrame
        _pools.ResetFrameArena(cmd);
        _pools.FlipHistorySlots();
        _pools.UploadStaged(cmd, _bridge.TakeStagedInboxes(), _bridge.TakeStagedScalars(), _bridge.TakeStagedTextures());
        _pools.BindFinalFrame(swapchainTarget, _bridge.FinalFrameSamples);
        _pools.UploadSurfaceTables(cmd);
        _pools.RefreshBdaAddresses();

        var frameUniform = new SpineFrameUniform
        {
            Time = time,
            Dt = dt,
            FrameIndex = (uint)frameIndex,
            EntityCount = Math.Max(1u, _pools.EntityCount),
            ScreenWidth = swapchainTarget.Width,
            ScreenHeight = swapchainTarget.Height,
            Round = 0u,
            BackdropBindless = 0u,
        };

        int stepId = 0;

        // 2. Doll 1: World Systems (Sim, 2D UI, 3D, Dynamic Mesh Gen, Compute Deform, Pixel ops)
        foreach (Doll1Step step in _plan.Doll1Steps)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;
            if (!EvaluateWhen(step.When, _pools.Scalars))
                continue;
            if (step.WritesOnlyCached && !_pools.IsDirty(step.CachedGroupId))
                continue;

            int rounds = step.Repeat is { } rep && int.TryParse(rep.Count.Trim(), out int n) ? Math.Max(1, n) : 1;
            for (int r = 0; r < rounds; r++)
            {
                frameUniform.Round = (uint)r;
                DispatchDoll1(cmd, step, in frameUniform);
                DeviceLayer.Barrier(cmd);
            }

            if (step.WritesOnlyCached)
                _pools.ClearDirty(step.CachedGroupId);
            stepId++;
        }

        // 3. Topo-ordered Surface Passes (Offscreen -> Pass Epochs -> FinalFrame)
        IReadOnlyList<SurfacePassPlan> passes = _pools.BuildActiveSurfacePasses();
        SampleCount sampleCount = _pools.FinalFrameSamples == 4 ? SampleCount.Four : SampleCount.One;

        foreach (SurfacePassPlan pass in passes)
        {
            if (cut is { } c && stepId > c.StopAtStep)
                break;

            // GPU-driven Draw Prep for this Surface & Pass Epoch
            _drawPrep.Dispatch(cmd, _plan, _pools.WorldMetaAddress, frameUniform.EntityCount, targetSurfaceId: pass.SurfaceId, epoch: (uint)pass.Epoch);

            frameUniform.ScreenWidth = pass.ColorTarget.Width;
            frameUniform.ScreenHeight = pass.ColorTarget.Height;
            frameUniform.BackdropBindless = pass.BackdropBindlessIndex;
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

            // Wall #1 Pass Epoch transition: snapshot rendered surface into mipmapped backdrop pyramid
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

        // 4. Enqueue Outbox readbacks into 4-frame async ring
        _outboxes.CopyOutboxes(cmd, _pools.OutboxBuffers, frameIndex);
    }

    private unsafe void ExecuteDrawStreams(
        CommandBuffer cmd,
        RenderPass rp,
        SurfacePassPlan pass,
        SampleCount samples,
        in SpineFrameUniform frameUniform)
    {
        if (_plan.Shaders.Fragments.Count == 0)
            return;

        // Build uniform PipelineSet across all Doll 3 fragments for this target format/sample count
        int fragCount = _plan.Shaders.Fragments.Count;
        var pipelines = new GraphicsPipeline[fragCount];
        Span<ulong> dgcHandles = stackalloc ulong[fragCount];

        for (int i = 0; i < fragCount; i++)
        {
            FragmentShaderEntry frag = _plan.Shaders.Fragments[i];
            pipelines[i] = _pipelines.GetOrCreateGraphics(
                _drawPrep.QuadVertex, geometryId: 0, frag, pass.ColorTarget.Format, samples, pass.DepthTarget?.Format);
            if (DeviceLayer.GeneratedGraphics)
                dgcHandles[i] = DeviceLayer.Pipeline(pipelines[i]);
        }

        rp.BindGraphicsPipeline(pipelines[pass.Epoch == 0 ? 0 : Math.Min(1, fragCount - 1)]);
        cmd.PushVertexUniformData(frameUniform, slot: 0);
        cmd.PushFragmentUniformData(frameUniform, slot: 0);
        ReadOnlySpan<byte> bda = _pools.BdaUniformBytes;
        fixed (byte* p = bda)
        {
            cmd.PushVertexUniformData(p, (uint)bda.Length, ListReach.Slot);
            cmd.PushFragmentUniformData(p, (uint)bda.Length, ListReach.Slot);
        }

        if (DeviceLayer.GeneratedGraphics)
        {
            DeviceLayer.GenerateDraw(cmd, rp, dgcHandles, _drawPrep.OpaqueCommandsAddr, _drawPrep.OpaqueCountAddr, SpineDrawPrep.MaxDraws, mesh: false);
            DeviceLayer.GenerateDraw(cmd, rp, dgcHandles, _drawPrep.OrderedCommandsAddr, _drawPrep.OrderedCountAddr, SpineDrawPrep.MaxDraws, mesh: false);

            int meshCount = _plan.Shaders.Geometry.Count;
            if (meshCount > 0)
            {
                var meshPipelines = new GraphicsPipeline[meshCount];
                Span<ulong> meshHandles = stackalloc ulong[meshCount];
                for (int g = 0; g < meshCount; g++)
                {
                    GeometryShaderEntry geom = _plan.Shaders.Geometry[g];
                    FragmentShaderEntry frag = (geom.EntityComponent is { } ec
                        ? _plan.Shaders.FindFragmentByComponent(ec)
                        : null) ?? _plan.Shaders.Fragments[0];
                    meshPipelines[g] = _pipelines.GetOrCreateGraphics(
                        _pipelines.GetGeometryShader(geom.Id), geometryId: geom.Id + 1, frag, pass.ColorTarget.Format, samples, pass.DepthTarget?.Format);
                    meshHandles[g] = DeviceLayer.Pipeline(meshPipelines[g]);
                }

                rp.BindGraphicsPipeline(meshPipelines[0]);
                cmd.PushVertexUniformData(frameUniform, slot: 0);
                cmd.PushFragmentUniformData(frameUniform, slot: 0);
                fixed (byte* p = bda)
                {
                    cmd.PushVertexUniformData(p, (uint)bda.Length, ListReach.Slot);
                    cmd.PushFragmentUniformData(p, (uint)bda.Length, ListReach.Slot);
                }
                DeviceLayer.GenerateDraw(cmd, rp, meshHandles, _drawPrep.OpaqueMeshCommandsAddr, _drawPrep.OpaqueMeshCountAddr, (uint)meshCount, mesh: true);
                DeviceLayer.GenerateDraw(cmd, rp, meshHandles, _drawPrep.OrderedMeshCommandsAddr, _drawPrep.OrderedMeshCountAddr, (uint)meshCount, mesh: true);
            }
        }
        else
        {
            for (int i = 0; i < fragCount; i++)
            {
                FragmentShaderEntry frag = _plan.Shaders.Fragments[i];
                if ((pass.Epoch == 0 && frag.ReadsBackdrop) || (pass.Epoch > 0 && !frag.ReadsBackdrop))
                    continue;
                rp.BindGraphicsPipeline(pipelines[i]);
                rp.DrawPrimitives(6, frameUniform.EntityCount, 0, 0);
            }
        }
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

    private static bool EvaluateWhen(string? expr, IReadOnlyDictionary<string, byte[]> scalars)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return true;
        string s = expr.Trim();
        bool negate = s.StartsWith('!');
        if (negate) s = s[1..].Trim();
        if (!scalars.TryGetValue(s, out byte[]? bytes) || bytes.Length == 0)
            return !negate;
        bool truthy = bytes.Length >= 4
            ? MemoryMarshal.Read<int>(bytes) != 0
            : bytes[0] != 0;
        return negate ? !truthy : truthy;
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
