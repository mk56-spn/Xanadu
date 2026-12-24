using System.Collections.Generic;
using System.Linq;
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
    private readonly Dictionary<uint, uint> _elements = [];
    private readonly Dictionary<(uint Type, uint Member), uint> _offsets = [];
    private readonly List<(uint Pointer, uint Pointee)> _devicePointersTo = [];
    private readonly HashSet<uint> _whole = [];
    private readonly HashSet<uint> _signed = [];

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
                    if (op == OpTypeInt)
                    {
                        _whole.Add(a[0]);
                        if (a.Length > 2 && a[2] != 0)
                            _signed.Add(a[0]);
                    }
                    break;
                case OpTypeVector or OpTypeMatrix:
                    if (_bytes.TryGetValue(a[1], out uint part))
                        _bytes[a[0]] = part * a[2];
                    if (_whole.Contains(a[1]))
                        _whole.Add(a[0]);
                    if (_signed.Contains(a[1]))
                        _signed.Add(a[0]);
                    break;
                case OpTypeArray:
                    _elements[a[0]] = a[1];
                    if (_whole.Contains(a[1]))
                        _whole.Add(a[0]);
                    if (_signed.Contains(a[1]))
                        _signed.Add(a[0]);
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
    public Dictionary<string, (uint Offset, uint Size)> Members(string prefix) =>
        Pointee(prefix) is { } pointee
            ? MembersOf(pointee).ToDictionary(m => m.Key, m => (m.Value.Offset, m.Value.Size), StringComparer.Ordinal)
            : new Dictionary<string, (uint, uint)>(StringComparer.Ordinal);

    /// <summary>
    /// <see cref="Members"/> of the struct a device-pointer wrapper holds as its first member (a layout probe's
    /// <c>v</c>): a component's fields as its rows lay them out, and whether each holds whole numbers. Empty when the
    /// wrapper holds no struct.
    /// </summary>
    public Dictionary<string, (uint Offset, uint Size, bool Whole, bool Signed)> Wrapped(string prefix) =>
        Pointee(prefix) is { } pointee && _members.TryGetValue(pointee, out uint[]? types) && types.Length > 0
            ? MembersOf(types[0]) : new Dictionary<string, (uint, uint, bool, bool)>(StringComparer.Ordinal);

    /// <summary>
    /// The leaves of the type a device-pointer wrapper holds as its first member (a layout probe's <c>v</c>), flattened:
    /// a struct's members by name, nested structs' as <c>a.b</c>; a type that is no struct (<c>uint</c>, <c>float4</c>)
    /// is one leaf named "". Empty when there is no such wrapper.
    /// </summary>
    public Dictionary<string, (uint Offset, uint Size, bool Whole, bool Signed)> Leaves(string prefix)
    {
        var result = new Dictionary<string, (uint, uint, bool, bool)>(StringComparer.Ordinal);
        if (Pointee(prefix) is not { } wrapper || !_members.TryGetValue(wrapper, out uint[]? outer) || outer.Length == 0)
            return result;
        Leaf(outer[0], "", 0, result, 0);
        return result;
    }

    private void Leaf(uint type, string name, uint at, Dictionary<string, (uint, uint, bool, bool)> into, int depth)
    {
        if (!_members.TryGetValue(type, out uint[]? types) || depth > 6)
        {
            uint lane = _elements.TryGetValue(type, out uint element) ? element : type;
            into[name] = (at, _bytes.GetValueOrDefault(type), _whole.Contains(lane), _signed.Contains(lane));
            return;
        }
        for (uint m = 0; m < types.Length; m++)
            if (_memberNames.TryGetValue((type, m), out string? member) && _offsets.TryGetValue((type, m), out uint offset))
                Leaf(types[m], name.Length == 0 ? member : $"{name}.{member}", at + offset, into, depth + 1);
    }

    /// <summary>
    /// <see cref="Members"/> of the struct a member of a wrapped struct holds (a relation row's <c>value</c>):
    /// the fields of the struct the wrapper's first member's member <paramref name="member"/> has. Empty when there is
    /// no such member or it holds no struct.
    /// </summary>
    public Dictionary<string, (uint Offset, uint Size, bool Whole, bool Signed)> WrappedMember(string prefix, string member)
    {
        var result = new Dictionary<string, (uint, uint, bool, bool)>(StringComparer.Ordinal);
        if (Pointee(prefix) is not { } wrapper || !_members.TryGetValue(wrapper, out uint[]? outer) || outer.Length == 0
            || !_members.TryGetValue(outer[0], out uint[]? row))
            return result;
        for (uint m = 0; m < row.Length; m++)
            if (_memberNames.TryGetValue((outer[0], m), out string? name) && name == member)
                return MembersOf(row[m]);
        return result;
    }

    /// <summary>
    /// The struct a device pointer points at, named <paramref name="prefix"/> and then what Slang adds (<c>_natural</c>,
    /// <c>_0</c>). A probe's name starts no other's (<see cref="SpineAbi.Probe"/>).
    /// </summary>
    private uint? Pointee(string prefix)
    {
        foreach ((uint _, uint pointee) in _devicePointersTo)
            if (_names.TryGetValue(pointee, out string? name) && name.StartsWith(prefix, StringComparison.Ordinal))
                return pointee;
        return null;
    }

    private Dictionary<string, (uint Offset, uint Size, bool Whole, bool Signed)> MembersOf(uint type)
    {
        var result = new Dictionary<string, (uint, uint, bool, bool)>(StringComparer.Ordinal);
        if (!_members.TryGetValue(type, out uint[]? types))
            return result;
        for (uint m = 0; m < types.Length; m++)
            if (_memberNames.TryGetValue((type, m), out string? member) && _offsets.TryGetValue((type, m), out uint offset))
            {
                uint held = Unwrapped(types[m]);
                result[member] = (offset, _bytes.GetValueOrDefault(held), _whole.Contains(held), _signed.Contains(held));
            }
        return result;
    }

    /// <summary>The array Slang puts into a struct of its own, where a struct has one as a member; any other type as it is.</summary>
    private uint Unwrapped(uint type) => _members.TryGetValue(type, out uint[]? types) && types.Length == 1 && _elements.ContainsKey(types[0]) ? types[0] : type;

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
