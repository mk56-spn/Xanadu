using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Settles a program's open numbers (specialisation constants) into plain ones. A program is so compiled once for every
/// plan that uses its code and each plan's numbers are written into it afterwards. What is worked out from settled
/// numbers alone is worked out here too, so the program is what it would have been with the numbers in its source.
/// </summary>
internal static class SpirvConstants
{
    private const int OpTypeBool = 20, OpTypeInt = 21, OpConstantTrue = 41, OpConstantFalse = 42, OpConstant = 43, OpConstantComposite = 44, OpSpecConstantTrue = 48,
        OpSpecConstantFalse = 49, OpSpecConstant = 50, OpSpecConstantComposite = 51, OpSpecConstantOp = 52, OpFunction = 54, OpDecorate = 71,
        OpLine = 8, OpTypeArray = 28, OpVariable = 59, OpCompositeConstruct = 80, OpLabel = 248, OpNoLine = 317;
    private const uint SpecId = 1;

    /// <summary>A whole number or truth the program holds, its bits as an unsigned number.</summary>
    private readonly record struct Known(uint Type, ulong Value);

    /// <summary>A whole-number type, or <c>bool</c> (one bit).</summary>
    private readonly record struct Kind(int Bits, bool Signed);

    /// <summary><paramref name="code"/> with each open number set to its value in <paramref name="values"/>, by its number; as it is when it has none.</summary>
    public static byte[] Settle(byte[] code, IReadOnlyDictionary<uint, ulong> values) => Settle(code, values, new Dictionary<uint, int>(), default);

    /// <summary>
    /// The same, but a number in <paramref name="places"/> isn't written in: the program reads it from that word of
    /// <paramref name="table"/> as it starts, and works out there what hangs on it. One that a type's size hangs on is written in.
    /// </summary>
    public static byte[] Settle(byte[] code, IReadOnlyDictionary<uint, ulong> values, IReadOnlyDictionary<uint, int> places, SpirvNumberTable.Block table)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        Dictionary<uint, uint> open = Open(words);
        if (open.Count == 0)
            return code;

