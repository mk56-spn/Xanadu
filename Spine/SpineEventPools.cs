using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's typed event streams: each one's rows (capacity rows), its sort records (the next power of two up, 16 bytes
/// each) and its row count (one word, cleared to zero at the frame's start by the upload pass). All three sit at the
/// plan's BDA slots so emitters, the sort step and consumers reach them by address; the CPU never reads a count.
/// </summary>
internal sealed class SpineEventPools : IDisposable
{
    private static readonly byte[] Zero = new byte[4];

    private readonly IReadOnlyList<SpineEventSlot> _slots;
    private readonly Buffer[] _data;
    private readonly Buffer[] _order;
    private readonly Buffer[] _counts;

    public SpineEventPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads)
    {
        _slots = plan.Events;
        _data = new Buffer[_slots.Count];
        _order = new Buffer[_slots.Count];
        _counts = new Buffer[_slots.Count];
        for (int i = 0; i < _slots.Count; i++)
        {
            SpineEventSlot slot = _slots[i];
            _data[i] = Create(device, uploads, $"event stream {slot.Name} rows", (uint)slot.RowsBytes);
            _order[i] = Create(device, uploads, $"event stream {slot.Name} sort", (uint)slot.OrderBytes);
            _counts[i] = Create(device, uploads, $"event stream {slot.Name} count", 16u);
        }
    }

    /// <summary>Clears every stream's count at the frame's start (the count word is written zero by the upload pass).</summary>
    public void Stage(SpineUploads uploads)
    {
        for (int i = 0; i < _counts.Length; i++)
            uploads.Add(_counts[i], 0, Zero);
    }

    /// <summary>
    /// Lets DATA ask each stream back by its name (<see cref="SpineRows.EventRows"/>): its count word, padded, its rows
    /// and a sort key a row (<see cref="SpineRows.Unpack"/>), as the frame left them.
    /// </summary>
    public void Readable(SpineBuffers buffers)
    {
        for (int i = 0; i < _slots.Count; i++)
            buffers.Readable(SpineRows.EventRows(_slots[i].Name), (_counts[i], (uint)SpineRows.HeadBytes), (_data[i], (uint)_slots[i].RowsBytes),
                (_order[i], (uint)((long)_slots[i].Capacity * SpineRows.KeyBytes)));
    }

    /// <summary>Each stream's rows, sort records and count at their plan slots in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            set(_slots[i].BdaSlot, _data[i]);
            set(_slots[i].OrderBdaSlot, _order[i]);
            set(_slots[i].CountBdaSlot, _counts[i]);
        }
    }

    private static Buffer Create(GraphicsDevice device, SpineUploads uploads, string what, uint bytes)
    {
        Buffer buffer = SpineAlloc.Buffer(device, $"spine:{what}", what, bytes,
            BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead);
        uploads.Touch(buffer);
        return buffer;
    }

    public void Dispose()
    {
        foreach (Buffer b in _data) b.Dispose();
        foreach (Buffer b in _order) b.Dispose();
        foreach (Buffer b in _counts) b.Dispose();
    }
}
