using System;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;
using Shader = MoonWorks.Graphics.Shader;

using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// GPU-driven draw preparation (Docs/xslang/spine.md §1): owns the command streams (<see cref="SpineDrawStreams"/>) and runs the plan's
/// generated prep and sort passes (<see cref="SpineRuntimeShaders"/>), which walk live entities aiming at a pass's
/// target, bucket opaque and ordered draws, split Pass Epochs and put the ordered stream in draw order.
/// </summary>
internal sealed class SpineDrawPrep : IDisposable
{
    private readonly ComputePipeline _prepArgsPipeline;
    private readonly ComputePipeline _prepPipeline;
    private readonly ComputePipeline _sortPipeline;
    private readonly uint _prepArgsOffset;

    public SpineDrawPrep(GraphicsDevice device, SpinePlan plan, SpineRetire retire)
    {
        (_prepArgsPipeline, _prepPipeline, _sortPipeline) = Pipelines(device, plan);
        _prepArgsOffset = (uint)(plan.PrepArgsIndex * SpinePlan.ArgsStride);
        QuadVertex = Shader.Create(device, plan.Runtime.QuadVertex.Spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = ShaderStage.Vertex,
            NumUniformBuffers = 4,
        });
        Streams = new SpineDrawStreams(device, plan, retire);
    }

    public Shader QuadVertex { get; }

    /// <summary>What prep fills and the passes draw.</summary>
    public SpineDrawStreams Streams { get; }

    /// <summary>
    /// Empties the streams, then prep over its query's rows (the GPU writes how many into <paramref name="args"/>) and the
    /// ordered sort, for the target and epoch in <paramref name="frame"/>.
    /// </summary>
    public unsafe void Dispatch<TFrame>(CommandBuffer cmd, in TFrame frame, ReadOnlySpan<byte> bda, Buffer args) where TFrame : unmanaged
    {
        // What drew last reads the streams prep-args empties: everything before it finishes first. Inside, each step
        // waits on the last one's dispatch alone; the pass that draws after waits on the sort by the device's own sync.
        DeviceLayer.Barrier(cmd);
        DeviceLayer.AutoSync(cmd, false);
        ComputePass pass = cmd.BeginComputePass([], []);
        pass.BindComputePipeline(_prepArgsPipeline);
        cmd.PushComputeUniformData(frame, slot: 0);
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
        pass.Dispatch(1, 1, 1);
        DeviceLayer.ComputeBarrier(cmd);
        pass.BindComputePipeline(_prepPipeline);
        pass.DispatchIndirect(args, _prepArgsOffset);
        DeviceLayer.ComputeBarrier(cmd);
        pass.BindComputePipeline(_sortPipeline);
        pass.Dispatch(2, 1, 1);
        cmd.EndComputePass(pass);
        DeviceLayer.AutoSync(cmd, true);
    }

    private static (ComputePipeline Args, ComputePipeline Prep, ComputePipeline Sort) Pipelines(GraphicsDevice device, SpinePlan plan) => (
        Compute(device, plan.Runtime.PrepArgs, 1, "spine:prep-args"),
        Compute(device, plan.Runtime.Prep, 64, "spine:prep"),
        Compute(device, plan.Runtime.Sort, SpinePlan.SortThreads, "spine:sort"));

    /// <summary>Makes draw prep's pipelines and lets them go, the driver keeping what it built (<see cref="SpinePipelineCache.Warm"/>).</summary>
    public static void Warm(GraphicsDevice device, SpinePlan plan)
    {
        (ComputePipeline args, ComputePipeline prep, ComputePipeline sort) = Pipelines(device, plan);
        args.Dispose();
        prep.Dispose();
        sort.Dispose();
    }

    private static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, int threads, string name) =>
        SpinePipelineCache.Compute(device, shader, new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumUniformBuffers = 4,
            ThreadCountX = (uint)threads,
            ThreadCountY = 1,
            ThreadCountZ = 1,
        }, name);

    public void Dispose()
    {
        Streams.Dispose();
        QuadVertex.Dispose();
        _sortPipeline.Dispose();
        _prepPipeline.Dispose();
        _prepArgsPipeline.Dispose();
    }
}
