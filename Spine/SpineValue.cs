using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// A component's value as the GPU lays out its row, written field by field by name (<see cref="ISpineWorld.Value"/>).
/// Send it with <see cref="ISpineWorld.Add(int, SpineValue)"/>: only the fields set are written, so the rest keep what
/// the entity's row holds, or the component's defaults when it is new.
/// </summary>
public sealed class SpineValue
{
    private readonly IReadOnlyDictionary<string, SpineFieldSlot> _fields;

    internal SpineValue(SpineComponentSlot slot)
    {
        Component = slot.Name;
        _fields = slot.Fields;
        Bytes = new byte[slot.Stride];
        Mask = new uint[(slot.Stride / 4 + 31) / 32];
    }

    /// <summary>The component this is a value of.</summary>
    public string Component { get; }

    /// <summary>The row's bytes.</summary>
    public byte[] Bytes { get; }

    /// <summary>Which of the row's words were set, a bit a word.</summary>
    internal uint[] Mask { get; }

    /// <summary>Where the component's field named <paramref name="field"/> sits; false when it has none.</summary>
    public bool TryField(string field, out SpineFieldSlot at) => _fields.TryGetValue(field, out at);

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
        for (int word = at.Offset / 4; word < (at.Offset + size + 3) / 4; word++)
            Mask[word >> 5] |= 1u << (word & 31);
        return this;
    }

    /// <summary>
    /// Writes as many of <paramref name="value"/>'s channels as <paramref name="field"/> holds, keeping its type: a
    /// float field keeps the float's bits, and a whole-number field rounds explicitly to its signed or unsigned range
    /// (NaN writes 0). Throws when there is no such field or it holds more than four.
    /// </summary>
    public SpineValue SetChannels(string field, System.Numerics.Vector4 value)
    {
        if (!_fields.TryGetValue(field, out SpineFieldSlot at))
            throw new KeyNotFoundException($"Spine component {Component} has no field {field}");
        int channels = at.Size / 4;
        if (channels is < 1 or > 4)
            throw new System.ArgumentException($"Spine component {Component}.{field} is {at.Size} bytes, not one to four channels");
        System.Span<float> floats = [value.X, value.Y, value.Z, value.W];
        System.Span<uint> words = stackalloc uint[4];
        for (int c = 0; c < channels; c++)
            words[c] = at.Whole ? WholeWord(floats[c], at.Signed) : System.BitConverter.SingleToUInt32Bits(floats[c]);
        MemoryMarshal.AsBytes(words[..channels]).CopyTo(Bytes.AsSpan(at.Offset));
        for (int word = at.Offset / 4; word < at.Offset / 4 + channels; word++)
            Mask[word >> 5] |= 1u << (word & 31);
        return this;
    }

    /// <summary>The rounded whole number as its word, kept to the field's range (or 0 for NaN).</summary>
    private static uint WholeWord(float value, bool signed)
    {
        double rounded = System.Math.Round((double)value);
        if (double.IsNaN(rounded))
            rounded = 0;
        return signed
            ? unchecked((uint)(int)System.Math.Clamp(rounded, int.MinValue, int.MaxValue))
            : (uint)System.Math.Clamp(rounded, uint.MinValue, uint.MaxValue);
    }
}
