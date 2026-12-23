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
    private readonly SpinePipelines _pipelines;
    private readonly uint _prepArgsOffset;

    public SpineDrawPrep(GraphicsDevice device, SpinePlan plan, SpinePipelines pipelines, SpineRetire retire)
    {
        _pipelines = pipelines;
        _prepArgsOffset = (uint)(plan.PrepArgsIndex * SpinePlan.ArgsStride);
        Streams = new SpineDrawStreams(device, plan, retire);
    }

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
        pass.BindComputePipeline(_pipelines.Prep.Args);
        cmd.PushComputeUniformData(frame, slot: 0);
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
        pass.Dispatch(1, 1, 1);
        DeviceLayer.ComputeBarrier(cmd);
        pass.BindComputePipeline(_pipelines.Prep.Rows);
        pass.DispatchIndirect(args, _prepArgsOffset);
        DeviceLayer.ComputeBarrier(cmd);
        pass.BindComputePipeline(_pipelines.Prep.Sort);
        pass.Dispatch(2, 1, 1);
        cmd.EndComputePass(pass);
        DeviceLayer.AutoSync(cmd, true);
    }

    public void Dispose() => Streams.Dispose();
}
