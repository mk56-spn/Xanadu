using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Xanadu.Slang;

/// <summary>
/// Keeps a driver from writing a loop out once a turn. NVIDIA's does that with every loop whose count it can work out,
/// whatever the loop's <c>[loop]</c> says: a program that writes a few words of text became 260 KB of machine code and
/// took it three quarters of a second. So a count is compared with something it can't know (the count, plus the top bit
/// of a uniform number that never gets that large).
/// </summary>
internal static class SpirvLoopCounts
{
    private const int OpMemberName = 6, OpTypeInt = 21, OpTypePointer = 32, OpLine = 8, OpNoLine = 317, OpConstant = 43, OpFunction = 54, OpFunctionEnd = 56,
        OpFunctionParameter = 55, OpVariable = 59, OpLoad = 61, OpStore = 62, OpAccessChain = 65, OpDecorate = 71, OpBitcast = 124, OpIAdd = 128,
        OpUGreaterThan = 172, OpSLessThanEqual = 179, OpShiftRightLogical = 194, OpPhi = 245, OpLoopMerge = 246, OpLabel = 248;
    private const uint Uniform = 2, Binding = 33, DescriptorSet = 34, TopBit = 31;

    /// <summary>Loops of this many turns and more: shorter ones cost little written out, and may run faster so.</summary>
    private const uint Least = 9;

    /// <summary>
    /// The code with its loops' counts hidden behind the <c>uint</c> <paramref name="member"/> of the uniform block at
    /// (<paramref name="set"/>, <paramref name="binding"/>), which must stay below 2^31; unchanged when it reads no such block.
    /// </summary>
    public static byte[] Hide(byte[] code, uint set, uint binding, string member)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        if (words.Length < 5 || Find(words, set, binding, member) is not { } block)
            return code;

