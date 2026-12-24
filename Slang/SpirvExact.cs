using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Has a program round the same however the driver compiles it. A driver may turn <c>a * b + c</c> into one operation
/// that rounds once instead of twice, and may compile a program again while it runs, choosing otherwise: NVIDIA's does,
/// some seconds in, and a world stepped by it then parts from the same world in another run. Every float operation is
/// marked as one of its own (<c>NoContraction</c>), and those made of several (a dot product, a cross product, a length)
/// are written out, for programs whose results are kept from step to step.
/// </summary>
public static class SpirvExact
{
    private const int OpExtInstImport = 11, OpExtInst = 12, OpTypeVoid = 19, OpTypeVector = 23, OpTypeMatrix = 24, OpTypeForwardPointer = 39, OpFunction = 54,
        OpDecorate = 71, OpMemberDecorate = 72, OpCompositeConstruct = 80, OpCompositeExtract = 81, OpFNegate = 127, OpFAdd = 129, OpFSub = 131, OpFMul = 133,
        OpFDiv = 136, OpFRem = 140, OpFMod = 141, OpVectorTimesScalar = 142, OpMatrixTimesScalar = 143, OpVectorTimesMatrix = 144, OpMatrixTimesVector = 145,
        OpDot = 148, OpDecorateString = 5632;
    private const uint NoContraction = 42, Sqrt = 31, Mix = 46, Length = 66, Distance = 67, Cross = 68, Normalize = 69;

    /// <summary>The code with every float operation one of its own.</summary>
    public static byte[] Rounding(byte[] code) => code.Length < 20 ? code : new Writer(MemoryMarshal.Cast<byte, uint>(code.AsSpan()).ToArray()).Write();

    private sealed class Writer(uint[] words)
    {
        private readonly List<uint> _marks = [], _body = [];
        /// <summary>A vector's or matrix's part and how many it has; a value's type.</summary>
        private readonly Dictionary<uint, (uint Of, uint Count)> _parts = [];
        private readonly Dictionary<uint, uint> _typeOf = [];
        private readonly HashSet<uint> _types = [];
        private uint _bound = words[3], _maths;
        private int _place;

        public byte[] Write()
        {
            bool inside = false;
            for (int i = 5; i < words.Length;)
            {
                int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
                if (count == 0)
                    break;
                ReadOnlySpan<uint> a = words.AsSpan(i + 1, count - 1);
                // The marks stand with the module's others, ahead of its types.
                if (_place == 0 && (opcode is OpDecorate or OpMemberDecorate or OpDecorateString or OpTypeVoid))
                    _place = _body.Count;
                inside |= opcode == OpFunction;
                Learn(opcode, a);
                if (!inside || !Spelled(opcode, a))
                    _body.AddRange(words.AsSpan(i, count));
                i += count;
            }

            uint[] made = [.. words.AsSpan(0, 5), .. CollectionsMarshal.AsSpan(_body)[.._place], .. _marks, .. CollectionsMarshal.AsSpan(_body)[_place..]];
            made[3] = _bound;
            return MemoryMarshal.AsBytes(made.AsSpan()).ToArray();
        }

        private void Learn(int opcode, ReadOnlySpan<uint> a)
        {
            if (opcode == OpExtInstImport && MemoryMarshal.AsBytes(a[1..]).StartsWith("GLSL.std.450"u8))
                _maths = a[0];
            else if (opcode is >= OpTypeVoid and < OpTypeForwardPointer)
            {
                _types.Add(a[0]);
                if (opcode is OpTypeVector or OpTypeMatrix)
                    _parts[a[0]] = (a[1], a[2]);
            }
            else if (a.Length > 1 && _types.Contains(a[0]))
                _typeOf[a[1]] = a[0];
        }

        /// <summary>Marks an operation, or writes out one made of several; false when the instruction stands as it is.</summary>
        private bool Spelled(int opcode, ReadOnlySpan<uint> a)
        {
            if (opcode is OpFNegate or OpFAdd or OpFSub or OpFMul or OpFDiv or OpFRem or OpFMod or OpVectorTimesScalar or OpMatrixTimesScalar)
                Mark(a[1]);
            else if (opcode == OpDot)
                return Sum(a[0], Products(a[0], a[2], a[3]), a[1]);
            else if (opcode is OpVectorTimesMatrix or OpMatrixTimesVector)
                return Turned(a[0], a[1], opcode == OpVectorTimesMatrix ? a[2] : a[3], opcode == OpVectorTimesMatrix ? a[3] : a[2], opcode == OpVectorTimesMatrix);
            else if (opcode == OpExtInst && a[2] == _maths)
                return Maths(a[3], a[0], a[1], a[4..]);
            return false;
        }

