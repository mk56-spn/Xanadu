using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>
/// One task payload a module. Slang gives a mesh draw's task and mesh entry points a TaskPayloadWorkgroupEXT variable
/// each, which SPIR-V allows (one an entry point), but NVIDIA's driver hands the mesh stage the module's first one: the
/// mesh read its own, never written, and every copy came out 0. Both entry points are made to use the first.
/// </summary>
internal static class SpirvPayload
{
    private const uint TaskPayloadWorkgroup = 5402;

    private const int OpName = 5, OpMemberName = 6, OpEntryPoint = 15, OpVariable = 59, OpLoad = 61, OpStore = 62,
        OpCopyMemory = 63, OpAccessChain = 65, OpInBoundsAccessChain = 66, OpPtrAccessChain = 67, OpDecorate = 71,
        OpEmitMeshTasks = 5294;

    /// <summary>The code with every task payload variable after the first folded into the first.</summary>
    public static byte[] One(byte[] code)
    {
        uint[] words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(code).ToArray();
        uint kept = 0;
        HashSet<uint> folded = [];
        Walk(words, (at, count, op) =>
        {
            if (op != OpVariable || count < 4 || words[at + 3] != TaskPayloadWorkgroup)
                return;
            if (kept == 0)
                kept = words[at + 2];
            else
                folded.Add(words[at + 2]);
        });
        if (folded.Count == 0)
            return code;

        List<uint> written = [.. words[..5]];
        Walk(words, (at, count, op) =>
        {
            Span<uint> instruction = words.AsSpan(at, count);
            bool names = op is OpName or OpMemberName or OpDecorate;
            if ((op == OpVariable && folded.Contains(instruction[2])) || (names && folded.Contains(instruction[1])))
                return;
            if (op == OpEntryPoint)
            {
                written.AddRange(EntryPoint(instruction, kept, folded));
                return;
            }
            // Where a pointer operand sits: the base of an access chain or load, the target of a store, both of a copy,
            // the payload of an emit.
            foreach (int slot in Pointers(op))
                if (slot < count && folded.Contains(instruction[slot]))
                    instruction[slot] = kept;
            written.AddRange(instruction);
        });
        return System.Runtime.InteropServices.MemoryMarshal.AsBytes(written.ToArray().AsSpan()).ToArray();
    }

    private static int[] Pointers(int op) => op switch
    {
        OpLoad or OpAccessChain or OpInBoundsAccessChain or OpPtrAccessChain => [3],
        OpStore => [1],
        OpCopyMemory => [1, 2],
        OpEmitMeshTasks => [4],
        _ => [],
    };

    /// <summary>An entry point with the folded variables swapped for the kept one in its interface, listed once.</summary>
    private static uint[] EntryPoint(ReadOnlySpan<uint> instruction, uint kept, HashSet<uint> folded)
    {
        int name = 3;
        while (name < instruction.Length && (instruction[name++] >> 24) != 0) { }
        List<uint> interfaceIds = [];
        foreach (uint id in instruction[name..])
        {
            uint used = folded.Contains(id) ? kept : id;
            if (!interfaceIds.Contains(used))
                interfaceIds.Add(used);
        }
        uint[] head = instruction[..name].ToArray();
        head[0] = ((uint)(name + interfaceIds.Count) << 16) | OpEntryPoint;
        return [.. head, .. interfaceIds];
    }

    private static void Walk(uint[] words, Action<int, int, int> each)
    {
        for (int at = 5; at < words.Length;)
        {
            int count = (int)(words[at] >> 16);
            if (count == 0)
                break;
            each(at, count, (int)(words[at] & 0xFFFF));
            at += count;
        }
    }
}
