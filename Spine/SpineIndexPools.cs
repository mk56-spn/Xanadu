using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's used indexes (Docs/xslang/spine.md §9.4h): per index its sorted entries (<see cref="SpineIndexSlot.SortSize"/>
/// 64-bit rows), its distinct values (<see cref="SpineIndexSlot.Capacity"/> words) and its meta words (entry count,
/// distinct count, gather cursor). A build step rewrites them at the frame's start; lookups binary-search the entries.
/// Plans with no used index allocate nothing.
/// </summary>
internal sealed class SpineIndexPools : IDisposable
{
    private readonly IReadOnlyList<SpineIndexSlot> _slots;
    private readonly Buffer[] _entries;
    private readonly Buffer[] _values;
    private readonly Buffer[] _meta;

    public SpineIndexPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads)
    {
        _slots = plan.Indexes;
        _entries = new Buffer[_slots.Count];
        _values = new Buffer[_slots.Count];
        _meta = new Buffer[_slots.Count];
        for (int i = 0; i < _slots.Count; i++)
        {
            SpineIndexSlot slot = _slots[i];
            _entries[i] = Create(device, uploads, $"index {slot.Name} entries", (uint)Math.Max(16L, (long)slot.SortSize * 8));
            _values[i] = Create(device, uploads, $"index {slot.Name} values", (uint)Math.Max(16L, (long)slot.Capacity * 4));
            _meta[i] = Create(device, uploads, $"index {slot.Name} meta", 16u);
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
        foreach (Buffer b in _values) b.Dispose();
        foreach (Buffer b in _meta) b.Dispose();
    }
}
