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
        ComputePipeline[] made = Array.ConvertAll(Wanted(plan), w => w.Make(device));
        (_prepArgsPipeline, _prepPipeline, _sortPipeline) = (made[0], made[1], made[2]);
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

    /// <summary>Draw prep's own pipelines: its args, the prep and the sort.</summary>
    internal static SpinePipelines.Wanted[] Wanted(SpinePlan plan) =>
    [
        new(plan.Runtime.PrepArgs, 1, 1, "spine:prep-args"),
        new(plan.Runtime.Prep, 64, 1, "spine:prep"),
        new(plan.Runtime.Sort, SpinePlan.SortThreads, 1, "spine:sort"),
    ];


    public void Dispose()
    {
        Streams.Dispose();
        QuadVertex.Dispose();
        _sortPipeline.Dispose();
        _prepPipeline.Dispose();
        _prepArgsPipeline.Dispose();
    }
}
