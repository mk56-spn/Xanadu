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
    /// <summary>The entity ids' tables (<see cref="SpineWorldTables"/>), as many ids as it holds.</summary>
    Buffer Entities { get; }
    Buffer Archetypes { get; }
    Buffer ListBuffer(int list);
    Buffer? BufferOf(string name);
    /// <summary>A relation type's rows, count word first (Docs/xslang/spine.md §9.4f); null when there is none.</summary>
    Buffer? RelationRows(string name);

    /// <summary>A surface pool's textures (both halves of a History pool), or null when this state has none.</summary>
    Texture?[]? SurfaceSlots(string name);

    /// <summary>Whether a History surface pool's halves were swapped when this state was the source of a carry.</summary>
    bool HistoryFlipped(string name);

    /// <summary>The heap pool's capacity in <see cref="World"/> (the plan's declared bytes, or grown).</summary>
    long PoolBytes { get; }

    /// <summary>The device address a list buffer had when this state was the source of a carry (a snapshot: when it was taken).</summary>
    ulong ListAddress(int list);

    /// <summary>The device address a <c>pool Buffer</c> had when this state was the source of a carry.</summary>
    ulong BufferAddress(string name);
}

/// <summary>One buffer of a device snapshot: what a spill reads back and a backup writes.</summary>
internal readonly record struct SpineSnapshotSection(SpineBackupPart Part, int Index, string Name, Buffer Buffer);

/// <summary>Stages one mip level of a materialized snapshot texture for upload; bytes are tightly packed.</summary>
internal delegate void SpineTextureStage(Texture texture, uint mip, uint width, uint height, ReadOnlySpan<byte> bytes);

/// <summary>
/// A world held on the device (Docs/xslang/spine.md §12.3, Docs/engine.md step 6): its archetype storage, its meta,
/// every list, <c>pool Buffer</c>, relation type's rows and kept surface pool's textures (multi-frame and History,
/// both halves), copied on the device as the last frame left them, with the clock it last ran at and every History
/// pool's parity. Putting one back is a carry from it (<see cref="SpineCarry"/>), so it goes back into the plan it
/// came from or, by name and format, into a recompiled one. The host may spill it to host memory
/// (<see cref="SpineSnapshotImage"/>) after an asynchronous readback; a snapshot is reference-counted so the slot, a
/// carry and a readback can each hold it.
/// </summary>
internal sealed class SpineSnapshot : ISpineState, IDisposable
{
    private readonly Buffer[] _lists;
    private readonly ulong[] _sourceLists;
    private readonly Dictionary<string, Buffer> _buffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _sourceBuffers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Buffer> _relations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfaces;
    private readonly Dictionary<string, bool> _surfaceHistory;
    private readonly IReadOnlyList<SpineSurfaceTexture> _surfaceTextures;
    private readonly long _poolBytes;
    private readonly IReadOnlyList<SpineSnapshotSection> _sections;
    private int _refs = 1;
    private bool _disposed;

