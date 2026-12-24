using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Has a program round the same however the driver compiles it. A driver may turn <c>a * b + c</c> into one operation
/// that rounds once instead of twice, and may compile a program again while it runs, choosing otherwise: NVIDIA's does,
/// some seconds in, and a world stepped by it then parts from the same world in another run. Every float operation is
/// marked as one of its own (<c>NoContraction</c>), for programs whose results are kept from step to step.
/// </summary>
public static class SpirvExact
{
    private const int OpFNegate = 127, OpFAdd = 129, OpFSub = 131, OpFMul = 133, OpFDiv = 136, OpFRem = 140, OpFMod = 141,
        OpVectorTimesScalar = 142, OpDot = 148, OpDecorate = 71, OpDecorateString = 5632, OpMemberDecorate = 72, OpTypeVoid = 19;
    private const uint NoContraction = 42;

    /// <summary>The code with every float operation marked.</summary>
    public static byte[] Rounding(byte[] code)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code.AsSpan());
        List<uint> marks = [];
        int place = 0;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0)
                break;
            // The marks stand with the module's others, ahead of its types.
            if (place == 0 && (opcode is OpDecorate or OpMemberDecorate or OpDecorateString or OpTypeVoid))
                place = i;
            if (opcode is OpFNegate or OpFAdd or OpFSub or OpFMul or OpFDiv or OpFRem or OpFMod or (>= OpVectorTimesScalar and <= OpDot))
                marks.AddRange([3u << 16 | OpDecorate, words[i + 2], NoContraction]);
            i += count;
        }

        if (marks.Count == 0 || place == 0)
            return code;
        uint[] made = [.. words[..place], .. marks, .. words[place..]];
        return MemoryMarshal.AsBytes(made.AsSpan()).ToArray();
    }
}
