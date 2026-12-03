using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Reads a pointer-mode (<see cref="ListReach"/>) SPIR-V module to find which stack lists it touches and how it
/// accesses each (read, write, or both), directly from loads of <c>xanaduLists</c> through <c>OpConvertUToPtr</c>.
/// </summary>
internal static class SpirvListAccess
{
    private const int OpTypeVector = 23, OpTypeArray = 28, OpTypeStruct = 30, OpTypePointer = 32,
        OpConstant = 43, OpFunction = 54, OpFunctionParameter = 55, OpFunctionCall = 57, OpVariable = 59,
        OpLoad = 61, OpStore = 62, OpCopyMemory = 63, OpAccessChain = 65, OpInBoundsAccessChain = 66,
        OpPtrAccessChain = 67, OpDecorate = 71, OpVectorShuffle = 79, OpCompositeConstruct = 80,
        OpCompositeExtract = 81, OpCompositeInsert = 82, OpCopyObject = 83, OpUConvert = 113, OpConvertUToPtr = 120,
        OpBitcast = 124, OpIAdd = 128, OpISub = 130, OpSelect = 169, OpShiftLeftLogical = 196,
        OpBitwiseOr = 197, OpAtomicLoad = 227, OpAtomicStore = 228, OpPhi = 245, OpReturnValue = 254;
    private const int DecorationBinding = 33, DecorationDescriptorSet = 34, StorageFunction = 7;

