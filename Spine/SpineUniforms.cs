using System;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// What every program of a world is handed beside its frame: the addresses of the world's buffers and the plan's numbers
/// (<see cref="SpinePlan.Numbers"/>), two uniform blocks, pushed once a pass.
/// </summary>
internal sealed class SpineUniforms(SpinePlan plan)
{
    private readonly byte[] _addresses = new byte[ListReach.BlockBytes(plan.BdaSlotCount)];
    private readonly byte[] _numbers = MemoryMarshal.AsBytes(plan.Numbers.AsSpan()).ToArray();

    /// <summary>The buffers' addresses, by slot.</summary>
    public Span<ulong> Addresses => MemoryMarshal.Cast<byte, ulong>(_addresses.AsSpan());

    public unsafe void PushCompute(CommandBuffer cmd)
    {
        fixed (byte* addresses = _addresses, numbers = _numbers)
        {
            cmd.PushComputeUniformData(addresses, (uint)_addresses.Length, ListReach.Slot);
            cmd.PushComputeUniformData(numbers, (uint)_numbers.Length, SpinePlan.NumbersUniform);
        }
    }

    public unsafe void PushGraphics(CommandBuffer cmd)
    {
        fixed (byte* addresses = _addresses, numbers = _numbers)
        {
            cmd.PushVertexUniformData(addresses, (uint)_addresses.Length, ListReach.Slot);
            cmd.PushFragmentUniformData(addresses, (uint)_addresses.Length, ListReach.Slot);
            cmd.PushVertexUniformData(numbers, (uint)_numbers.Length, SpinePlan.NumbersUniform);
            cmd.PushFragmentUniformData(numbers, (uint)_numbers.Length, SpinePlan.NumbersUniform);
        }
    }
}