        private bool Maths(uint what, uint type, uint id, ReadOnlySpan<uint> a)
        {
            switch (what)
            {
                case Length:
                    return Root(type, a[0], id);
                case Distance:
                    return Root(type, Do(OpFSub, _typeOf[a[0]], a[0], a[1]), id);
                case Normalize when _parts.TryGetValue(type, out (uint Of, uint Count) one):
                    uint length = _bound++;
                    Root(one.Of, a[0], length);
                    uint[] each = new uint[one.Count];
                    for (uint k = 0; k < one.Count; k++)
                        each[k] = Do(OpFDiv, one.Of, Part(one.Of, a[0], k), length);
                    return Put(type, id, each);
                case Cross:
                    uint of = _parts[type].Of;
                    uint[] x = Parts(of, a[0], 3), y = Parts(of, a[1], 3), turned = new uint[3];
                    for (int k = 0; k < 3; k++)
                        turned[k] = Do(OpFSub, of, Do(OpFMul, of, x[(k + 1) % 3], y[(k + 2) % 3]), Do(OpFMul, of, x[(k + 2) % 3], y[(k + 1) % 3]));
                    return Put(type, id, turned);
                case Mix: // x - x * a + y * a, which is x at 0 and y at 1.
                    uint from = Do(OpFSub, type, a[0], Do(OpFMul, type, a[0], a[2]));
                    Do(OpFAdd, type, from, Do(OpFMul, type, a[1], a[2]), id);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>A vector by a matrix, each part of the result a sum over the vector's: along a column of the matrix, or across them.</summary>
        private bool Turned(uint type, uint id, uint vector, uint matrix, bool along)
        {
            (uint of, uint count) = _parts[type];
            (uint column, uint columns) = _parts[_typeOf[matrix]];
            uint[] v = Parts(of, vector, along ? _parts[column].Count : columns), made = new uint[count];
            for (uint k = 0; k < count; k++)
            {
                uint at = k;
                uint[] products = [.. v.Select((part, n) => Do(OpFMul, of, part, Part(of, Part(column, matrix, along ? at : (uint)n), along ? (uint)n : at)))];
                Sum(of, products, made[k] = _bound++);
            }
            return Put(type, id, made);
        }

        private bool Root(uint type, uint vector, uint id)
        {
            uint square = _bound++;
            if (_parts.ContainsKey(_typeOf[vector]))
                Sum(type, Products(type, vector, vector), square);
            else
                Do(OpFMul, type, vector, vector, square);
            Op(OpExtInst, type, id, _maths, Sqrt, square);
            return true;
        }

        private uint[] Products(uint type, uint x, uint y)
        {
            uint count = _parts[_typeOf[x]].Count;
            uint[] a = Parts(type, x, count), b = x == y ? a : Parts(type, y, count);
            return [.. a.Select((part, k) => Do(OpFMul, type, part, b[k]))];
        }

        private bool Sum(uint type, uint[] all, uint id)
        {
            uint sum = all[0];
            for (int k = 1; k < all.Length; k++)
                sum = Do(OpFAdd, type, sum, all[k], k == all.Length - 1 ? id : null);
            return true;
        }

        private uint[] Parts(uint type, uint whole, uint count) => [.. Enumerable.Range(0, (int)count).Select(k => Part(type, whole, (uint)k))];

        private uint Part(uint type, uint whole, uint at)
        {
            uint id = _bound++;
            Op(OpCompositeExtract, type, id, whole, at);
            return id;
        }

        private bool Put(uint type, uint id, uint[] parts)
        {
            Op(OpCompositeConstruct, [type, id, .. parts]);
            return true;
        }

        private uint Do(int opcode, uint type, uint a, uint b, uint? into = null)
        {
            uint id = into ?? _bound++;
            Op(opcode, type, id, a, b);
            Mark(id);
            return id;
        }

        private void Op(int opcode, params ReadOnlySpan<uint> a)
        {
            _body.Add((uint)(a.Length + 1) << 16 | (uint)opcode);
            _body.AddRange(a);
            _typeOf[a[1]] = a[0];
        }

        private void Mark(uint id) => _marks.AddRange([3u << 16 | OpDecorate, id, NoContraction]);
    }
}
