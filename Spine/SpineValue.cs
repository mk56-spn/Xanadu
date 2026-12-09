using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// A component's value as the GPU lays out its row, written field by field by name (<see cref="ISpineWorld.Value"/>);
/// fields not set stay zero. Send it with <see cref="ISpineWorld.Add(int, SpineValue)"/>.
/// </summary>
public sealed class SpineValue
{
    private readonly IReadOnlyDictionary<string, SpineFieldSlot> _fields;

    internal SpineValue(SpineComponentSlot slot)
    {
        Component = slot.Name;
        _fields = slot.Fields;
        Bytes = new byte[slot.Stride];
    }

    /// <summary>The component this is a value of.</summary>
    public string Component { get; }

    /// <summary>The row's bytes.</summary>
    public byte[] Bytes { get; }

    /// <summary>Whether the component has a field named <paramref name="field"/>.</summary>
    public bool Has(string field) => _fields.ContainsKey(field);

    /// <summary>
    /// Writes <paramref name="value"/> into <paramref name="field"/>. Throws when the component has no such field or the
    /// field is not the value's size.
    /// </summary>
    public SpineValue Set<T>(string field, in T value) where T : unmanaged
    {
        if (!_fields.TryGetValue(field, out SpineFieldSlot at))
            throw new KeyNotFoundException($"Spine component {Component} has no field {field}");
        int size = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        if (size != at.Size)
            throw new System.ArgumentException($"Spine component {Component}.{field} is {at.Size} bytes; a {typeof(T).Name} is {size}");
        MemoryMarshal.Write(Bytes.AsSpan(at.Offset, size), in value);
        return this;
    }
}
