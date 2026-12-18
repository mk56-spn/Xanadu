using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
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

/// <summary>One buffer of a device snapshot: what a spill reads back and a backup writes.</summary>
internal readonly record struct SpineSnapshotSection(SpineBackupPart Part, int Index, string Name, Buffer Buffer);

/// <summary>
/// A world held on the device (Docs/xslang/spine.md §12.3, Docs/engine.md step 6): its archetype storage, its meta,
/// every list, <c>pool Buffer</c> and relation type's rows, copied on the device as the last frame left them, with the
/// clock it last ran at. Putting one back is a carry from it (<see cref="SpineCarry"/>), so it goes back into the plan
/// it came from or, by name, into a recompiled one. The host may spill it to host memory (<see cref="SpineSnapshotImage"/>)
/// after an asynchronous readback; a snapshot is reference-counted so the slot, a carry and a readback can each hold it.
/// </summary>
internal sealed class SpineSnapshot : ISpineState, IDisposable
{
    private readonly Buffer[] _lists;
    private readonly ulong[] _sourceLists;
    private readonly Dictionary<string, Buffer> _buffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _sourceBuffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Buffer> _relations = new(StringComparer.Ordinal);
    private readonly long _poolBytes;
    private readonly IReadOnlyList<SpineSnapshotSection> _sections;
    private int _refs = 1;
    private bool _disposed;

    private SpineSnapshot(SpineWorldShape shape, SpineClock clock, long poolBytes, Buffer world, Buffer meta, Buffer[] lists,
        ulong[] sourceLists, Dictionary<string, Buffer> buffers, Dictionary<string, ulong> sourceBuffers, Dictionary<string, Buffer> relations)
    {
        Shape = shape;
        Clock = clock;
        _poolBytes = poolBytes;
        World = world;
        WorldMeta = meta;
        _lists = lists;
        _sourceLists = sourceLists;
        _buffers = buffers;
        _sourceBuffers = sourceBuffers;
        _relations = relations;
        var sections = new List<SpineSnapshotSection> { new(SpineBackupPart.World, 0, "world", world), new(SpineBackupPart.Meta, 0, "meta", meta) };
        for (int i = 0; i < lists.Length; i++)
            sections.Add(new SpineSnapshotSection(SpineBackupPart.List, i, shape.Lists[i].Name, lists[i]));
        for (int i = 0; i < shape.Buffers.Count; i++)
            if (buffers.TryGetValue(shape.Buffers[i].Name, out Buffer? buffer))
                sections.Add(new SpineSnapshotSection(SpineBackupPart.Buffer, i, shape.Buffers[i].Name, buffer));
        for (int i = 0; i < shape.Relations.Count; i++)
            if (relations.TryGetValue(shape.Relations[i].Name, out Buffer? rows))
                sections.Add(new SpineSnapshotSection(SpineBackupPart.Relation, i, shape.Relations[i].Name, rows));
        _sections = sections;
        long raw = 0;
        foreach (SpineSnapshotSection section in sections)
            raw += section.Buffer.Size;
        RawBytes = raw;
        ListAddressList = sourceLists;
        var addresses = new List<SpineBackupBufferAddress>(sourceBuffers.Count);
        for (int i = 0; i < shape.Buffers.Count; i++)
            if (sourceBuffers.TryGetValue(shape.Buffers[i].Name, out ulong address))
                addresses.Add(new SpineBackupBufferAddress(shape.Buffers[i].Name, address));
        BufferAddressList = addresses;
    }

    public SpineWorldShape Shape { get; }
    public SpineClock Clock { get; }
    public Buffer World { get; }
    public Buffer WorldMeta { get; }
    public Buffer ListBuffer(int list) => _lists[list];
    public ulong ListAddress(int list) => _sourceLists[list];
    public Buffer? BufferOf(string name) => _buffers.GetValueOrDefault(name);
    public ulong BufferAddress(string name) => _sourceBuffers.GetValueOrDefault(name);
    public Buffer? RelationRows(string name) => _relations.GetValueOrDefault(name);
    public long PoolBytes => _poolBytes;
    public long RawBytes { get; }
    public IReadOnlyList<SpineSnapshotSection> Sections => _sections;
    public IReadOnlyList<ulong> ListAddressList { get; }
    public IReadOnlyList<SpineBackupBufferAddress> BufferAddressList { get; }

