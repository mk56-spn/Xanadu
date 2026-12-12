using System;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// Builds the backdrop pyramid frosted glass reads (<see cref="SpineBackdropCodegen"/>) after a target's first epoch: a
/// dispatch a level, each sized by the GPU in the args table, so a frame with no backdrop reader drawn launches no
/// work. Was a blit and a blit a level, which ran every frame whether glass was drawn or not.
/// </summary>
internal sealed class SpineBackdrop(GraphicsDevice device, SpinePlan plan) : IDisposable
{
    private readonly ComputePipeline _first = Compute(device, plan.Runtime.BackdropFirst, "spine:backdrop-first");
    private readonly ComputePipeline _down = Compute(device, plan.Runtime.BackdropDown, "spine:backdrop-down");
    private readonly uint _argsOffset = (uint)(plan.BackdropArgsIndex * SpinePlan.ArgsStride);

    /// <summary>
    /// Resamples the target (its bindless index in <paramref name="frame"/>) into <paramref name="pyramid"/>'s mip 0, then
    /// each level from the one above: one compute pass with every level bound. The first dispatch waits on everything
    /// before it (the device layer's own barrier); each level after waits only on the dispatch before it.
    /// <paramref name="pyramid"/> holds <see cref="SpineBackdropCodegen.Levels"/> levels.
    /// </summary>
    public unsafe void Build(CommandBuffer cmd, Texture pyramid, SpineRunner.SpineFrameUniform frame, ReadOnlySpan<byte> bda, Buffer args)
    {
        Span<StorageTextureReadWriteBinding> levels = stackalloc StorageTextureReadWriteBinding[SpineBackdropCodegen.Levels];
        for (int m = 0; m < levels.Length; m++)
            levels[m] = new StorageTextureReadWriteBinding(pyramid, (uint)m, 0);
        ComputePass pass = cmd.BeginComputePass(levels, []);
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
        for (uint m = 0; m < SpineBackdropCodegen.Levels; m++)
        {
            if (m < 2)
                pass.BindComputePipeline(m == 0 ? _first : _down);
            if (m > 0)
                DeviceLayer.ComputeBarrier(cmd);
            frame.Round = m;
            cmd.PushComputeUniformData(frame, slot: 0);
            pass.DispatchIndirect(args, _argsOffset + m * SpinePlan.ArgsStride);
            if (m == 0)
                DeviceLayer.AutoSync(cmd, false);
        }
        cmd.EndComputePass(pass);
        DeviceLayer.AutoSync(cmd, true);
    }

    private static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, string name)
    {
        DeviceLayer.Naming(name);
        return ComputePipeline.Create(device, shader.Spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumReadWriteStorageTextures = SpineBackdropCodegen.Levels,
            NumUniformBuffers = 4,
            ThreadCountX = SpineBackdropCodegen.Side,
            ThreadCountY = SpineBackdropCodegen.Side,
            ThreadCountZ = 1,
        });
    }

    public void Dispose()
    {
        _down.Dispose();
        _first.Dispose();
    }
}
