using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's <c>pool Buffer</c>s: one storage buffer each, every slot's rows back to back, reached by its BDA slot.
/// Each starts zeroed; the bridge fills one whole (<see cref="IGpuBridge.SetBuffer"/>) and asks one back
/// (<see cref="IGpuBridge.RequestBuffer"/>), which is copied after that frame and handed over once its fence is done.
/// A system-local list, an event stream or a relation's rows can be asked back the same way, by its name (<see cref="Readable"/>).
/// </summary>
internal sealed class SpineBuffers : IDisposable
{
    private sealed record Requested(string Name, long Frame, TransferBuffer Bytes);

    private readonly GraphicsDevice _device;
    private readonly SpineUploads _uploads;
    private readonly Dictionary<string, (SpineBufferSlot Slot, Buffer Buffer)> _byName = new(StringComparer.Ordinal);
    private readonly List<Requested> _requested = [];
    private readonly Dictionary<string, (Buffer Buffer, uint Bytes)[]> _lists = new(StringComparer.Ordinal);

    public SpineBuffers(GraphicsDevice device, IReadOnlyList<SpineBufferSlot> slots, SpineUploads uploads)
    {
        _device = device;
        _uploads = uploads;
        foreach (SpineBufferSlot slot in slots)
        {
            uint bytes = Size(slot);
            Buffer buffer = SpineAlloc.Buffer(device, $"spine:buffer:{slot.Name}", $"pool Buffer {slot.Name}", bytes,
                BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead);
            _uploads.Add(buffer, 0, new byte[bytes]);
            _uploads.Touch(buffer);
            _byName[slot.Name] = (slot, buffer);
        }
    }

    /// <summary>
    /// Lets <see cref="Copy"/> read back the first bytes of each of <paramref name="parts"/>, one after another, when
    /// <paramref name="name"/> is asked (a system-local list; an event's count, rows and sort keys; a relation's rows).
    /// </summary>
    public void Readable(string name, params (Buffer Buffer, uint Bytes)[] parts) => _lists[name] = parts;

    /// <summary>The buffer of the pool named <paramref name="name"/>, or null.</summary>
    public Buffer? Of(string name) => _byName.TryGetValue(name, out (SpineBufferSlot, Buffer Buffer) pool) ? pool.Buffer : null;

    /// <summary>Each buffer at its plan slot in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        foreach ((SpineBufferSlot slot, Buffer buffer) in _byName.Values)
            set(slot.BdaSlot, buffer);
    }

    /// <summary>Stages each fill whole: rows past its bytes zeroed, bytes past the buffer cut.</summary>
    public void Stage(IReadOnlyList<StagedBuffer> fills)
    {
        foreach (StagedBuffer fill in fills)
        {
            if (!_byName.TryGetValue(fill.Name, out (SpineBufferSlot Slot, Buffer Buffer) pool))
                continue;
            byte[] whole = new byte[pool.Buffer.Size];
            ReadOnlySpan<byte> bytes = fill.Bytes.Span;
            bytes[..Math.Min(bytes.Length, whole.Length)].CopyTo(whole);
            _uploads.Add(pool.Buffer, 0, whole);
        }
    }

    /// <summary>Stages a buffer zeroed, as a new world has it.</summary>
    public void Clear(string name)
    {
        if (_byName.TryGetValue(name, out (SpineBufferSlot Slot, Buffer Buffer) pool))
            _uploads.Add(pool.Buffer, 0, new byte[pool.Buffer.Size]);
    }

    /// <summary>Copies each buffer asked for, as this frame left it, into memory the CPU can read once the frame is done.</summary>
    public void Copy(CommandBuffer cmd, IReadOnlyList<string> requested, long frameIndex)
    {
        CopyPass? copy = null;
        foreach (string name in requested)
        {
            (Buffer Buffer, uint Bytes)[] parts;
            if (_byName.TryGetValue(name, out (SpineBufferSlot Slot, Buffer Buffer) pool))
                parts = [(pool.Buffer, Size(pool.Slot))];
            else if (!_lists.TryGetValue(name, out parts!))
                continue;
            uint total = 0;
            foreach ((_, uint size) in parts)
                total += size;
            var bytes = SpineAlloc.Transfer(_device, "spine:buffer-readback", $"the readback of {name}", TransferBufferUsage.Download, total);
            copy ??= cmd.BeginCopyPass();
            uint at = 0;
            foreach ((Buffer from, uint size) in parts)
            {
                copy.DownloadFromBuffer(
                    new BufferRegion { Buffer = from.Handle, Offset = 0, Size = size },
                    new TransferBufferLocation { TransferBuffer = bytes.Handle, Offset = at });
                at += size;
            }
            _requested.Add(new Requested(name, frameIndex, bytes));
        }
        if (copy is not null)
            cmd.EndCopyPass(copy);
    }

    /// <summary>Hands over each buffer copied in a frame the GPU has finished.</summary>
    public void Drain(long newestCompletedFrame, IGpuBridgeBackend bridge)
    {
        for (int i = _requested.Count - 1; i >= 0; i--)
        {
            Requested requested = _requested[i];
            if (requested.Frame > newestCompletedFrame)
                continue;
            bridge.PublishBuffer(requested.Name, requested.Bytes.Map<byte>(cycle: false));
            requested.Bytes.Unmap();
            requested.Bytes.Dispose();
            _requested.RemoveAt(i);
        }
    }

    private static uint Size(SpineBufferSlot slot) =>
        checked((uint)Math.Max(16L, slot.Bytes));

    public void Dispose()
    {
        foreach ((_, Buffer buffer) in _byName.Values)
            buffer.Dispose();
        foreach (Requested requested in _requested)
            requested.Bytes.Dispose();
        _requested.Clear();
    }
}