    /// <summary>A copy of <paramref name="from"/>'s world, recorded into <paramref name="cmd"/> before the frame's own work.</summary>
    public static SpineSnapshot Take(GraphicsDevice device, CommandBuffer cmd, SpineWorldShape shape, SpineClock clock, SpinePools from)
    {
        Buffer world = Like(device, from.World);
        Buffer meta = Like(device, from.WorldMeta);
        var lists = new Buffer[shape.Lists.Count];
        var sourceLists = new ulong[shape.Lists.Count];
        for (int i = 0; i < lists.Length; i++)
        {
            lists[i] = Like(device, from.ListBuffer(i));
            sourceLists[i] = DeviceLayer.Address(from.ListBuffer(i));
        }
        var buffers = new Dictionary<string, Buffer>(StringComparer.Ordinal);
        var sourceBuffers = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (SpineBufferSlot slot in shape.Buffers)
            if (from.BufferOf(slot.Name) is { } buffer)
            {
                buffers[slot.Name] = Like(device, buffer);
                sourceBuffers[slot.Name] = DeviceLayer.Address(buffer);
            }
        var relations = new Dictionary<string, Buffer>(StringComparer.Ordinal);
        foreach (SpineRelationSlot slot in shape.Relations)
            if (from.RelationRows(slot.Name) is { } rows)
                relations[slot.Name] = Like(device, rows);
        var snapshot = new SpineSnapshot(shape, clock, from.PoolBytes, world, meta, lists, sourceLists, buffers, sourceBuffers, relations);
        CopyPass copy = cmd.BeginCopyPass();
        Copy(copy, from.World, world);
        Copy(copy, from.WorldMeta, meta);
        for (int i = 0; i < lists.Length; i++)
            Copy(copy, from.ListBuffer(i), lists[i]);
        foreach ((string name, Buffer buffer) in buffers)
            Copy(copy, from.BufferOf(name)!, buffer);
        foreach ((string name, Buffer rows) in relations)
            Copy(copy, from.RelationRows(name)!, rows);
        cmd.EndCopyPass(copy);
        return snapshot;
    }

    /// <summary>Builds device buffers for <paramref name="image"/> (Docs/engine.md step 6), staging each section's bytes in through <paramref name="stage"/>.</summary>
    public static SpineSnapshot Materialize(GraphicsDevice device, SpineSnapshotImage image, Action<Buffer, byte[]> stage)
    {
        SpineWorldShape shape = image.Shape;
        var lookup = new Dictionary<(SpineBackupPart, int), SpineSnapshotImage.Section>();
        foreach (SpineSnapshotImage.Section section in image.Sections)
            lookup[(section.Part, section.Index)] = section;
        SpineSnapshotImage.Section Section(SpineBackupPart part, int index, string what) =>
            lookup.TryGetValue((part, index), out SpineSnapshotImage.Section section) ? section
                : throw new InvalidOperationException($"world backup is missing its {what}");

        Buffer Make(SpineSnapshotImage.Section section, string name)
        {
            byte[] bytes = image.Unpack(section);
            Buffer buffer = SpineAlloc.Buffer(device, $"spine:snapshot:{name}", $"the snapshot of {name}", (uint)bytes.Length,
                BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite);
            stage(buffer, bytes);
            return buffer;
        }
        Buffer world = Make(Section(SpineBackupPart.World, 0, "world buffer"), "world buffer");
        Buffer meta = Make(Section(SpineBackupPart.Meta, 0, "world meta"), "world meta");
        var lists = new Buffer[shape.Lists.Count];
        for (int i = 0; i < lists.Length; i++)
            lists[i] = Make(Section(SpineBackupPart.List, i, $"list {shape.Lists[i].Name}"), $"list {shape.Lists[i].Name}");
        var buffers = new Dictionary<string, Buffer>(StringComparer.Ordinal);
        for (int i = 0; i < shape.Buffers.Count; i++)
            if (lookup.TryGetValue((SpineBackupPart.Buffer, i), out SpineSnapshotImage.Section section))
                buffers[shape.Buffers[i].Name] = Make(section, $"buffer {shape.Buffers[i].Name}");
        var relations = new Dictionary<string, Buffer>(StringComparer.Ordinal);
        for (int i = 0; i < shape.Relations.Count; i++)
            if (lookup.TryGetValue((SpineBackupPart.Relation, i), out SpineSnapshotImage.Section section))
                relations[shape.Relations[i].Name] = Make(section, $"relation {shape.Relations[i].Name}");
        var sourceLists = new ulong[shape.Lists.Count];
        for (int i = 0; i < sourceLists.Length && i < image.ListAddresses.Count; i++)
            sourceLists[i] = image.ListAddresses[i];
        var sourceBuffers = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (SpineBackupBufferAddress address in image.BufferAddresses)
            sourceBuffers[address.Name] = address.Address;
        return new SpineSnapshot(shape, image.Clock, image.PoolBytes, world, meta, lists, sourceLists, buffers, sourceBuffers, relations);
    }

    /// <summary>Holds one more user of this snapshot's device buffers.</summary>
    public void Retain() => _refs++;

    /// <summary>Lets go of one user; true when that was the last and the snapshot should be retired.</summary>
    public bool Release() => --_refs == 0;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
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

/// <summary>A carry's or readback's hold on a snapshot: releases it and retires its buffers once done.</summary>
internal sealed class SpineSnapshotLease(SpineSnapshot snapshot, Action<IDisposable> retire) : IDisposable
{
    private bool _done;

    public void Dispose()
    {
        if (_done)
            return;
        _done = true;
        if (snapshot.Release())
            retire(snapshot);
    }
}
