using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's used indexes (Docs/xslang/spine.md §9.4h): per index its sorted entries and radix ping-pong scratch
/// (<see cref="SpineIndexSlot.SortSize"/> 64-bit rows each), its distinct values (<see cref="SpineIndexSlot.Capacity"/>
/// words), its meta words (entry count, distinct count, dirty flag, scratch, the keys' AND and OR, the passes run) and its
/// radix/gather block counts. A build step rewrites them at the frame's start when an indexed component or link relation
/// changed; lookups binary-search the entries. Plans with no used index allocate nothing.
/// </summary>
internal sealed class SpineIndexPools : IDisposable
{
    private readonly IReadOnlyList<SpineIndexSlot> _slots;
    private readonly Buffer[] _entries;
    private readonly Buffer[] _sort;
    private readonly Buffer[] _values;
    private readonly Buffer[] _meta;
    private readonly Buffer[] _counts;

    public SpineIndexPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads)
    {
        _slots = plan.Indexes;
        _entries = new Buffer[_slots.Count];
        _sort = new Buffer[_slots.Count];
        _values = new Buffer[_slots.Count];
        _meta = new Buffer[_slots.Count];
        _counts = new Buffer[_slots.Count];
        // meta starts dirty so the first frame builds even before the init pass marks it.
        byte[] dirty = [0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0];
        for (int i = 0; i < _slots.Count; i++)
        {
            SpineIndexSlot slot = _slots[i];
            _entries[i] = Create(device, uploads, $"index {slot.Name} entries", (uint)Math.Max(16L, (long)slot.SortSize * 8));
            _sort[i] = Create(device, uploads, $"index {slot.Name} sort", (uint)Math.Max(16L, (long)slot.SortSize * 8));
            _values[i] = Create(device, uploads, $"index {slot.Name} values", (uint)Math.Max(16L, (long)slot.Capacity * 4));
            _meta[i] = Create(device, uploads, $"index {slot.Name} meta", 4u * SpineIndex.MetaWords);
            uploads.Add(_meta[i], 0, dirty);
            long radixBlocks = ((slot.Capacity + 255L) / 256L) * 256L;
            long gatherBlocks = ((plan.WorldEntities + 255L) / 256L);
            _counts[i] = Create(device, uploads, $"index {slot.Name} counts", (uint)Math.Max(16L, Math.Max(radixBlocks, gatherBlocks) * 4L));
        }
    }

    /// <summary>Each index's entries, values and meta at their plan slots in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            set(_slots[i].EntriesBdaSlot, _entries[i]);
            set(_slots[i].ValuesBdaSlot, _values[i]);
            set(_slots[i].MetaBdaSlot, _meta[i]);
            set(_slots[i].SortBdaSlot, _sort[i]);
            set(_slots[i].CountsBdaSlot, _counts[i]);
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
        foreach (Buffer b in _entries) b.Dispose();
        foreach (Buffer b in _sort) b.Dispose();
        foreach (Buffer b in _values) b.Dispose();
        foreach (Buffer b in _meta) b.Dispose();
        foreach (Buffer b in _counts) b.Dispose();
    }
}