        var result = new List<uint>(words.Length + 256);
        result.AddRange(words[..5]);
        uint ids = words[3];
        bool changed = false;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0)
                return code;
            if (opcode != OpFunction)
            {
                result.AddRange(words.Slice(i, count));
                i += count;
                continue;
            }

            int end = i;
            while ((words[end] & 0xFFFF) != OpFunctionEnd)
                end += (int)(words[end] >> 16);
            ReadOnlySpan<uint> function = words[i..(end + 1)];
            changed |= Rewrite(function, block, result, ref ids, first: !changed);
            i = end + 1;
        }

        if (!changed)
            return code;
        result[3] = ids;
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(result)).ToArray();
    }

    /// <summary>The uniform, the types and the member that reach the number in it, and the module's integer constants.</summary>
    private sealed record Block(uint Variable, uint Uint, uint Pointer, uint Member, Dictionary<uint, (uint Type, uint Value)> Constants)
    {
        /// <summary>The ids of the constants the module gets: the member's index and <see cref="TopBit"/>.</summary>
        public uint Index, Shift;
    }

    private static Block? Find(ReadOnlySpan<uint> words, uint set, uint binding, string member)
    {
        var bindings = new Dictionary<uint, uint>();
        var sets = new Dictionary<uint, uint>();
        var members = new Dictionary<uint, uint>();
        var integers = new HashSet<uint>();
        var pointee = new Dictionary<uint, uint>();
        var variables = new List<(uint Id, uint Type)>();
        var constants = new Dictionary<uint, (uint Type, uint Value)>();
        uint unsigned = 0, pointer = 0;
        for (int i = 5; i < words.Length && (words[i] & 0xFFFF) != OpFunction;)
        {
            int count = (int)(words[i] >> 16);
            if (count == 0)
                return null;
            ReadOnlySpan<uint> at = words.Slice(i, count);
            switch (at[0] & 0xFFFF)
            {
                case OpMemberName when Text(at[3..]) == member:
                    members[at[1]] = at[2];
                    break;
                case OpDecorate when count == 4 && at[2] == Binding:
                    bindings[at[1]] = at[3];
                    break;
                case OpDecorate when count == 4 && at[2] == DescriptorSet:
                    sets[at[1]] = at[3];
                    break;
                case OpTypeInt when at[2] == 32:
                    integers.Add(at[1]);
                    if (at[3] == 0)
                        unsigned = at[1];
                    break;
                case OpTypePointer when at[2] == Uniform:
                    pointee[at[1]] = at[3];
                    if (at[3] == unsigned && unsigned != 0)
                        pointer = at[1];
                    break;
                case OpConstant when count == 4 && integers.Contains(at[1]):
                    constants[at[2]] = (at[1], at[3]);
                    break;
                case OpVariable when at[3] == Uniform:
                    variables.Add((at[2], at[1]));
                    break;
            }
            i += count;
        }

        if (unsigned == 0 || pointer == 0)
            return null;
        foreach ((uint id, uint type) in variables)
        {
            if (sets.GetValueOrDefault(id, uint.MaxValue) != set || bindings.GetValueOrDefault(id, uint.MaxValue) != binding
                || !pointee.TryGetValue(type, out uint block) || !members.TryGetValue(block, out uint index))
                continue;
            return new Block(id, unsigned, pointer, index, constants);
        }

        return null;
    }

    /// <summary>One function into <paramref name="result"/>, its loops' counts hidden; false when it has none to hide.</summary>
    private static bool Rewrite(ReadOnlySpan<uint> function, Block block, List<uint> result, ref uint ids, bool first)
    {
        HashSet<uint> counters = Counters(function, block);
        // The comparisons of a counter with a constant, each constant's hidden twin, and where the entry block's variables end.
        var hidden = new Dictionary<uint, uint>();
        var compared = new Dictionary<int, uint>();
        int start = -1;
        for (int i = 0; i < function.Length; i += (int)(function[i] >> 16))
        {
            int opcode = (int)(function[i] & 0xFFFF);
            if (start < 0 && opcode is not (OpFunction or OpFunctionParameter or OpLabel or OpVariable or OpLine or OpNoLine))
                start = i;
            if (opcode is < OpUGreaterThan or > OpSLessThanEqual)
                continue;
            int at = counters.Contains(function[i + 3]) ? 4 : counters.Contains(function[i + 4]) ? 3 : 0;
            if (at == 0 || !block.Constants.TryGetValue(function[i + at], out (uint Type, uint Value) turns) || turns.Value is < Least or > ushort.MaxValue)
                continue;
            if (!hidden.TryGetValue(function[i + at], out uint twin))
                hidden[function[i + at]] = twin = ids++;
            compared[i + at] = twin;
        }

        if (hidden.Count == 0)
        {
            result.AddRange(function);
            return false;
        }

        if (first)
            Constants(block, result, ref ids);
        result.AddRange(function[..start]);
        uint chain = ids++, value = ids++, zero = ids++, signed = 0;
        Add(result, OpAccessChain, block.Pointer, chain, block.Variable, block.Index);
        Add(result, OpLoad, block.Uint, value, chain);
        Add(result, OpShiftRightLogical, block.Uint, zero, value, block.Shift);
        foreach ((uint constant, uint twin) in hidden)
        {
            uint type = block.Constants[constant].Type;
            if (type != block.Uint && signed == 0)
                Add(result, OpBitcast, type, signed = ids++, zero);
            Add(result, OpIAdd, type, twin, constant, type == block.Uint ? zero : signed);
        }

        for (int i = start; i < function.Length; i++)
            result.Add(compared.TryGetValue(i, out uint twin) ? twin : function[i]);
        return true;
    }

    /// <summary>The values that count a loop's turns: read from a variable the function steps by a constant, or a loop's own phi.</summary>
    private static HashSet<uint> Counters(ReadOnlySpan<uint> function, Block block)
    {
        var loaded = new Dictionary<uint, uint>();
        var stepped = new Dictionary<uint, uint>();
        var variables = new HashSet<uint>();
        var counters = new HashSet<uint>();
        var phis = new List<uint>();
        for (int i = 0; i < function.Length; i += (int)(function[i] >> 16))
        {
            switch (function[i] & 0xFFFF)
            {
                case OpLoad:
                    loaded[function[i + 2]] = function[i + 3];
                    break;
                case OpIAdd when block.Constants.ContainsKey(function[i + 4]) && loaded.TryGetValue(function[i + 3], out uint from):
                    stepped[function[i + 2]] = from;
                    break;
                case OpStore when stepped.TryGetValue(function[i + 2], out uint of) && of == function[i + 1]:
                    variables.Add(of);
                    break;
                case OpLabel:
                    phis.Clear();
                    break;
                case OpPhi:
                    phis.Add(function[i + 2]);
                    break;
                case OpLoopMerge:
                    counters.UnionWith(phis);
                    break;
            }
        }

        foreach ((uint value, uint variable) in loaded)
            if (variables.Contains(variable))
                counters.Add(value);
        return counters;
    }

    /// <summary>The constants the hidden zero needs, before the module's first function.</summary>
    private static void Constants(Block block, List<uint> result, ref uint ids)
    {
        (block.Index, block.Shift) = (ids++, ids++);
        Add(result, OpConstant, block.Uint, block.Index, block.Member);
        Add(result, OpConstant, block.Uint, block.Shift, TopBit);
    }

    private static void Add(List<uint> result, int opcode, params ReadOnlySpan<uint> operands)
    {
        result.Add(((uint)(operands.Length + 1) << 16) | (uint)opcode);
        result.AddRange(operands);
    }

    private static string Text(ReadOnlySpan<uint> words)
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(words);
        int end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
