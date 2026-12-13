using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Tells the driver how aligned every load and store through a list pointer really is (<see cref="ListReach"/>). Slang
/// marks them all 4, the most its scalar layout promises for any pointer, so a struct goes through memory a float at a
/// time. A list starts on its buffer, so the offsets along the way say more: a <c>float4</c> sixteen bytes into a 112
/// byte element is 16 aligned, and the driver then moves neighbours together (the canvas's primitives wrote over twice
/// as fast).
/// </summary>
public static class SpirvAlignment
{
    private const int OpTypeInt = 21, OpTypeFloat = 22, OpTypeVector = 23, OpTypeArray = 28, OpTypeRuntimeArray = 29,
        OpTypeStruct = 30, OpTypePointer = 32, OpConstant = 43, OpLoad = 61, OpStore = 62, OpAccessChain = 65,
        OpInBoundsAccessChain = 66, OpPtrAccessChain = 67, OpDecorate = 71, OpMemberDecorate = 72, OpCopyObject = 83,
        OpConvertUToPtr = 120;
    private const int DecorationArrayStride = 6, DecorationOffset = 35, StorageClassPhysicalStorageBuffer = 5349;
    private const uint MemoryAccessAligned = 2;

    /// <summary>What a list's own address is aligned to: a buffer's start, at least this on any device.</summary>
    private const uint Base = 16;

    private sealed class Module
    {
        /// <summary>A scalar's bytes; a vector's or array's element type; a pointer's pointee.</summary>
        public readonly Dictionary<uint, uint> Bytes = [], Element = [], Pointee = [];
        public readonly Dictionary<uint, uint[]> Members = [];
        public readonly Dictionary<uint, uint> Stride = [], Constant = [];
        public readonly Dictionary<(uint Type, uint Member), uint> Offset = [];
        /// <summary>Pointer values: their type, and the alignment known of them.</summary>
        public readonly Dictionary<uint, (uint Type, uint Align)> Pointer = [];
    }

    /// <summary>The code with each access's alignment raised to what its pointer is known to have.</summary>
    public static byte[] Pointers(byte[] code)
    {
        if (code.Length < 20)
            return code;
        byte[] output = (byte[])code.Clone();
        Span<uint> words = MemoryMarshal.Cast<byte, uint>(output.AsSpan());
        var module = new Module();
        bool changed = false;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0)
                break;
            changed |= Read(module, opcode, words.Slice(i + 1, count - 1));
            i += count;
        }

        return changed ? output : code;
    }

    /// <summary>One instruction's <paramref name="a"/>rguments learnt from, or (a load or store) marked.</summary>
    private static bool Read(Module m, int opcode, Span<uint> a)
    {
        switch (opcode)
        {
            case OpTypeInt or OpTypeFloat:
                m.Bytes[a[0]] = a[1] / 8;
                break;
            case OpTypeVector or OpTypeArray or OpTypeRuntimeArray:
                m.Element[a[0]] = a[1];
                break;
            case OpTypeStruct:
                m.Members[a[0]] = a[1..].ToArray();
                break;
            case OpTypePointer when a[1] == StorageClassPhysicalStorageBuffer:
                m.Pointee[a[0]] = a[2];
                break;
            case OpConstant when a.Length == 3:
                m.Constant[a[1]] = a[2];
                break;
            case OpDecorate when a.Length == 3 && a[1] == DecorationArrayStride:
                m.Stride[a[0]] = a[2];
                break;
            case OpMemberDecorate when a.Length == 4 && a[2] == DecorationOffset:
                m.Offset[(a[0], a[1])] = a[3];
                break;
            case OpConvertUToPtr when m.Pointee.ContainsKey(a[0]):
                m.Pointer[a[1]] = (a[0], Base);
                break;
            case OpCopyObject when m.Pointer.TryGetValue(a[2], out var copied):
                m.Pointer[a[1]] = copied;
                break;
            case OpPtrAccessChain when m.Pointer.TryGetValue(a[2], out var from):
                // The step along the list, then into the element.
                uint align = m.Constant.TryGetValue(a[3], out uint element) && element == 0 ? from.Align
                    : m.Stride.TryGetValue(from.Type, out uint stride) ? Within(from.Align, stride) : 4;
                m.Pointer[a[1]] = (a[0], Into(m, m.Pointee[from.Type], align, a[4..]));
                break;
            case OpAccessChain or OpInBoundsAccessChain when m.Pointer.TryGetValue(a[2], out var chained):
                m.Pointer[a[1]] = (a[0], Into(m, m.Pointee[chained.Type], chained.Align, a[3..]));
                break;
            case OpLoad when a.Length >= 5 && m.Pointer.TryGetValue(a[2], out var loaded) && (a[3] & MemoryAccessAligned) != 0:
                if (loaded.Align > a[4]) { a[4] = loaded.Align; return true; }
                break;
            case OpStore when a.Length >= 4 && m.Pointer.TryGetValue(a[0], out var stored) && (a[2] & MemoryAccessAligned) != 0:
                if (stored.Align > a[3]) { a[3] = stored.Align; return true; }
                break;
        }
        return false;
    }

    /// <summary>The alignment left after stepping down into <paramref name="type"/> by each index.</summary>
    private static uint Into(Module m, uint type, uint align, ReadOnlySpan<uint> indices)
    {
        foreach (uint index in indices)
        {
            bool known = m.Constant.TryGetValue(index, out uint at);
            if (m.Members.TryGetValue(type, out uint[]? members))
            {
                if (!known || at >= members.Length || !m.Offset.TryGetValue((type, at), out uint offset))
                    return 4;
                align = Within(align, offset);
                type = members[at];
            }
            else if (m.Element.TryGetValue(type, out uint element))
            {
                // An array steps by its stride; a vector's components by their own size.
                if (!m.Stride.TryGetValue(type, out uint stride) && !m.Bytes.TryGetValue(element, out stride))
                    return 4;
                align = Within(align, known ? at * stride : stride);
                type = element;
            }
            else
                return 4;
        }

        return align;
    }

    /// <summary>What <paramref name="offset"/> bytes past an <paramref name="align"/> aligned address is aligned to.</summary>
    private static uint Within(uint align, uint offset) => offset == 0 ? align : Math.Min(align, offset & (0 - offset));
}
