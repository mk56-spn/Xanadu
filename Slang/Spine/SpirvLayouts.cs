using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The layouts a module's device-address pointers really use, read from its SPIR-V (Slang's pointers use its scalar
/// layout; reflection of a structured buffer reports another): every PhysicalStorageBuffer pointer's
/// <c>ArrayStride</c> by its pointee's name, and every struct's member offsets and sizes by member name.
/// </summary>
internal sealed class SpirvLayouts
{
    private const int OpName = 5, OpMemberName = 6, OpTypeInt = 21, OpTypeFloat = 22, OpTypeVector = 23, OpTypeMatrix = 24,
        OpTypeArray = 28, OpTypeStruct = 30, OpTypePointer = 32, OpConstant = 43, OpDecorate = 71, OpMemberDecorate = 72;
    private const int DecorationArrayStride = 6, DecorationOffset = 35, StorageClassPhysicalStorageBuffer = 5349;

    private readonly Dictionary<uint, string> _names = [];
    private readonly Dictionary<(uint Type, uint Member), string> _memberNames = [];
    private readonly Dictionary<uint, uint> _bytes = [], _arrayStride = [], _constants = [];
    private readonly Dictionary<uint, uint[]> _members = [];
    private readonly Dictionary<(uint Type, uint Member), uint> _offsets = [];
    private readonly List<(uint Pointer, uint Pointee)> _devicePointersTo = [];

    private SpirvLayouts(byte[] code)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        for (int at = 5; at < words.Length;)
        {
            int count = (int)(words[at] >> 16);
            int op = (int)(words[at] & 0xFFFF);
            if (count == 0 || at + count > words.Length)
                break;
            ReadOnlySpan<uint> a = words.Slice(at + 1, count - 1);
            switch (op)
            {
                case OpName:
                    _names[a[0]] = Literal(a[1..]);
                    break;
                case OpMemberName:
                    _memberNames[(a[0], a[1])] = Literal(a[2..]);
                    break;
                case OpTypeInt or OpTypeFloat:
                    _bytes[a[0]] = a[1] / 8;
                    break;
                case OpTypeVector or OpTypeMatrix:
                    if (_bytes.TryGetValue(a[1], out uint part))
                        _bytes[a[0]] = part * a[2];
                    break;
                case OpTypeArray:
                    if (_constants.TryGetValue(a[2], out uint length))
                        _bytes[a[0]] = length * (_arrayStride.TryGetValue(a[0], out uint s) ? s : _bytes.GetValueOrDefault(a[1]));
                    break;
                case OpTypeStruct:
                    _members[a[0]] = a[1..].ToArray();
                    break;
                case OpTypePointer when a[1] == StorageClassPhysicalStorageBuffer:
                    _devicePointersTo.Add((a[0], a[2]));
                    break;
                case OpConstant when a.Length >= 3:
                    _constants[a[1]] = a[2];
                    break;
                case OpDecorate when a.Length == 3 && a[1] == DecorationArrayStride:
                    _arrayStride[a[0]] = a[2];
                    break;
                case OpMemberDecorate when a.Length == 4 && a[2] == DecorationOffset:
                    _offsets[(a[0], a[1])] = a[3];
                    break;
            }

            at += count;
        }
    }

    public static SpirvLayouts Read(byte[] spirv) => new(spirv);

    /// <summary>The stride of device pointers to the struct whose name starts with <paramref name="prefix"/>; 0 when none.</summary>
    public uint PointerStride(string prefix)
    {
        foreach ((uint pointer, uint pointee) in _devicePointersTo)
            if (_names.TryGetValue(pointee, out string? name) && name.StartsWith(prefix, StringComparison.Ordinal)
                && _arrayStride.TryGetValue(pointer, out uint stride))
                return stride;
        return 0;
    }

    /// <summary>
    /// Each member's offset and size in the device-pointer struct whose name starts with <paramref name="prefix"/>, by
    /// member name; empty when there is none.
    /// </summary>
    public Dictionary<string, (uint Offset, uint Size)> Members(string prefix)
    {
        var result = new Dictionary<string, (uint, uint)>(StringComparer.Ordinal);
        foreach ((uint _, uint pointee) in _devicePointersTo)
        {
            if (!_names.TryGetValue(pointee, out string? name) || !name.StartsWith(prefix, StringComparison.Ordinal)
                || !_members.TryGetValue(pointee, out uint[]? types))
                continue;
            for (uint m = 0; m < types.Length; m++)
                if (_memberNames.TryGetValue((pointee, m), out string? member) && _offsets.TryGetValue((pointee, m), out uint offset))
                    result[member] = (offset, _bytes.GetValueOrDefault(types[m]));
            return result;
        }

        return result;
    }

    private static string Literal(ReadOnlySpan<uint> words)
    {
        var sb = new StringBuilder();
        foreach (uint word in words)
            for (int b = 0; b < 4; b++)
            {
                char c = (char)((word >> (8 * b)) & 0xFF);
                if (c == '\0')
                    return sb.ToString();
                sb.Append(c);
            }

        return sb.ToString();
    }
}
