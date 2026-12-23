using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Gives a uniform block that is one array its length. The source declares the longest there may be, so it reads the same
/// whatever the plan; Slang would copy an array of an open length (<see cref="SpirvConstants"/>) whole to read one row.
/// </summary>
internal static class SpirvBlockLength
{
    private const int OpTypeArray = 28, OpTypeStruct = 30, OpTypePointer = 32, OpConstant = 43, OpFunction = 54, OpVariable = 59, OpDecorate = 71;
    private const uint Binding = 33;

    /// <summary><paramref name="code"/> with the array in the block at <paramref name="binding"/> (of any set) <paramref name="length"/> long; as it is when it has no such block.</summary>
    public static byte[] Set(byte[] code, uint binding, uint length)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        var at = new HashSet<uint>();
        var member = new Dictionary<uint, uint>(); // A struct's first member, or what a pointer points at.
        var types = new Dictionary<uint, uint>(); // A constant's type.
        var arrays = new Dictionary<uint, int>();
        int array = -1;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0 || opcode == OpFunction)
                break;
            switch (opcode)
            {
                case OpDecorate when words[i + 2] == Binding && words[i + 3] == binding:
                    at.Add(words[i + 1]);
                    break;
                case OpTypeStruct when count > 2:
                    member[words[i + 1]] = words[i + 2];
                    break;
                case OpTypePointer:
                    member[words[i + 1]] = words[i + 3];
                    break;
                case OpConstant:
                    types[words[i + 2]] = words[i + 1];
                    break;
                case OpTypeArray:
                    arrays[words[i + 1]] = i;
                    break;
                case OpVariable when at.Contains(words[i + 2]) && member.TryGetValue(words[i + 1], out uint block) && member.TryGetValue(block, out uint of):
                    array = arrays.GetValueOrDefault(of, -1);
                    break;
            }
            i += count;
        }
        if (array < 0)
            return code;

        var result = new List<uint>(words.Length + 4);
        result.AddRange(words[..array]);
        result.AddRange([4u << 16 | OpConstant, types[words[array + 3]], words[3], length]);
        result.AddRange(words.Slice(array, 3));
        result.Add(words[3]);
        result.AddRange(words[(array + 4)..]);
        result[3]++;
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(result)).ToArray();
    }
}