    private SpineSnapshot(SpineWorldShape shape, SpineClock clock, long poolBytes, (Buffer World, Buffer Meta, Buffer Entities, Buffer Archetypes) world, Buffer[] lists,
        ulong[] sourceLists, Dictionary<string, Buffer> buffers, Dictionary<string, ulong> sourceBuffers, Dictionary<string, Buffer> relations,
        Dictionary<string, Texture?[]> surfaces, Dictionary<string, bool> surfaceHistory)
    {
        Shape = shape;
        Clock = clock;
        _poolBytes = poolBytes;
        (World, WorldMeta, Entities, Archetypes) = world;
        _lists = lists;
        _sourceLists = sourceLists;
        _buffers = buffers;
        _sourceBuffers = sourceBuffers;
        _relations = relations;
        _surfaces = surfaces;
        _surfaceHistory = surfaceHistory;
        var sections = new List<SpineSnapshotSection> 
        {
            new(SpineBackupPart.World, 0, "world", World), new(SpineBackupPart.Meta, 0, "meta", WorldMeta),
            new(SpineBackupPart.Entities, 0, "entities", Entities), new(SpineBackupPart.Archetypes, 0, "archetypes", Archetypes),
        };
        for (int i = 0; i < lists.Length; i++)
            sections.Add(new SpineSnapshotSection(SpineBackupPart.List, i, shape.Lists[i].Name, lists[i]));
        for (int i = 0; i < shape.Buffers.Count; i++)
            if (buffers.TryGetValue(shape.Buffers[i].Name, out Buffer? buffer))
                sections.Add(new SpineSnapshotSection(SpineBackupPart.Buffer, i, shape.Buffers[i].Name, buffer));
        for (int i = 0; i < shape.Relations.Count; i++)
            if (relations.TryGetValue(shape.Relations[i].Name, out Buffer? rows))
                sections.Add(new SpineSnapshotSection(SpineBackupPart.Relation, i, shape.Relations[i].Name, rows));
        _sections = sections;
        var textures = new List<SpineSurfaceTexture>();
        for (int p = 0; p < shape.Surfaces.Count; p++)
        {
            SpineBackupSurface pool = shape.Surfaces[p];
            if (!surfaces.TryGetValue(pool.Name, out Texture?[]? slots))
                continue;
            int baseOrdinal = SpineSurfaceMatch.BaseOrdinal(shape.Surfaces, p);
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] is { } texture)
                    textures.Add(new SpineSurfaceTexture(baseOrdinal + i, pool, i, texture));
        }
        _surfaceTextures = textures;
        var histories = new List<SpineBackupHistory>();
        foreach (SpineBackupSurface pool in shape.Surfaces)
            if (pool.History && surfaces.ContainsKey(pool.Name))
                histories.Add(new SpineBackupHistory(pool.Name, surfaceHistory.GetValueOrDefault(pool.Name)));
        Histories = histories;
        long raw = 0;
        foreach (SpineSnapshotSection section in sections)
            raw += section.Buffer.Size;
        foreach (SpineSurfaceTexture texture in textures)
            raw += SpineSurfaceMatch.TextureBytes(texture.Texture);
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
    public Buffer Entities { get; }
    public Buffer Archetypes { get; }
    public Buffer ListBuffer(int list) => _lists[list];
    public ulong ListAddress(int list) => _sourceLists[list];
    public Buffer? BufferOf(string name) => _buffers.GetValueOrDefault(name);
    public ulong BufferAddress(string name) => _sourceBuffers.GetValueOrDefault(name);
    public Buffer? RelationRows(string name) => _relations.GetValueOrDefault(name);
    public Texture?[]? SurfaceSlots(string name) => _surfaces.GetValueOrDefault(name);
    public bool HistoryFlipped(string name) => _surfaceHistory.GetValueOrDefault(name);
    public long PoolBytes => _poolBytes;
    public long RawBytes { get; }
    public IReadOnlyList<SpineSnapshotSection> Sections => _sections;
    public IReadOnlyList<SpineSurfaceTexture> SurfaceTextures => _surfaceTextures;
    public IReadOnlyList<SpineBackupHistory> Histories { get; }
    public IReadOnlyList<ulong> ListAddressList { get; }
    public IReadOnlyList<SpineBackupBufferAddress> BufferAddressList { get; }

    /// <summary>What <see cref="Take"/> would copy of <paramref name="from"/>'s world, in bytes.</summary>
    public static long BytesOf(SpineWorldShape shape, SpinePools from)
    {
        long bytes = (long)from.World.Size + from.WorldMeta.Size + from.Entities.Size + from.Archetypes.Size;
        for (int i = 0; i < shape.Lists.Count; i++)
            bytes += Scratch(shape, i) ? 0 : from.ListBuffer(i).Size;
        foreach (SpineBufferSlot slot in shape.Buffers)
            bytes += from.BufferOf(slot.Name)?.Size ?? 0;
        foreach (SpineRelationSlot slot in shape.Relations)
            bytes += from.RelationRows(slot.Name)?.Size ?? 0;
        foreach (SpineBackupSurface pool in shape.Surfaces)
            if (pool.Kept && from.SurfaceSlots(pool.Name) is { } slots)
                foreach (Texture? texture in slots)
                    bytes += texture is null ? 0 : SpineSurfaceMatch.TextureBytes(texture);
        return bytes;
    }

    /// <summary>A copy of <paramref name="from"/>'s world, recorded into <paramref name="cmd"/>, which must be submitted before anything else is made on the device.</summary>
    public static SpineSnapshot Take(GraphicsDevice device, CommandBuffer cmd, SpineWorldShape shape, SpineClock clock, SpinePools from)
    {
        var world = (World: Like(device, from.World), Meta: Like(device, from.WorldMeta), Entities: Like(device, from.Entities), Archetypes: Like(device, from.Archetypes));
        var lists = new Buffer[shape.Lists.Count];
        var sourceLists = new ulong[shape.Lists.Count];
        for (int i = 0; i < lists.Length; i++)
        {
            lists[i] = Like(device, from.ListBuffer(i), Scratch(shape, i) ? 16u : null);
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
        var surfaces = new Dictionary<string, Texture?[]>(StringComparer.Ordinal);
        var surfaceHistory = new Dictionary<string, bool>(StringComparer.Ordinal);
        var textureCopies = new List<(Texture From, Texture To)>();
        foreach (SpineBackupSurface pool in shape.Surfaces)
        {
            if (!pool.Kept || from.SurfaceSlots(pool.Name) is not { } slots)
                continue;
            Texture?[] copies = new Texture?[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] is not { } source)
                    continue;
                Texture cloned = SpineAlloc.Texture2D(device, $"spine:snapshot:{pool.Name}[{i}]", $"the snapshot of surface {pool.Name}[{i}]",
                    source.Width, source.Height, source.Format, TextureUsageFlags.Sampler, levels: source.LevelCount);
                copies[i] = cloned;
                textureCopies.Add((source, cloned));
            }
            surfaces[pool.Name] = copies;
            if (pool.History)
                surfaceHistory[pool.Name] = from.HistoryFlipped(pool.Name);
        }
        var snapshot = new SpineSnapshot(shape, clock, from.PoolBytes, world, lists, sourceLists, buffers, sourceBuffers, relations,
            surfaces, surfaceHistory);
        CopyPass copy = cmd.BeginCopyPass();
        Copy(copy, from.World, world.World);
        Copy(copy, from.WorldMeta, world.Meta);
        Copy(copy, from.Entities, world.Entities);
        Copy(copy, from.Archetypes, world.Archetypes);
        for (int i = 0; i < lists.Length; i++)
            if (!Scratch(shape, i))
                Copy(copy, from.ListBuffer(i), lists[i]);
        foreach ((string name, Buffer buffer) in buffers)
            Copy(copy, from.BufferOf(name)!, buffer);
        foreach ((string name, Buffer rows) in relations)
            Copy(copy, from.RelationRows(name)!, rows);
        foreach ((Texture sourceTex, Texture targetTex) in textureCopies)
            SpineSurfaceMatch.CopyTexture(copy, sourceTex, targetTex);
        cmd.EndCopyPass(copy);
        return snapshot;
    }

    /// <summary>Builds device buffers and textures for <paramref name="image"/> (Docs/engine.md step 6), staging each section's bytes in.</summary>
    public static SpineSnapshot Materialize(GraphicsDevice device, SpineSnapshotImage image, Action<Buffer, byte[]> stage, SpineTextureStage stageTexture)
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
        Buffer Whole(SpineBackupPart part, string name) => Make(Section(part, 0, name), name);
        var world = (Whole(SpineBackupPart.World, "world buffer"), Whole(SpineBackupPart.Meta, "world meta"),
            Whole(SpineBackupPart.Entities, "entity tables"), Whole(SpineBackupPart.Archetypes, "archetype records"));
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

        var flips = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (SpineBackupHistory history in image.Histories)
            flips[history.Pool] = history.Flipped;
        var surfaces = new Dictionary<string, Texture?[]>(StringComparer.Ordinal);
        var surfaceHistory = new Dictionary<string, bool>(StringComparer.Ordinal);
        for (int p = 0; p < shape.Surfaces.Count; p++)
        {
            SpineBackupSurface pool = shape.Surfaces[p];
            if (!pool.Kept)
                continue;
            Texture?[] slots = new Texture?[pool.Slots];
            bool any = false;
            int baseOrdinal = SpineSurfaceMatch.BaseOrdinal(shape.Surfaces, p);
            for (int s = 0; s < slots.Length; s++)
            {
                if (!lookup.TryGetValue((SpineBackupPart.Surface, baseOrdinal + s), out SpineSnapshotImage.Section? section))
                    continue;
                any = true;
                Texture texture = SpineAlloc.Texture2D(device, $"spine:snapshot:{pool.Name}[{s}]", $"the snapshot of surface {pool.Name}[{s}]",
                    (uint)section.Width, (uint)section.Height, SpineSurfaceMatch.ParseFormat(pool.Format), TextureUsageFlags.Sampler,
                    levels: (uint)Math.Max(1, pool.Mips));
                byte[] bytes = image.Unpack(section);
                int offset = 0;
                for (int level = 0; level < texture.LevelCount; level++)
                {
                    uint lw = SpineSurfaceMatch.LevelWidth(texture, level), lh = SpineSurfaceMatch.LevelHeight(texture, level);
                    int length = (int)SpineSurfaceMatch.LevelBytes(texture.Format, lw, lh);
                    if (offset + length > bytes.Length)
                        throw new InvalidOperationException($"the snapshot of surface {pool.Name}[{s}] is short at mip {level}");
                    stageTexture(texture, (uint)level, lw, lh, bytes.AsSpan(offset, length));
                    offset += length;
                }
                if (offset != bytes.Length)
                    throw new InvalidOperationException($"the snapshot of surface {pool.Name}[{s}] has {bytes.Length - offset} bytes past its mips");
                slots[s] = texture;
            }
            if (any)
            {
                surfaces[pool.Name] = slots;
                if (pool.History)
                    surfaceHistory[pool.Name] = flips.GetValueOrDefault(pool.Name);
            }
        }

        var sourceLists = new ulong[shape.Lists.Count];
        for (int i = 0; i < sourceLists.Length && i < image.ListAddresses.Count; i++)
            sourceLists[i] = image.ListAddresses[i];
        var sourceBuffers = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (SpineBackupBufferAddress address in image.BufferAddresses)
            sourceBuffers[address.Name] = address.Address;
        return new SpineSnapshot(shape, image.Clock, image.PoolBytes, world, lists, sourceLists, buffers, sourceBuffers, relations,
            surfaces, surfaceHistory);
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
        Entities.Dispose();
        Archetypes.Dispose();
        foreach (Buffer list in _lists)
            list.Dispose();
        foreach (Buffer buffer in _buffers.Values)
            buffer.Dispose();
        foreach (Buffer rows in _relations.Values)
            rows.Dispose();
        foreach (Texture?[] slots in _surfaces.Values)
            foreach (Texture? texture in slots)
                texture?.Dispose();
    }

    /// <summary>The WORLD tree's listing is worked out anew each time it is asked: its lists are only stood in for.</summary>
    private static bool Scratch(SpineWorldShape shape, int list) => SpineWorldList.IsStep(shape.Lists[list].Name);

    private static Buffer Like(GraphicsDevice device, Buffer of, uint? bytes = null) =>
        SpineAlloc.Buffer(device, $"spine:snapshot:{of.Name}", $"the snapshot of {of.Name}", bytes ?? of.Size,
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
