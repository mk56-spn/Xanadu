using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's <c>pool Buffer</c>s: one storage buffer each, every slot's rows back to back, reached by its BDA slot.
/// Each starts zeroed and can grow on the GPU's request (<see cref="SpineWorldCap.Buffers"/>) via <see cref="SpineGrow"/>,
/// copying existing rows forward and updating its live row count word in the shared counts buffer.
/// The bridge fills one whole (<see cref="IGpuBridge.SetBuffer"/>) and asks one back (<see cref="IGpuBridge.RequestBuffer"/>),
/// which is copied after that frame and handed over once its fence is done.
/// A system-local list, an event stream or a relation's rows can be asked back the same way, by its name (<see cref="Readable"/>).
/// </summary>
internal sealed class SpineBuffers : IDisposable
{
    private sealed class Entry(SpineBufferSlot slot, Buffer buffer)
    {
        public SpineBufferSlot Slot { get; } = slot;
        public Buffer Buffer { get; set; } = buffer;
        public int Rows { get; set; } = slot.Rows;
        public long Pending { get; set; }
    }

    private sealed record Requested(string Name, long Frame, TransferBuffer Bytes);

    private readonly GraphicsDevice _device;
    private readonly SpineUploads _uploads;
    private readonly Entry[] _entries;
    private readonly Dictionary<string, Entry> _byName = new(StringComparer.Ordinal);
    private readonly List<Requested> _requested = [];
    private readonly Dictionary<string, (Buffer Buffer, uint Bytes)[]> _lists = new(StringComparer.Ordinal);
    private long _grownAtRun = -1;

    /// <summary>What this frame's <see cref="Grow"/> was given, for a fill that needs more room (<see cref="Enlarge"/>).</summary>
    private (SpineRetire Retire, Buffer Counts, int CountsOffset, long Run)? _frame;

    public SpineBuffers(GraphicsDevice device, IReadOnlyList<SpineBufferSlot> slots, SpineUploads uploads)
    {
        _device = device;
        _uploads = uploads;
        _entries = new Entry[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            SpineBufferSlot slot = slots[i];
            uint bytes = Size(slot.Rows, slot);
            Buffer buffer = SpineAlloc.Buffer(device, $"spine:buffer:{slot.Name}", $"pool Buffer {slot.Name}", bytes, SpineGrow.StorageUsage);
            _uploads.AddZeros(buffer, 0, checked((uint)bytes));
            _uploads.Touch(buffer);
            var entry = new Entry(slot, buffer);
            _entries[i] = entry;
            _byName[slot.Name] = entry;
        }
    }

    /// <summary>The newest frame index on which any pool Buffer grew; headers drained from earlier frames are stale.</summary>
    public long GrownAtRun => _grownAtRun;

    /// <summary>Stages every pool Buffer's initial live row count into the shared counts buffer.</summary>
    public void StageRowCounts(SpineUploads uploads, Buffer counts, int countsOffset)
    {
        for (int i = 0; i < _entries.Length; i++)
            StageRowCount(uploads, counts, countsOffset + i, _entries[i].Rows);
    }

    /// <summary>Records a pool Buffer growth request reported by the GPU (<see cref="SpineWorldCap.Buffers"/>).</summary>
    public void Schedule(uint errorWord)
    {
        int ordinal = (int)(errorWord >> 16);
        uint requested = errorWord & 0xFFFFu;
        if (ordinal < 0 || ordinal >= _entries.Length)
            return;
        Entry entry = _entries[ordinal];
        long needed = Math.Max((long)entry.Rows + 1, requested);
        entry.Pending = Math.Max(entry.Pending, needed);
    }

    /// <summary>The rows each slot of a pool Buffer of <paramref name="bytes"/> holds.</summary>
    public static int RowsIn(SpineBufferSlot slot, uint bytes) =>
        bytes == Size(slot.Rows, slot) || slot.Stride <= 0 ? slot.Rows : (int)(bytes / ((long)slot.Stride * Math.Max(slot.Count, 1)));

