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
    private readonly ComputePipeline _first = Compute(device, plan.Runtime.BackdropFirst, 1, "spine:backdrop-first");
    private readonly ComputePipeline _down = Compute(device, plan.Runtime.BackdropDown, 2, "spine:backdrop-down");
    private readonly uint _argsOffset = (uint)(plan.BackdropArgsIndex * SpinePlan.ArgsStride);

    /// <summary>Copies the target (its bindless index in <paramref name="frame"/>) into <paramref name="pyramid"/>'s mip 0, then each level from the one above.</summary>
    public unsafe void Build<TFrame>(CommandBuffer cmd, Texture pyramid, TFrame frame, ReadOnlySpan<byte> bda, Buffer args)
        where TFrame : unmanaged
    {
        for (uint m = 0; m < pyramid.LevelCount && m < SpineBackdropCodegen.Levels; m++)
        {
            ComputePass pass = m == 0
                ? cmd.BeginComputePass(new StorageTextureReadWriteBinding(pyramid, 0, 0))
                : cmd.BeginComputePass([new StorageTextureReadWriteBinding(pyramid, m - 1, 0), new StorageTextureReadWriteBinding(pyramid, m, 0)], []);
            pass.BindComputePipeline(m == 0 ? _first : _down);
            cmd.PushComputeUniformData(frame, slot: 0);
            fixed (byte* p = bda)
                cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
            pass.DispatchIndirect(args, _argsOffset + m * SpinePlan.ArgsStride);
            cmd.EndComputePass(pass);
        }
    }

    private static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, uint images, string name)
    {
        DeviceLayer.Naming(name);
        return ComputePipeline.Create(device, shader.Spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumReadWriteStorageTextures = images,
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
