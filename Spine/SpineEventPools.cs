using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's typed event streams: each one's rows (capacity rows), its sort records (the next power of two up, 16 bytes
/// each) and its control block (word 0: row count, cleared to zero each frame; word 1: live capacity). When a frame emits
/// past a stream's capacity, the GPU raises <see cref="SpineWorldCap.Events"/> and the host grows both buffers for the
/// following frame via <see cref="SpineGrow"/> (retiring the old ones).
/// </summary>
internal sealed class SpineEventPools : IDisposable
{
    private static readonly byte[] Zero = new byte[4];

    private readonly GraphicsDevice _device;
    private readonly SpineRetire _retire;
    private readonly IReadOnlyList<SpineEventSlot> _slots;
    private readonly Buffer[] _data;
    private readonly Buffer[] _order;
    private readonly Buffer[] _counts;
    private readonly int[] _capacity;
    private readonly long[] _pending;
    private long _grownAtRun = -1;

    public SpineEventPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads, SpineRetire retire)
    {
        _device = device;
        _retire = retire;
        _slots = plan.Events;
        _data = new Buffer[_slots.Count];
        _order = new Buffer[_slots.Count];
        _counts = new Buffer[_slots.Count];
        _capacity = new int[_slots.Count];
        _pending = new long[_slots.Count];
        for (int i = 0; i < _slots.Count; i++)
        {
            SpineEventSlot slot = _slots[i];
            _capacity[i] = slot.Capacity;
            _data[i] = Create(device, uploads, $"event stream {slot.Name} rows", (uint)slot.RowsBytes);
            _order[i] = Create(device, uploads, $"event stream {slot.Name} sort", (uint)slot.OrderBytes);
            _counts[i] = Create(device, uploads, $"event stream {slot.Name} count", SpineEvents.CountBytes);
            uploads.AddZeros(_counts[i], 0, SpineEvents.CountBytes); // New memory holds what was there before.
            StageCapacity(uploads, i, _capacity[i]);
        }
    }

    /// <summary>The newest frame index on which any event stream grew; headers drained from earlier frames are stale.</summary>
    public long GrownAtRun => _grownAtRun;

    /// <summary>Records an event stream overflow reported by the GPU (<see cref="SpineWorldCap.Events"/>).</summary>
    public void Schedule(uint errorWord)
    {
        int ordinal = (int)(errorWord >> SpineEvents.RequestBits);
        uint requested = errorWord & ((1u << SpineEvents.RequestBits) - 1u);
        if (ordinal < 0 || ordinal >= _slots.Count)
            return;
        long needed = Math.Max((long)_capacity[ordinal] + 1, requested);
        _pending[ordinal] = Math.Max(_pending[ordinal], needed);
    }

    /// <summary>Grows any event streams asked for, their rows and order copied, for a held frame still to read; whether any did.</summary>
    public bool Grow(CommandBuffer cmd, SpineUploads uploads, SpineBuffers buffers, long run)
    {
        bool grew = false;
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_pending[i] <= _capacity[i])
            {
                _pending[i] = 0;
                continue;
            }
            SpineEventSlot slot = _slots[i];
            long needed = _pending[i];
            _pending[i] = 0;
            long stride = Math.Max(slot.Stride, 1);
            long maxCap = Math.Min(uint.MaxValue / stride, SpineEvents.MaxCapacity);
            long nextCap = SpineGrow.NextPowerOfTwo(SpineGrow.NextSize(_capacity[i], needed, maxCap, $"event stream {slot.Name}"));
            if (nextCap > maxCap)
                nextCap = maxCap;
            long dataBytes = Math.Max(16L, nextCap * stride);
            long orderBytes = Math.Max(16L, SpineGrow.NextPowerOfTwo(nextCap) * 16L);
            Buffer nextData = Create(_device, uploads, $"event stream {slot.Name} rows ({_capacity[i]} -> {nextCap})", checked((uint)dataBytes));
            Buffer nextOrder = Create(_device, uploads, $"event stream {slot.Name} sort ({_capacity[i]} -> {nextCap})", checked((uint)orderBytes));
            CopyPass copy = cmd.BeginCopyPass();
            copy.CopyBufferToBuffer(new BufferLocation { Buffer = _data[i].Handle }, new BufferLocation { Buffer = nextData.Handle }, _data[i].Size, cycle: false);
            copy.CopyBufferToBuffer(new BufferLocation { Buffer = _order[i].Handle }, new BufferLocation { Buffer = nextOrder.Handle }, _order[i].Size, cycle: false);
            cmd.EndCopyPass(copy);
            _retire.Defer(_data[i]);
            _retire.Defer(_order[i]);
            _data[i] = nextData;
            _order[i] = nextOrder;
            _capacity[i] = checked((int)nextCap);
            StageCapacity(uploads, i, _capacity[i]);
            buffers.Readable(SpineRows.EventRows(slot.Name), (_counts[i], (uint)SpineRows.HeadBytes),
                (_data[i], checked((uint)dataBytes)), (_order[i], checked((uint)((long)_capacity[i] * SpineRows.KeyBytes))));
            grew = true;
        }
        if (grew)
            _grownAtRun = run;
        return grew;
    }

    /// <summary>Clears every stream's count, the last step that asked for room and the rows lost at the frame's start (word 1 keeps the live capacity).</summary>
    public void Stage(SpineUploads uploads)
    {
        for (int i = 0; i < _counts.Length; i++)
        {
            uploads.Add(_counts[i], 0, Zero);
            uploads.AddZeros(_counts[i], 12, 8u);
        }
    }

    /// <summary>
    /// Lets DATA ask each stream back by its name (<see cref="SpineRows.EventRows"/>): its count word, padded, its rows
    /// and a sort key a row (<see cref="SpineRows.Unpack"/>), as the frame left them.
    /// </summary>
    public void Readable(SpineBuffers buffers)
    {
        for (int i = 0; i < _slots.Count; i++)
            buffers.Readable(SpineRows.EventRows(_slots[i].Name), (_counts[i], (uint)SpineRows.HeadBytes),
                (_data[i], (uint)((long)_capacity[i] * Math.Max(_slots[i].Stride, 1))),
                (_order[i], (uint)((long)_capacity[i] * SpineRows.KeyBytes)));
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

    private void StageCapacity(SpineUploads uploads, int index, int capacity)
    {
        Span<uint> word = stackalloc uint[1];
        word[0] = checked((uint)capacity);
        uploads.Add(_counts[index], 4u, MemoryMarshal.AsBytes(word));
    }

    private static Buffer Create(GraphicsDevice device, SpineUploads uploads, string what, uint bytes)
    {
        Buffer buffer = SpineAlloc.Buffer(device, $"spine:{what}", what, bytes, SpineGrow.StorageUsage);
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