    /// <summary>The fewest rows a slot grows to: over the 16 bytes any buffer has, so <see cref="RowsIn"/> can tell it grew.</summary>
    private static long LeastGrown(SpineBufferSlot slot) => 16L / (Math.Max(slot.Stride, 1) * Math.Max(slot.Count, 1L)) + 1;

    /// <summary>Makes each pool Buffer another world has grown as big as it is there.</summary>
    public void Fit(ISpineState from)
    {
        foreach (Entry entry in _entries)
            if (from.BufferOf(entry.Slot.Name) is { } buffer && buffer.Size > entry.Buffer.Size)
                entry.Pending = Math.Max(entry.Pending, RowsIn(entry.Slot, buffer.Size));
    }

    /// <summary>Grows any pool Buffers the GPU requested, copying existing rows into each slot and updating live row counts.</summary>
    public bool Grow(CommandBuffer cmd, SpineRetire retire, Buffer counts, int countsOffset, long run)
    {
        _frame = (retire, counts, countsOffset, run);
        CopyPass? copy = null;
        bool grew = false;
        for (int i = 0; i < _entries.Length; i++)
        {
            Entry entry = _entries[i];
            if (entry.Pending <= entry.Rows)
            {
                entry.Pending = 0;
                continue;
            }
            SpineBufferSlot slot = entry.Slot;
            long needed = Math.Max(entry.Pending, LeastGrown(slot));
            entry.Pending = 0;
            if (slot.Stride <= 0)
                continue;

            long count = Math.Max(slot.Count, 1);
            long stride = slot.Stride;
            long maxRows = uint.MaxValue / (stride * count);
            long nextRows = SpineGrow.NextSize(entry.Rows, needed, maxRows, $"pool Buffer {slot.Name}");
            long oldBytes = entry.Buffer.Size;
            long neededBytes = Math.Max(16L, needed * stride * count);
            long targetBytes = Math.Max(16L, nextRows * stride * count);
            (Buffer next, long actualBytes) = SpineGrow.Allocate(_device, $"spine:buffer:{slot.Name}",
                $"pool Buffer {slot.Name}", targetBytes, oldBytes, neededBytes);
            long actualRows = Math.Min(nextRows, actualBytes / (stride * count));
            uint nextTotalBytes = next.Size;
            long oldSlotBytes = (long)entry.Rows * stride;
            long nextSlotBytes = actualRows * stride;
            if (nextTotalBytes - oldBytes > int.MaxValue)
            {
                next.Dispose();
                throw SpineWorldFullException.TooLarge($"pool Buffer {slot.Name} growth", nextTotalBytes);
            }

            copy ??= cmd.BeginCopyPass();
            if (count == 1)
            {
                uint copyBytes = (uint)Math.Min(oldBytes, oldSlotBytes);
                if (copyBytes > 0)
                    copy.CopyBufferToBuffer(
                        new BufferLocation { Buffer = entry.Buffer.Handle, Offset = 0 },
                        new BufferLocation { Buffer = next.Handle, Offset = 0 },
                        copyBytes, cycle: false);
                if (copyBytes < nextTotalBytes)
                    _uploads.AddZeros(next, copyBytes, (uint)(nextTotalBytes - copyBytes));
            }
            else
            {
                uint copyBytes = checked((uint)oldSlotBytes);
                for (long s = 0; s < count; s++)
                {
                    uint srcOff = checked((uint)(s * oldSlotBytes));
                    uint dstOff = checked((uint)(s * nextSlotBytes));
                    if (copyBytes > 0)
                        copy.CopyBufferToBuffer(
                            new BufferLocation { Buffer = entry.Buffer.Handle, Offset = srcOff },
                            new BufferLocation { Buffer = next.Handle, Offset = dstOff },
                            copyBytes, cycle: false);
                    if (nextSlotBytes > oldSlotBytes)
                        _uploads.AddZeros(next, dstOff + copyBytes, (uint)(nextSlotBytes - oldSlotBytes));
                }
                uint usedEnd = checked((uint)(count * nextSlotBytes));
                if (usedEnd < nextTotalBytes)
                    _uploads.AddZeros(next, usedEnd, (uint)(nextTotalBytes - usedEnd));
            }

            retire.Defer(entry.Buffer);
            entry.Buffer = next;
            entry.Rows = checked((int)actualRows);
            _uploads.Touch(next);
            StageRowCount(_uploads, counts, countsOffset + i, entry.Rows);
            grew = true;
        }
        if (copy is not null)
            cmd.EndCopyPass(copy);
        if (grew)
            _grownAtRun = run;
        return grew;
    }

