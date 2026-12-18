using System;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// The runner's shared compute pass: opened on a frame's first dispatch with the world's addresses pushed once, every
/// step, playback and pass of the frame dispatched in it, closed by <see cref="End"/>.
/// </summary>
internal sealed class SpineComputePass(SpinePools pools, SpinePipelines pipelines)
{
    private ComputePass? _compute;

    public void Dispatch(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform, uint x, uint y)
    {
        ComputePass pass = Bind(cmd, pipeline, in frameUniform);
        if (x > 0 && y > 0)
            pass.Dispatch(x, y, 1);
    }

    public void DispatchIndirect(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform, uint offset) =>
        Bind(cmd, pipeline, in frameUniform).DispatchIndirect(pools.Args, offset);

    /// <summary>Friflo's <c>CommandBuffer.Playback</c>: one dispatch, every phase in one workgroup (SpinePlaybackCodegen).</summary>
    public void PlayBack(CommandBuffer cmd, in SpineFrameUniform frameUniform) =>
        Dispatch(cmd, pipelines.Playback, in frameUniform, 1u, 1u);

    /// <summary>
    /// Closes the shared pass, with one barrier after its last dispatch (<paramref name="always"/>: with no pass open too). Between
    /// dispatches none is recorded here: the device layer puts one before every dispatch once the world's addresses are out.
    /// </summary>
    public void End(CommandBuffer cmd, bool always = false)
    {
        if (_compute is { } pass)
            cmd.EndComputePass(pass);
        else if (!always)
            return;
        DeviceLayer.Barrier(cmd);
        _compute = null;
    }

    private unsafe ComputePass Bind(CommandBuffer cmd, ComputePipeline pipeline, in SpineFrameUniform frameUniform)
    {
        if (_compute is not { } pass)
        {
            pass = cmd.BeginComputePass([], []);
            ReadOnlySpan<byte> bda = pools.BdaUniformBytes;
            fixed (byte* p = bda)
                cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
            _compute = pass;
        }
        pass.BindComputePipeline(pipeline);
        cmd.PushComputeUniformData(frameUniform, slot: 0);
        return pass;
    }
}
