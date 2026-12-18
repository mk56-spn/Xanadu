using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>Where a world's state lives on the device: what a carry copies from (<see cref="SpineCarry"/>).</summary>
internal interface ISpineState
{
    Buffer World { get; }
    Buffer WorldMeta { get; }
    Buffer ListBuffer(int list);
    Buffer? BufferOf(string name);
    /// <summary>A relation type's rows, count word first (Docs/xslang/spine.md §9.4f); null when there is none.</summary>
    Buffer? RelationRows(string name);

    /// <summary>The heap pool's capacity in <see cref="World"/> (the plan's declared bytes, or grown).</summary>
    long PoolBytes { get; }

    /// <summary>The device address a list buffer had when this state was the source of a carry (a snapshot: when it was taken).</summary>
    ulong ListAddress(int list);

    /// <summary>The device address a <c>pool Buffer</c> had when this state was the source of a carry.</summary>
    ulong BufferAddress(string name);
}

/// <summary>
/// A world held in memory (Docs/xslang/spine.md §12.3's snapshots): its archetype storage, its meta, every list,
/// <c>pool Buffer</c> and relation type's rows, copied on the device as the last frame left them. Putting one back is a carry from it
/// (<see cref="SpineCarry"/>), so it goes back into the plan it came from or, by name, into a recompiled one.
/// </summary>
internal sealed class SpineSnapshot : ISpineState, IDisposable
{
    private readonly Buffer[] _lists;
    private readonly ulong[] _sourceLists;
    private readonly Dictionary<string, Buffer> _buffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _sourceBuffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Buffer> _relations = new(StringComparer.Ordinal);
    private readonly long _poolBytes;

    private SpineSnapshot(GraphicsDevice device, SpinePlan plan, SpinePools from)
    {
        Plan = plan;
        _poolBytes = from.PoolBytes;
        World = Like(device, from.World);
        WorldMeta = Like(device, from.WorldMeta);
        _lists = new Buffer[plan.Lists.Count];
        _sourceLists = new ulong[plan.Lists.Count];
        for (int i = 0; i < _lists.Length; i++)
        {
            _lists[i] = Like(device, from.ListBuffer(i));
            _sourceLists[i] = DeviceLayer.Address(from.ListBuffer(i));
        }
        foreach (SpineBufferSlot slot in plan.Buffers)
            if (from.BufferOf(slot.Name) is { } buffer)
            {
                _buffers[slot.Name] = Like(device, buffer);
                _sourceBuffers[slot.Name] = DeviceLayer.Address(buffer);
            }
        foreach (SpineRelationSlot slot in plan.Relations)
            if (from.RelationRows(slot.Name) is { } rows)
                _relations[slot.Name] = Like(device, rows);
    }

    public SpinePlan Plan { get; }
    public Buffer World { get; }
    public Buffer WorldMeta { get; }
    public Buffer ListBuffer(int list) => _lists[list];
    public ulong ListAddress(int list) => _sourceLists[list];
    public Buffer? BufferOf(string name) => _buffers.GetValueOrDefault(name);
    public ulong BufferAddress(string name) => _sourceBuffers.GetValueOrDefault(name);
    public Buffer? RelationRows(string name) => _relations.GetValueOrDefault(name);
    public long PoolBytes => _poolBytes;

    /// <summary>A copy of <paramref name="from"/>'s world, recorded into <paramref name="cmd"/> before the frame's own work.</summary>
    public static SpineSnapshot Take(GraphicsDevice device, CommandBuffer cmd, SpinePlan plan, SpinePools from)
    {
        var snapshot = new SpineSnapshot(device, plan, from);
        CopyPass copy = cmd.BeginCopyPass();
        Copy(copy, from.World, snapshot.World);
        Copy(copy, from.WorldMeta, snapshot.WorldMeta);
        for (int i = 0; i < snapshot._lists.Length; i++)
            Copy(copy, from.ListBuffer(i), snapshot._lists[i]);
        foreach ((string name, Buffer buffer) in snapshot._buffers)
            Copy(copy, from.BufferOf(name)!, buffer);
        foreach ((string name, Buffer rows) in snapshot._relations)
            Copy(copy, from.RelationRows(name)!, rows);
        cmd.EndCopyPass(copy);
        return snapshot;
    }

    public void Dispose()
    {
        World.Dispose();
        WorldMeta.Dispose();
        foreach (Buffer list in _lists)
            list.Dispose();
        foreach (Buffer buffer in _buffers.Values)
            buffer.Dispose();
        foreach (Buffer rows in _relations.Values)
            rows.Dispose();
    }

    private static Buffer Like(GraphicsDevice device, Buffer of) =>
        SpineAlloc.Buffer(device, $"spine:snapshot:{of.Name}", $"the snapshot of {of.Name}", of.Size,
            BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite);

    private static void Copy(CopyPass copy, Buffer from, Buffer to) =>
        copy.CopyBufferToBuffer(new BufferLocation { Buffer = from.Handle }, new BufferLocation { Buffer = to.Handle }, from.Size, cycle: false);
}
