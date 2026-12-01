using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// The OUT side of a <see cref="CanvasMaterial"/>: every <c>[Reported]</c> buffer the render graph last read back from
/// the GPU (a few frames behind, without stalling). Written by the host after draining finished graph readbacks.
/// </summary>
public sealed class MaterialReports
{
    private readonly Dictionary<string, byte[]> _buffers = [];

    /// <summary>The frame number of the most recent report written here; 0 before any report has landed.</summary>
    public long LastFrame { get; private set; }

    /// <summary>Stores a finished <c>[Reported]</c> buffer read back from frame <paramref name="frame"/>.</summary>
    public void Write(string name, ReadOnlySpan<byte> bytes, long frame = 0)
    {
        if (!_buffers.TryGetValue(name, out byte[]? held) || held.Length != bytes.Length)
            _buffers[name] = held = new byte[bytes.Length];
        bytes.CopyTo(held);
        if (frame > LastFrame)
            LastFrame = frame;
    }

    /// <summary>The raw bytes last reported under <paramref name="name"/>.</summary>
    public bool TryGet(string name, out ReadOnlySpan<byte> bytes)
    {
        if (_buffers.TryGetValue(name, out byte[]? held))
        {
            bytes = held;
            return true;
        }

        bytes = default;
        return false;
    }

    /// <summary>The raw byte array last reported under <paramref name="name"/> (for callers that need an array reference).</summary>
    public bool TryGetBytes(string name, out byte[] bytes) => _buffers.TryGetValue(name, out bytes!);

    /// <summary>The reported buffer reinterpreted as a span of <typeparamref name="T"/>.</summary>
    public bool TryGet<T>(string name, out ReadOnlySpan<T> values) where T : unmanaged
    {
        if (_buffers.TryGetValue(name, out byte[]? held))
        {
            values = MemoryMarshal.Cast<byte, T>(held);
            return true;
        }

        values = default;
        return false;
    }

    /// <summary>Reads the first <typeparamref name="T"/> from the reported buffer when at least one fits.</summary>
    public bool TryRead<T>(string name, out T value) where T : unmanaged
    {
        if (_buffers.TryGetValue(name, out byte[]? held) && held.Length >= System.Runtime.CompilerServices.Unsafe.SizeOf<T>())
        {
            value = MemoryMarshal.Read<T>(held);
            return true;
        }

        value = default;
        return false;
    }
}
