using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Has a program read numbers from a uniform block instead of holding them: a world pushes its own, and the program is
/// the same to the driver in every world. The block is an array of <c>uint4</c>, read once at the start of the program.
/// </summary>
internal static class SpirvNumberTable
{
    /// <summary>One number: the id and type it goes by in the program, its first word in the block, and its size.</summary>
    public readonly record struct Number(uint Id, uint Type, int Word, bool Wide);

    /// <summary>The set and binding of the block, and the lines it has.</summary>
    public readonly record struct Block(uint Set, uint Binding, uint Lines);

    private const int OpEntryPoint = 15, OpTypeInt = 21, OpTypeVector = 23, OpTypeArray = 28, OpTypeStruct = 30, OpTypePointer = 32, OpConstant = 43,
        OpVariable = 59, OpLoad = 61, OpAccessChain = 65, OpDecorate = 71, OpMemberDecorate = 72, OpCompositeConstruct = 80, OpBitcast = 124;
    private const uint Uniform = 2, DecorationBlock = 2, ArrayStride = 6, Binding = 33, DescriptorSet = 34, Offset = 35;

    /// <summary>
    /// Declares the block in <paramref name="head"/> (the program up to its function, header included) and returns what
    /// reads <paramref name="numbers"/> from it, for the start of the function.
    /// </summary>
    public static List<uint> Declare(List<uint> head, IReadOnlyList<Number> numbers, Block block)
    {
        uint next = head[3];
        uint Id() => next++;
        var made = new List<uint>();
        uint Found(uint[] operation, int result)
        {
            for (int i = 5; i < head.Count; i += (int)(head[i] >> 16))
                if (Same(head, i, operation, result))
                    return head[i + result];
            for (int i = 0; i < made.Count; i += (int)(made[i] >> 16))
                if (Same(made, i, operation, result))
                    return made[i + result];
            operation[result] = Id();
            made.AddRange(operation);
            return operation[result];
        }

        uint word = Found(Op(OpTypeInt, 0, 32, 0), 1);
        uint Constant(uint value) => Found(Op(OpConstant, word, 0, value), 2);
        uint line = Found(Op(OpTypeVector, 0, word, 4), 1), pair = Found(Op(OpTypeVector, 0, word, 2), 1);
        uint array = Id(), type = Id(), variable = Id();
        made.AddRange(Op(OpTypeArray, array, line, Constant(block.Lines)));
        made.AddRange(Op(OpTypeStruct, type, array));
        uint pointer = Id();
        made.AddRange(Op(OpTypePointer, pointer, Uniform, type));
        made.AddRange(Op(OpVariable, pointer, variable, Uniform));
        uint to = Found(Op(OpTypePointer, 0, Uniform, word), 1);

        var reads = new List<uint>();
        uint Read(int at, uint id)
        {
            uint place = Id();
            reads.AddRange(Op(OpAccessChain, to, place, variable, Constant(0), Constant((uint)at / 4), Constant((uint)at % 4)));
            reads.AddRange(Op(OpLoad, word, id, place));
            return id;
        }
        foreach (Number number in numbers)
        {
            if (!number.Wide)
            {
                Read(number.Word, number.Id);
                continue;
            }
            uint low = Read(number.Word, Id()), high = Read(number.Word + 1, Id()), both = Id();
            reads.AddRange(Op(OpCompositeConstruct, pair, both, low, high));
            reads.AddRange(Op(OpBitcast, number.Type, number.Id, both));
        }

        head.AddRange(made);
        List<uint> said =
        [
            .. Op(OpDecorate, array, ArrayStride, 16), .. Op(OpDecorate, type, DecorationBlock), .. Op(OpMemberDecorate, type, 0, Offset, 0),
            .. Op(OpDecorate, variable, DescriptorSet, block.Set), .. Op(OpDecorate, variable, Binding, block.Binding),
        ];
        for (int i = 5; i < head.Count; i += (int)(head[i] >> 16))
        {
            uint opcode = head[i] & 0xFFFF;
            if (opcode == OpEntryPoint && head[1] >= 0x00010400) // From 1.4 on an entry names every variable it uses.
            {
                int count = (int)(head[i] >> 16);
                head.Insert(i + count, variable);
                head[i] += 1u << 16;
            }
            if (opcode is >= 19 and <= 39) // The first type: what is said of ids comes before.
            {
                head.InsertRange(i, said);
                break;
            }
        }
        head[3] = next;
        return reads;
    }

    private static uint[] Op(int opcode, params uint[] operands) => [(uint)(operands.Length + 1) << 16 | (uint)opcode, .. operands];

    private static bool Same(List<uint> code, int at, uint[] operation, int result)
    {
        if (code[at] != operation[0])
            return false;
        for (int k = 1; k < operation.Length; k++)
            if (k != result && code[at + k] != operation[k])
                return false;
        return true;
    }
}