        var kinds = new Dictionary<uint, Kind>();
        var known = new Dictionary<uint, Known>();
        var folded = new HashSet<uint>();
        HashSet<uint> sizes = places.Count == 0 ? [] : Sizes(words);
        var read = new List<SpirvNumberTable.Number>();
        var apart = new HashSet<uint>(); // What is known only as the program starts, and what works it out.
        var start = new List<uint>();
        int startAt = -1;
        var head = new List<uint>(words.Length + 256);
        var body = new List<uint>(words.Length);
        head.AddRange(words[..5]);
        bool inBody = false, labelled = false;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            ReadOnlySpan<uint> at = words.Slice(i, count);
            i += count;
            inBody |= opcode == OpFunction;
            if (startAt < 0 && labelled && opcode is not (OpVariable or OpLine or OpNoLine))
                startAt = body.Count;
            labelled |= opcode == OpLabel;
            if (inBody)
            {
                // Worked out from known numbers: a number of the program's instead.
                if (count > 3 && kinds.ContainsKey(at[1]) && Evaluate(opcode, at[1], at[3..], kinds, known) is { } value)
                {
                    folded.Add(at[2]);
                    Write(head, at[1], at[2], value, kinds, known);
                }
                else
                    body.AddRange(at);
                continue;
            }
            switch (opcode)
            {
                case OpDecorate when at[2] == SpecId:
                    break;
                case OpTypeBool:
                    kinds[at[1]] = new Kind(1, false);
                    head.AddRange(at);
                    break;
                case OpTypeInt:
                    kinds[at[1]] = new Kind((int)at[2], at[3] != 0);
                    head.AddRange(at);
                    break;
                case OpConstantTrue or OpConstantFalse:
                    known[at[2]] = new Known(at[1], opcode == OpConstantTrue ? 1u : 0u);
                    head.AddRange(at);
                    break;
                case OpConstant:
                    if (kinds.TryGetValue(at[1], out Kind kind))
                        known[at[2]] = new Known(at[1], Masked(at[3] | (count > 4 ? (ulong)at[4] << 32 : 0), kind.Bits));
                    head.AddRange(at);
                    break;
                case OpSpecConstant when !sizes.Contains(at[2]) && open.TryGetValue(at[2], out uint placed) && places.TryGetValue(placed, out int place):
                    read.Add(new SpirvNumberTable.Number(at[2], at[1], place, Wide: kinds[at[1]].Bits > 32));
                    apart.Add(at[2]);
                    break;
                case OpSpecConstantOp when AnyOf(at[4..], apart):
                    start.AddRange([(uint)(count - 1) << 16 | at[3], at[1], at[2], .. at[4..]]);
                    apart.Add(at[2]);
                    break;
                case OpSpecConstantComposite or OpConstantComposite when AnyOf(at[3..], apart):
                    start.AddRange([(uint)count << 16 | OpCompositeConstruct, .. at[1..]]);
                    apart.Add(at[2]);
                    break;
                case OpSpecConstant:
                    if (!open.TryGetValue(at[2], out uint number) || !values.TryGetValue(number, out ulong given))
                        throw new InvalidOperationException($"The program leaves a number open that its plan doesn't give (SpecId {(open.TryGetValue(at[2], out number) ? number : 0)})");
                    Write(head, at[1], at[2], given, kinds, known);
                    break;
                case OpSpecConstantOp when Evaluate((int)at[3], at[1], at[4..], kinds, known) is { } result:
                    Write(head, at[1], at[2], result, kinds, known);
                    break; // One not worked out here (a vector's) is left to the driver, its numbers settled.
                case OpSpecConstantComposite or OpSpecConstantTrue or OpSpecConstantFalse:
                    int plain = opcode == OpSpecConstantComposite ? OpConstantComposite : opcode == OpSpecConstantTrue ? OpConstantTrue : OpConstantFalse;
                    head.Add((uint)(count << 16 | plain));
                    head.AddRange(at[1..]);
                    break;
                default:
                    head.AddRange(at);
                    break;
            }
        }
        Undecorate(head, folded);
        if (read.Count > 0)
            body.InsertRange(startAt, [.. SpirvNumberTable.Declare(head, read, table), .. start]);
        head.AddRange(body);
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(head)).ToArray();
    }

    private static bool AnyOf(ReadOnlySpan<uint> ids, HashSet<uint> of)
    {
        foreach (uint id in ids)
            if (of.Contains(id))
                return true;
        return false;
    }

    /// <summary>The ids an array's length or a variable's first value hangs on.</summary>
    private static HashSet<uint> Sizes(ReadOnlySpan<uint> words)
    {
        var from = new Dictionary<uint, uint[]>();
        var sizes = new HashSet<uint>();
        void Add(uint id)
        {
            if (sizes.Add(id) && from.TryGetValue(id, out uint[]? operands))
                foreach (uint operand in operands)
                    Add(operand);
        }
        for (int i = 5; i < words.Length && (words[i] & 0xFFFF) != OpFunction;)
        {
            int count = (int)(words[i] >> 16);
            switch ((int)(words[i] & 0xFFFF))
            {
                case OpSpecConstantOp:
                    from[words[i + 2]] = words.Slice(i + 4, count - 4).ToArray();
                    break;
                case OpSpecConstantComposite:
                    from[words[i + 2]] = words.Slice(i + 3, count - 3).ToArray();
                    break;
                case OpTypeArray:
                    Add(words[i + 3]);
                    break;
                case OpVariable when count > 4:
                    Add(words[i + 4]);
                    break;
            }
            i += count;
        }
        return sizes;
    }

    /// <summary>The ids that are open, each with the number its plan names it by.</summary>
    private static Dictionary<uint, uint> Open(ReadOnlySpan<uint> words)
    {
        var open = new Dictionary<uint, uint>();
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0 || opcode == OpFunction)
                break;
            if (opcode == OpDecorate && words[i + 2] == SpecId)
                open[words[i + 1]] = words[i + 3];
            i += count;
        }
        return open;
    }

    /// <summary>Takes away what was said of instructions that are numbers now (that they don't wrap, …).</summary>
    private static void Undecorate(List<uint> head, HashSet<uint> folded)
    {
        int to = 5;
        for (int i = 5; i < head.Count;)
        {
            int count = (int)(head[i] >> 16);
            bool drop = (head[i] & 0xFFFF) == OpDecorate && folded.Contains(head[i + 1]);
            for (int k = 0; k < count && !drop; k++)
                head[to++] = head[i + k];
            i += count;
        }
        head.RemoveRange(to, head.Count - to);
    }

    private static void Write(List<uint> to, uint type, uint id, ulong value, Dictionary<uint, Kind> kinds, Dictionary<uint, Known> known)
    {
        Kind kind = kinds[type];
        value = Masked(value, kind.Bits);
        known[id] = new Known(type, value);
        if (kind.Bits == 1)
        {
            to.AddRange([3u << 16 | (value != 0 ? (uint)OpConstantTrue : OpConstantFalse), type, id]);
            return;
        }
        ulong written = kind.Signed ? (ulong)Signed(value, kind.Bits) : value; // A narrow number fills its word by its sign.
        if (kind.Bits > 32)
            to.AddRange([5u << 16 | OpConstant, type, id, (uint)written, (uint)(written >> 32)]);
        else
            to.AddRange([4u << 16 | OpConstant, type, id, (uint)written]);
    }

    private static ulong Masked(ulong value, int bits) => bits >= 64 ? value : value & ((1ul << bits) - 1);

    private static long Signed(ulong value, int bits) => (long)(value << (64 - bits)) >> (64 - bits);

    /// <summary>What an instruction makes of numbers all known; null when one isn't, or for an instruction not worked out here.</summary>
    private static ulong? Evaluate(int opcode, uint type, ReadOnlySpan<uint> operands, Dictionary<uint, Kind> kinds, Dictionary<uint, Known> known)
    {
        const int most = 3;
        if (opcode is not (>= 113 and <= 114 or 124 or 126 or 128 or 130 or 132 or 134 or 135 or >= 137 and <= 139 or >= 164 and <= 179 or >= 194 and <= 200) || operands.Length > most)
            return null;
        Span<Known> of = stackalloc Known[most];
        for (int k = 0; k < operands.Length; k++)
            if (!known.TryGetValue(operands[k], out of[k]))
                return null;
        int bits = kinds[of[0].Type].Bits;
        ulong a = of[0].Value, b = of[1].Value;
        long sa = Signed(a, bits), sb = operands.Length > 1 ? Signed(b, kinds[of[1].Type].Bits) : 0;
        static ulong Is(bool truth) => truth ? 1u : 0u;
        return opcode switch
        {
            113 => a, // UConvert
            114 => (ulong)sa, // SConvert
            124 when kinds[type].Bits == bits => a, // Bitcast
            126 => (ulong)-sa, // SNegate
            128 => a + b, // IAdd
            130 => a - b, // ISub
            132 => a * b, // IMul
            134 when b != 0 => a / b, // UDiv
            135 when sb is not (0 or -1) => (ulong)(sa / sb), // SDiv
            137 when b != 0 => a % b, // UMod
            138 when sb is not (0 or -1) => (ulong)(sa % sb), // SRem
            139 when sb is not (0 or -1) => (ulong)(((sa % sb) + sb) % sb), // SMod
            164 or 170 => Is(a == b), // LogicalEqual, IEqual
            165 or 171 => Is(a != b), // LogicalNotEqual, INotEqual
            166 => a | b, // LogicalOr
            167 => a & b, // LogicalAnd
            168 => a ^ 1, // LogicalNot
            169 => a != 0 ? b : of[2].Value, // Select
            172 => Is(a > b),
            173 => Is(sa > sb),
            174 => Is(a >= b),
            175 => Is(sa >= sb),
            176 => Is(a < b),
            177 => Is(sa < sb),
            178 => Is(a <= b),
            179 => Is(sa <= sb),
            194 when b < (ulong)bits => a >> (int)b, // ShiftRightLogical
            195 when b < (ulong)bits => (ulong)(sa >> (int)b), // ShiftRightArithmetic
            196 when b < (ulong)bits => a << (int)b, // ShiftLeftLogical
            197 => a | b,
            198 => a ^ b,
            199 => a & b,
            200 => ~a, // Not
            _ => null,
        };
    }
}