    /// <summary>
    /// Every list index in <c>0..bufferCount-1</c> the shader loads from <c>xanaduLists</c> (in <paramref name="uniformSet"/>),
    /// in ascending order, and how the shader accesses each list's pointer.
    /// </summary>
    public static (int[] Used, GraphAccess[] Access) Scan(byte[] code, int uniformSet, int bufferCount)
    {
        if (bufferCount == 0 || code.Length < 20)
            return ([], []);
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span("c#: SPIR-V list access scan");

        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        var sets = new Dictionary<uint, uint>();
        var bindings = new Dictionary<uint, uint>();
        var constants = new Dictionary<uint, uint>();
        var vectorElem = new Dictionary<uint, uint>();
        var arrayElem = new Dictionary<uint, uint>();
        var structMembers = new Dictionary<uint, uint[]>();
        var pointee = new Dictionary<uint, uint>();
        var varType = new Dictionary<uint, uint>();
        var parameters = new Dictionary<uint, List<uint>>();
        // Function-local variables (and access chains into them): Slang at -O0 keeps values there, so a store into one
        // is no list write and a load from one no list read; what it holds rides through it instead.
        var locals = new HashSet<uint>();
        var localTypes = new HashSet<uint>();
        uint function = 0;

        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0)
                break;
            switch (opcode)
            {
                case OpDecorate when count >= 4 && words[i + 2] == DecorationDescriptorSet:
                    sets[words[i + 1]] = words[i + 3];
                    break;
                case OpDecorate when count >= 4 && words[i + 2] == DecorationBinding:
                    bindings[words[i + 1]] = words[i + 3];
                    break;
                case OpTypeVector when count >= 4:
                    vectorElem[words[i + 1]] = words[i + 2];
                    break;
                case OpTypeArray when count >= 4:
                    arrayElem[words[i + 1]] = words[i + 2];
                    break;
                case OpTypeStruct when count >= 2:
                    structMembers[words[i + 1]] = words.Slice(i + 2, count - 2).ToArray();
                    break;
                case OpTypePointer when count >= 4:
                    pointee[words[i + 1]] = words[i + 3];
                    if (words[i + 2] == StorageFunction)
                        localTypes.Add(words[i + 1]);
                    break;
                case OpVariable when count >= 4:
                    varType[words[i + 2]] = words[i + 1];
                    if (words[i + 3] == StorageFunction)
                        locals.Add(words[i + 2]);
                    break;
                case OpConstant when count == 4:
                    constants[words[i + 2]] = words[i + 3];
                    break;
                case OpFunction:
                    parameters[function = words[i + 2]] = [];
                    break;
                case OpFunctionParameter:
                    parameters[function].Add(words[i + 2]);
                    if (localTypes.Contains(words[i + 1]))
                        locals.Add(words[i + 2]);
                    break;
            }
            i += count;
        }

        var uniformPtr = new Dictionary<uint, (uint Type, int Slot)>();
        var uniformVal = new Dictionary<uint, (uint Type, int Slot)>();
        foreach ((uint id, uint binding) in bindings)
            if (binding == ListReach.Slot && sets.TryGetValue(id, out uint set) && set == uniformSet
                && varType.TryGetValue(id, out uint ptrT) && pointee.TryGetValue(ptrT, out uint valT))
                uniformPtr[id] = (valT, -1);
        if (uniformPtr.Count == 0)
            return ([], []);

        var addrLists = new Dictionary<uint, HashSet<int>>();
        var ptrTrees = new Dictionary<uint, PtrTree>();
        var touched = new HashSet<int>();
        var access = new GraphAccess[bufferCount];

        PtrTree TreeOf(uint id)
        {
            if (!ptrTrees.TryGetValue(id, out PtrTree? tree))
                ptrTrees[id] = tree = new PtrTree();
            return tree;
        }

        bool AddAddr(uint id, int k)
        {
            if (k < 0 || k >= bufferCount)
                return false;
            if (!addrLists.TryGetValue(id, out HashSet<int>? set))
                addrLists[id] = set = [];
            return set.Add(k);
        }

        bool CopyAddr(uint src, uint dst)
        {
            if (!addrLists.TryGetValue(src, out HashSet<int>? srcSet))
                return false;
            bool grew = false;
            foreach (int k in srcSet)
                grew |= AddAddr(dst, k);
            return grew;
        }

        bool CopyTree(uint src, uint dst) =>
            ptrTrees.TryGetValue(src, out PtrTree? srcTree) && TreeOf(dst).MergeFrom(srcTree);

        bool CopySelf(uint src, uint dst)
        {
            if (!ptrTrees.TryGetValue(src, out PtrTree? srcTree) || srcTree.Self is null)
                return false;
            PtrTree dstTree = TreeOf(dst);
            bool grew = false;
            foreach (int k in srcTree.Self)
                grew |= dstTree.AddSelf(k);
            return grew;
        }

        void Mark(uint ptrId, GraphAccess kind)
        {
            if (ptrTrees.TryGetValue(ptrId, out PtrTree? tree) && tree.Self is not null)
                foreach (int k in tree.Self)
                    access[k] |= kind;
        }

        bool Step(Dictionary<uint, (uint Type, int Slot)> target, uint res, uint type, int slot, ReadOnlySpan<uint> indices, bool ids)
        {
            foreach (uint raw in indices)
            {
                uint idx = raw;
                if (ids && !constants.TryGetValue(raw, out idx))
                    return false;
                if (structMembers.TryGetValue(type, out uint[]? members) && idx < members.Length)
                    type = members[idx];
                else if (arrayElem.TryGetValue(type, out uint elem))
                {
                    slot = (int)idx;
                    type = elem;
                }
                else if (vectorElem.TryGetValue(type, out uint scalar) && slot >= 0)
                {
                    int k = slot * 2 + (idx >= 2 ? 1 : 0);
                    touched.Add(k);
                    return AddAddr(res, k);
                }
                else
                    return false;
            }

            if (target.ContainsKey(res))
                return false;
            target[res] = (type, slot);
            return true;
        }

        uint current = 0;
        for (bool grew = true; grew;)
        {
            grew = false;
            Array.Clear(access);
            for (int i = 5; i < words.Length;)
            {
                int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
                if (count == 0)
                    break;
                switch (opcode)
                {
                    case OpAccessChain or OpInBoundsAccessChain when count >= 5:
                    {
                        uint res = words[i + 2], baseId = words[i + 3];
                        if (locals.Contains(baseId))
                        {
                            grew |= locals.Add(res);
                            // A field of a local is that local's field node itself, so a store through it reaches the whole.
                            PtrTree field = TreeOf(baseId);
                            for (int k = i + 4; k < i + count && constants.TryGetValue(words[k], out uint f); k++)
                                field = field.Field(f);
                            if (!ptrTrees.TryGetValue(res, out PtrTree? had) || !ReferenceEquals(had, field))
                            {
                                if (had is not null)
                                    field.MergeFrom(had);
                                ptrTrees[res] = field;
                                grew = true;
                            }
                        }
                        if (uniformPtr.TryGetValue(baseId, out var u))
                            grew |= Step(uniformPtr, res, u.Type, u.Slot, words.Slice(i + 4, count - 4), ids: true);
                        else if (!locals.Contains(baseId))
                        {
                            // A local struct variable holding List<T> fields: stepping into field f yields that field's subtree.
                            if (ptrTrees.TryGetValue(baseId, out PtrTree? baseTree) && baseTree.Fields is not null
                                && constants.TryGetValue(words[i + 4], out uint f) && baseTree.Fields.TryGetValue(f, out PtrTree? sub))
                                grew |= TreeOf(res).MergeFrom(sub);
                            grew |= CopySelf(baseId, res);
                        }
                        break;
                    }
                    case OpPtrAccessChain when count >= 5:
                        grew |= CopySelf(words[i + 3], words[i + 2]);
                        break;
                    case OpLoad when count >= 4:
                    {
                        uint res = words[i + 2], ptr = words[i + 3];
                        if (uniformPtr.TryGetValue(ptr, out var u))
                        {
                            if (!uniformVal.ContainsKey(res))
                            {
                                uniformVal[res] = u;
                                grew = true;
                            }
                        }
                        else if (addrLists.ContainsKey(ptr))
                            grew |= CopyAddr(ptr, res);
                        else if (locals.Contains(ptr))
                            grew |= CopyTree(ptr, res);
                        else
                        {
                            // Loading a local struct variable copies its pointer-field tree; loading a list pointer reads it.
                            if (ptrTrees.TryGetValue(ptr, out PtrTree? tree))
                            {
                                if (tree.Fields is not null)
                                    grew |= TreeOf(res).MergeFrom(tree);
                                if (tree.Self is not null)
                                    foreach (int k in tree.Self)
                                        access[k] |= GraphAccess.Read;
                            }
                        }
                        break;
                    }
                    case OpStore when count >= 3:
                    {
                        uint ptr = words[i + 1], val = words[i + 2];
                        if (locals.Contains(ptr))
                        {
                            if (uniformVal.TryGetValue(val, out var held) && uniformPtr.TryAdd(ptr, held))
                                grew = true;
                            grew |= CopyAddr(val, ptr);
                        }
                        else
                            Mark(ptr, GraphAccess.Write);
                        // Storing a pointer-bearing struct (e.g. Meshes/Pool) into a local Function variable propagates its tree.
                        if (ptrTrees.TryGetValue(val, out PtrTree? valTree))
                            grew |= TreeOf(ptr).MergeFrom(valTree);
                        break;
                    }
                    case OpCompositeExtract when count >= 5:
                    {
                        uint res = words[i + 2], composite = words[i + 3];
                        if (uniformVal.TryGetValue(composite, out var u))
                            grew |= Step(uniformVal, res, u.Type, u.Slot, words.Slice(i + 4, count - 4), ids: false);
                        else
                        {
                            grew |= CopyAddr(composite, res);
                            if (ptrTrees.TryGetValue(composite, out PtrTree? tree)
                                && tree.Follow(words.Slice(i + 4, count - 4)) is { } child)
                                grew |= TreeOf(res).MergeFrom(child);
                        }
                        break;
                    }
                    case OpCompositeInsert when count >= 6:
                    {
                        uint res = words[i + 2], obj = words[i + 3], composite = words[i + 4];
                        grew |= CopyTree(composite, res);
                        if (ptrTrees.TryGetValue(obj, out PtrTree? objTree))
                        {
                            PtrTree dst = TreeOf(res);
                            for (int f = i + 5; f < i + count; f++)
                                dst = dst.Field(words[f]);
                            grew |= dst.MergeFrom(objTree);
                        }
                        break;
                    }
                    case OpVectorShuffle when count >= 6:
                    {
                        uint res = words[i + 2], v1 = words[i + 3], comp0 = words[i + 5];
                        if (uniformVal.TryGetValue(v1, out var u) && u.Slot >= 0)
                        {
                            int k = u.Slot * 2 + (comp0 >= 2 ? 1 : 0);
                            touched.Add(k);
                            grew |= AddAddr(res, k);
                        }
                        else
                            grew |= CopyAddr(v1, res);
                        break;
                    }
                    case OpCompositeConstruct:
                    {
                        uint res = words[i + 2];
                        for (int k = i + 3; k < i + count; k++)
                        {
                            grew |= CopyAddr(words[k], res);
                            if (ptrTrees.TryGetValue(words[k], out PtrTree? child))
                                grew |= TreeOf(res).Field((uint)(k - (i + 3))).MergeFrom(child);
                        }
                        break;
                    }
                    case OpUConvert or OpShiftLeftLogical or OpBitwiseOr or OpIAdd or OpISub when count >= 4:
                        for (int k = i + 3; k < i + count; k++)
                            grew |= CopyAddr(words[k], words[i + 2]);
                        break;
                    case OpConvertUToPtr when count >= 4:
                        if (addrLists.TryGetValue(words[i + 3], out HashSet<int>? converted))
                        {
                            PtrTree dst = TreeOf(words[i + 2]);
                            foreach (int k in converted)
                                grew |= dst.AddSelf(k);
                        }
                        break;
                    case OpCopyObject or OpBitcast when count >= 4:
                        grew |= CopyAddr(words[i + 3], words[i + 2]);
                        grew |= CopyTree(words[i + 3], words[i + 2]);
                        break;
                    case OpSelect when count >= 6:
                        grew |= CopyAddr(words[i + 4], words[i + 2]);
                        grew |= CopyAddr(words[i + 5], words[i + 2]);
                        grew |= CopyTree(words[i + 4], words[i + 2]);
                        grew |= CopyTree(words[i + 5], words[i + 2]);
                        break;
                    case OpPhi:
                        for (int k = i + 3; k < i + count; k += 2)
                        {
                            grew |= CopyAddr(words[k], words[i + 2]);
                            grew |= CopyTree(words[k], words[i + 2]);
                        }
                        break;
                    case OpFunction:
                        current = words[i + 2];
                        break;
                    case OpReturnValue when count >= 2:
                        // What a function returns is held under its own id, for its calls to pick up (-O0 keeps getters).
                        grew |= CopyAddr(words[i + 1], current);
                        grew |= CopyTree(words[i + 1], current);
                        break;
                    case OpFunctionCall when parameters.TryGetValue(words[i + 3], out List<uint>? called):
                        grew |= CopyAddr(words[i + 3], words[i + 2]);
                        grew |= CopyTree(words[i + 3], words[i + 2]);
                        for (int k = 0; k < called.Count && i + 4 + k < i + count; k++)
                        {
                            grew |= CopyAddr(words[i + 4 + k], called[k]);
                            grew |= CopyTree(words[i + 4 + k], called[k]);
                        }
                        break;
                    case OpAtomicLoad when count >= 4:
                        Mark(words[i + 3], GraphAccess.Read);
                        break;
                    case OpAtomicStore when count >= 2:
                        Mark(words[i + 1], GraphAccess.Write);
                        break;
                    case OpCopyMemory when count >= 3:
                        Mark(words[i + 1], GraphAccess.Write);
                        Mark(words[i + 2], GraphAccess.Read);
                        break;
                    case >= 229 and <= 242 or 318 or 5614 or 5615 or 6035 when count > 3:
                        Mark(words[i + 3], GraphAccess.ReadWrite);
                        break;
                    case 319 when count >= 2:
                        Mark(words[i + 1], GraphAccess.Write);
                        break;
                }

                i += count;
            }
        }

        int[] used = [.. touched.Where(k => k >= 0 && k < bufferCount).Order()];
        return (used, [.. used.Select(k => access[k])]);
    }
}