    /// <summary>
    /// Lets <see cref="Copy"/> read back the first bytes of each of <paramref name="parts"/>, one after another, when
    /// <paramref name="name"/> is asked (a system-local list; an event's count, rows and sort keys; a relation's rows).
    /// </summary>
    public void Readable(string name, params (Buffer Buffer, uint Bytes)[] parts) => _lists[name] = parts;

    /// <summary>The buffer of the pool named <paramref name="name"/>, or null.</summary>
    public Buffer? Of(string name) => _byName.TryGetValue(name, out Entry? pool) ? pool.Buffer : null;

    /// <summary>Each buffer at its plan slot in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        foreach (Entry pool in _entries)
            set(pool.Slot.BdaSlot, pool.Buffer);
    }

    /// <summary>
    /// Stages each fill whole: rows past its bytes zeroed, bytes past the buffer cut. A <c>pool List</c> filled together
    /// with its count buffer (<see cref="SpineDataFiles"/>) takes each slot's used rows, one slot after another, and grows
    /// to hold them; filled alone, its slots count the rows the bytes reach.
    /// </summary>
    public void Stage(IReadOnlyList<StagedBuffer> fills)
    {
        foreach (StagedBuffer fill in fills)
        {
            if (!_byName.TryGetValue(fill.Name, out Entry? pool) || fills.Any(f => _byName.TryGetValue(f.Name, out Entry? list) && list.Slot.CountBuffer == fill.Name))
                continue;
            ReadOnlySpan<byte> bytes = fill.Bytes.Span;
            if (pool.Slot.CountBuffer is { } countName && _byName.TryGetValue(countName, out Entry? countPool))
            {
                uint[] counts = new uint[Math.Max(pool.Slot.Count, 1)];
                int total = bytes.Length / pool.Slot.Stride;
                if (fills.FirstOrDefault(f => f.Name == countName) is { } given && given.Bytes.Length == 4 * counts.Length
                    && MemoryMarshal.Cast<byte, uint>(given.Bytes.Span) is var used && Sum(used) == total)
                {
                    used.CopyTo(counts);
                    Enlarge(pool, counts.Max());
                    bytes = Spread(pool, bytes, counts);
                }
                else
                {
                    for (int s = 0; s < counts.Length; s++)
                        counts[s] = (uint)Math.Clamp(total - (long)s * pool.Rows, 0L, pool.Rows);
                }
                Write(countPool.Buffer, MemoryMarshal.AsBytes(counts.AsSpan()));
            }
            Write(pool.Buffer, bytes);
        }
    }

    private static long Sum(ReadOnlySpan<uint> counts)
    {
        long sum = 0;
        foreach (uint count in counts)
            sum += count;
        return sum;
    }

    /// <summary>A list's used rows, one slot after another, as the buffer has them: each slot's from its own start.</summary>
    private static byte[] Spread(Entry pool, ReadOnlySpan<byte> rows, uint[] counts)
    {
        byte[] spread = new byte[pool.Buffer.Size];
        int slotBytes = pool.Rows * pool.Slot.Stride, from = 0;
        for (int s = 0; s < counts.Length; s++)
        {
            int size = (int)counts[s] * pool.Slot.Stride;
            rows.Slice(from, size).CopyTo(spread.AsSpan(s * slotBytes));
            from += size;
        }
        return spread;
    }

    /// <summary>Makes room for <paramref name="needed"/> rows a slot in a buffer about to be filled whole, so nothing is copied.</summary>
    private void Enlarge(Entry pool, long needed)
    {
        if (needed <= pool.Rows)
            return;
        (SpineRetire retire, Buffer counts, int countsOffset, long run) = _frame ?? throw new InvalidOperationException("fills are staged after the frame's Grow");
        SpineBufferSlot slot = pool.Slot;
        needed = Math.Max(needed, LeastGrown(slot));
        if (needed * slot.Stride * Math.Max(slot.Count, 1) is > int.MaxValue and var bytes)
            throw SpineWorldFullException.TooLarge($"pool Buffer {slot.Name} fill", bytes);
        Buffer next = SpineAlloc.Buffer(_device, $"spine:buffer:{slot.Name}", $"pool Buffer {slot.Name}", Size((int)needed, slot), SpineGrow.StorageUsage);
        retire.Defer(pool.Buffer);
        (pool.Buffer, pool.Rows) = (next, (int)needed);
        _uploads.Touch(next);
        StageRowCount(_uploads, counts, countsOffset + Array.IndexOf(_entries, pool), pool.Rows);
        _grownAtRun = run;
    }

    /// <summary>Stages <paramref name="bytes"/> at the start of <paramref name="buffer"/>, cut to its size, and zeros after them.</summary>
    private void Write(Buffer buffer, ReadOnlySpan<byte> bytes)
    {
        _uploads.AddZeros(buffer, 0, buffer.Size);
        bytes = bytes[..(int)Math.Min((uint)bytes.Length, buffer.Size)];
        int words = bytes.Length & ~3;
        _uploads.Add(buffer, 0, bytes[..words]);
        if (words == bytes.Length)
            return;
        // The GPU writes whole words: the last bytes go in a word of their own, the rest of it zero.
        Span<byte> last = stackalloc byte[4];
        last.Clear();
        bytes[words..].CopyTo(last);
        _uploads.Add(buffer, (uint)words, last);
    }

    /// <summary>Stages a buffer zeroed, as a new world has it.</summary>
    public void Clear(string name)
    {
        if (!_byName.TryGetValue(name, out Entry? pool))
            return;
        _uploads.AddZeros(pool.Buffer, 0, pool.Buffer.Size);
        if (pool.Slot.CountBuffer is { } countName && _byName.TryGetValue(countName, out Entry? countPool))
            _uploads.AddZeros(countPool.Buffer, 0, countPool.Buffer.Size);
    }

    /// <summary>Copies each buffer asked for, as this frame left it, into memory the CPU can read once the frame is done.</summary>
    public void Copy(CommandBuffer cmd, IReadOnlyList<string> requested, long frameIndex)
    {
        CopyPass? copy = null;
        foreach (string name in requested)
        {
            (Buffer Buffer, uint Bytes)[] parts;
            if (_byName.TryGetValue(name, out Entry? pool))
                parts = [(pool.Buffer, Size(pool.Rows, pool.Slot))];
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

    private static void StageRowCount(SpineUploads uploads, Buffer counts, int wordIndex, int rows)
    {
        Span<uint> word = stackalloc uint[1];
        word[0] = checked((uint)rows);
        uploads.Add(counts, checked((uint)(wordIndex * 4)), MemoryMarshal.AsBytes(word));
    }

    private static uint Size(int rows, SpineBufferSlot slot) =>
        checked((uint)Math.Max(16L, (long)rows * Math.Max(slot.Stride, 0) * Math.Max(slot.Count, 1)));

    public void Dispose()
    {
        foreach (Entry pool in _entries)
            pool.Buffer.Dispose();
        foreach (Requested requested in _requested)
            requested.Bytes.Dispose();
        _requested.Clear();
    }
}
