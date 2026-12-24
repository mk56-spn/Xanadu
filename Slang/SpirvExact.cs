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
/// are written out, a division is by the reciprocal, and numbers too small for a float's full precision are zero, for programs
/// whose results are kept from step to step.
/// </summary>
public static class SpirvExact
{
    private const int OpExtension = 10, OpExtInstImport = 11, OpMemoryModel = 14, OpEntryPoint = 15, OpExecutionMode = 16, OpCapability = 17, OpTypeFloat = 22, OpConstant = 43, OpExtInst = 12, OpTypeVoid = 19, OpTypeVector = 23, OpTypeMatrix = 24, OpTypeForwardPointer = 39, OpFunction = 54,
        OpDecorate = 71, OpMemberDecorate = 72, OpCompositeConstruct = 80, OpCompositeExtract = 81, OpFNegate = 127, OpFAdd = 129, OpFSub = 131, OpFMul = 133,
        OpFDiv = 136, OpFRem = 140, OpFMod = 141, OpVectorTimesScalar = 142, OpMatrixTimesScalar = 143, OpVectorTimesMatrix = 144, OpMatrixTimesVector = 145,
        OpDot = 148, OpDecorateString = 5632;
    private const uint DenormFlushToZero = 4465, FlushToZeroMode = 4460, SignedZeroInfNanPreserve = 4466, PreserveMode = 4461, One = 0x3F800000;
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
        private uint _bound = words[3], _maths, _float, _one;
        private int _place, _functions;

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
                if (opcode == OpFunction && !inside)
                    (inside, _functions) = (true, _body.Count);
                Modes(opcode, a);
                Learn(opcode, a);
                if (!inside || !Spelled(opcode, a))
                    _body.AddRange(words.AsSpan(i, count));
                i += count;
            }

            Span<uint> body = CollectionsMarshal.AsSpan(_body);
            uint[] one = _one == 0 ? [] : [4u << 16 | OpConstant, _float, _one, One];
            uint[] made = [.. words.AsSpan(0, 5), .. body[.._place], .. _marks, .. body[_place.._functions], .. one, .. body[_functions..]];
            made[3] = _bound;
            return MemoryMarshal.AsBytes(made.AsSpan()).ToArray();
        }

        /// <summary>Says once, where a module says such things, that the smallest numbers are zero and that zeros keep their sign.</summary>
        private void Modes(int opcode, ReadOnlySpan<uint> a)
        {
            if (opcode == OpCapability && _body.Count == 0)
                foreach (uint capability in new[] { DenormFlushToZero, SignedZeroInfNanPreserve })
                    _body.AddRange([2u << 16 | OpCapability, capability]);
            else if (opcode is OpExtInstImport or OpMemoryModel && !_extended)
            {
                _extended = true;
                byte[] name = new byte[24];
                "SPV_KHR_float_controls"u8.CopyTo(name);
                _body.AddRange([(uint)(1 + name.Length / 4) << 16 | OpExtension, .. MemoryMarshal.Cast<byte, uint>(name.AsSpan())]);
            }
            else if (opcode == OpEntryPoint)
                _entries.Add(a[1]);
            else if (_entries.Count > 0 && opcode != OpExecutionMode)
            {
                foreach (uint entry in _entries)
                    foreach (uint mode in new[] { FlushToZeroMode, PreserveMode })
                        _body.AddRange([4u << 16 | OpExecutionMode, entry, mode, 32]);
                _entries.Clear();
            }
        }

        private bool _extended;
        private readonly List<uint> _entries = [];

        private void Learn(int opcode, ReadOnlySpan<uint> a)
        {
            if (opcode == OpExtInstImport && MemoryMarshal.AsBytes(a[1..]).StartsWith("GLSL.std.450"u8))
                _maths = a[0];
            else if (opcode is >= OpTypeVoid and < OpTypeForwardPointer)
            {
                _types.Add(a[0]);
                if (opcode == OpTypeFloat && a[1] == 32)
                    _float = a[0];
                if (opcode is OpTypeVector or OpTypeMatrix)
                    _parts[a[0]] = (a[1], a[2]);
            }
            else if (a.Length > 1 && _types.Contains(a[0]))
                _typeOf[a[1]] = a[0];
        }

        /// <summary>Marks an operation, or writes out one made of several; false when the instruction stands as it is.</summary>
        private bool Spelled(int opcode, ReadOnlySpan<uint> a)
        {
            if (opcode == OpFDiv && (_parts.TryGetValue(a[0], out (uint Of, uint Count) one) ? one.Of : a[0]) == _float && _float != 0)
                return Divided(a[0], a[1], a[2], a[3]);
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
                    _one = _one == 0 ? _bound++ : _one;
                    uint over = Do(OpFDiv, one.Of, _one, length);
                    uint[] each = new uint[one.Count];
                    for (uint k = 0; k < one.Count; k++)
                        each[k] = Do(OpFMul, one.Of, Part(one.Of, a[0], k), over);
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

        /// <summary>By the reciprocal, which is one instruction: a driver has more than one way to divide.</summary>
        private bool Divided(uint type, uint id, uint a, uint b)
        {
            _one = _one == 0 ? _bound++ : _one;
            if (type == _float)
            {
                Over(type, a, b, id);
                return true;
            }
            uint count = _parts[type].Count;
            uint[] x = Parts(_float, a, count), y = Parts(_float, b, count);
            return Put(type, id, [.. x.Select((part, k) => Over(_float, part, y[k]))]);
        }

        private uint Over(uint type, uint a, uint b, uint? into = null) => a == _one ? Do(OpFDiv, type, _one, b, into) : Do(OpFMul, type, a, Do(OpFDiv, type, _one, b), into);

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
