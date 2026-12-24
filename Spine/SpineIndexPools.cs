using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's used indexes (Docs/xslang/spine.md §9.4h): per index its sorted entries and radix ping-pong scratch (a
/// 64-bit row an entry each), its distinct values (a word an entry), its meta words (<see cref="SpineIndex.MetaWords"/>)
/// and its radix/gather block counts. A build step rewrites them when an indexed component or link relation changed;
/// lookups binary-search the entries. An index three quarters full raises <see cref="SpineWorldCap.Index"/>, and its
/// next frame builds it again in bigger buffers. Plans with no used index allocate nothing.
/// </summary>
internal sealed class SpineIndexPools : IDisposable
{
    private sealed class Index(SpineIndexSlot slot, Buffer meta)
    {
        public readonly SpineIndexSlot Slot = slot;
        public readonly Buffer Meta = meta;
        public int Capacity, Ids;
        public long Wanted = slot.Capacity;
        public Buffer[] Sized = [];
    }

    private readonly GraphicsDevice _device;
    private readonly SpineUploads _uploads;
    private readonly SpineRetire _retire;
    private readonly Index[] _indexes;

    public SpineIndexPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads, SpineRetire retire)
    {
        (_device, _uploads, _retire) = (device, uploads, retire);
        _indexes = new Index[plan.Indexes.Count];
        for (int i = 0; i < _indexes.Length; i++)
            _indexes[i] = new Index(plan.Indexes[i], Create($"index {plan.Indexes[i].Name} meta", 4L * SpineIndex.MetaWords));
        Grow(0, plan.World.Ids);
    }

    /// <summary>The newest frame index on which any index grew; headers drained from earlier frames are stale.</summary>
    public long GrownAtRun { get; private set; } = -1;

    /// <summary>Records an index the GPU reported nearly full: its place in the plan (high 16 bits) and its entries.</summary>
    public void Schedule(uint errorWord)
    {
        if (errorWord >> 16 is var ordinal && ordinal < _indexes.Length && _indexes[ordinal] is var index)
            index.Wanted = Math.Max(2L * index.Capacity, errorWord & 0xFFFFu);
    }

    /// <summary>
    /// Makes each index asked for bigger, and every one when the world holds more <paramref name="ids"/> (a build counts
    /// them a block at a time). It starts dirty, so the next build is of all of it; a held frame
    /// that has built it already does so again before it goes on (<see cref="SpineSteps.Rebuild"/>).
    /// </summary>
    /// <returns>The indexes that grew.</returns>
    public IReadOnlyList<string> Grow(long run, int ids)
    {
        long idBlocks = (ids + SpineIndex.Threads - 1L) / SpineIndex.Threads;
        List<string> grew = [];
        foreach (Index index in _indexes)
        {
            if (index.Wanted <= index.Capacity && ids <= index.Ids)
                continue;
            string what = $"index {index.Slot.Name}";
            int capacity = checked((int)SpineGrow.NextPowerOfTwo(index.Wanted));
            foreach (Buffer old in index.Sized)
                _retire.Defer(old);
            (index.Capacity, index.Ids) = (capacity, ids);
            index.Sized =
            [
                Create($"{what} entries", 8L * capacity), Create($"{what} sort", 8L * capacity), Create($"{what} values", 4L * capacity),
                Create($"{what} counts", 4L * Math.Max(capacity + SpineIndex.Threads, idBlocks)),
            ];
            Span<uint> meta = [0, 0, 1, 0, 0, 0, 0, (uint)capacity];
            _uploads.Add(index.Meta, 0, MemoryMarshal.AsBytes(meta));
            grew.Add(index.Slot.Name);
        }
        if (grew.Count > 0)
            GrownAtRun = run;
        return grew;
    }

    /// <summary>Each index's buffers at their plan slots in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        foreach (Index index in _indexes)
        {
            set(index.Slot.MetaBdaSlot, index.Meta);
            set(index.Slot.EntriesBdaSlot, index.Sized[0]);
            set(index.Slot.SortBdaSlot, index.Sized[1]);
            set(index.Slot.ValuesBdaSlot, index.Sized[2]);
            set(index.Slot.CountsBdaSlot, index.Sized[3]);
        }
    }

    private Buffer Create(string what, long bytes)
    {
        Buffer buffer = SpineAlloc.Buffer(_device, $"spine:{what}", what, checked((uint)Math.Max(16L, bytes)), SpineGrow.StorageUsage);
        _uploads.Touch(buffer);
        return buffer;
    }

    public void Dispose()
    {
        foreach (Index index in _indexes)
        {
            index.Meta.Dispose();
            foreach (Buffer buffer in index.Sized)
                buffer.Dispose();
        }
    }
}
