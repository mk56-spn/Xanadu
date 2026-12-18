using System;
using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Storage;

namespace Xanadu.Spine;

/// <summary>
/// A snapshot kept in host RAM (Docs/engine.md step 6): the source plan's shape and identity, the clock it last ran at,
/// the original buffer addresses and every buffer's bytes compressed with <see cref="WorldPack"/>. Restoring one
/// (<see cref="SpineSnapshot.Materialize"/>) uploads it to device buffers and carries it as a device snapshot would.
/// </summary>
internal sealed class SpineSnapshotImage
{
    public sealed record Section(SpineBackupPart Part, int Index, string Name, int RawBytes, int Width, int Height, byte[] Packed);

    private SpineSnapshotImage(SpineWorldShape shape, SpineClock clock, long poolBytes, IReadOnlyList<ulong> listAddresses,
        IReadOnlyList<SpineBackupBufferAddress> bufferAddresses, IReadOnlyList<SpineBackupFill> fills,
        IReadOnlyList<SpineBackupHistory> histories, IReadOnlyList<Section> sections)
    {
        Shape = shape;
        Clock = clock;
        PoolBytes = poolBytes;
        ListAddresses = listAddresses;
        BufferAddresses = bufferAddresses;
        Fills = fills;
        Histories = histories;
        Sections = sections;
        long bytes = 0, raw = 0;
        foreach (Section section in sections)
        {
            bytes += section.Packed.Length;
            raw += section.RawBytes;
        }
        Bytes = bytes;
        RawBytes = raw;
    }

    public SpineWorldShape Shape { get; }
    public SpineClock Clock { get; }
    public long PoolBytes { get; }
    public IReadOnlyList<ulong> ListAddresses { get; }
    public IReadOnlyList<SpineBackupBufferAddress> BufferAddresses { get; }
    public IReadOnlyList<SpineBackupFill> Fills { get; }
    public IReadOnlyList<SpineBackupHistory> Histories { get; }
    public IReadOnlyList<Section> Sections { get; }

    /// <summary>Bytes this image takes in RAM (compressed).</summary>
    public long Bytes { get; }

    /// <summary>Bytes the world's buffers and surfaces hold uncompressed.</summary>
    public long RawBytes { get; }

    public byte[] Unpack(Section section) => WorldPack.Unpack(section.Packed, section.RawBytes);

    /// <summary>Packs raw sections; safe to call on a worker thread (no device or shared state is touched).</summary>
    public static SpineSnapshotImage Pack(SpineWorldShape shape, SpineClock clock, long poolBytes, IReadOnlyList<ulong> listAddresses,
        IReadOnlyList<SpineBackupBufferAddress> bufferAddresses, IReadOnlyList<SpineBackupFill> fills,
        IReadOnlyList<SpineBackupHistory> histories,
        IReadOnlyList<(SpineBackupPart Part, int Index, string Name, int Width, int Height, byte[] Bytes)> raw)
    {
        var sections = new Section[raw.Count];
        for (int i = 0; i < raw.Count; i++)
        {
            (SpineBackupPart part, int index, string name, int width, int height, byte[] bytes) = raw[i];
            sections[i] = new Section(part, index, name, bytes.Length, width, height, WorldPack.Pack(bytes));
        }
        return new SpineSnapshotImage(shape, clock, poolBytes, listAddresses, bufferAddresses, fills, histories, sections);
    }

    /// <summary>The world as a portable backup (Docs/engine.md step 6), with its tape left for the host to fill.</summary>
    public SpineBackup ToBackup() => new(
        Shape.Id,
        Shape.ToBackupLayout(),
        new SpineBackupClock(Clock.Frame, Clock.Time, Clock.Dt, Clock.Beat),
        PoolBytes,
        ListAddresses,
        BufferAddresses,
        new SpineBackupTape([], true),
        Fills,
        Histories,
        [.. Sections.Select(s => new SpineBackupSection(s.Part, s.Index, s.Name, Unpack(s), s.Width, s.Height))]);

    /// <summary>Makes an in-RAM snapshot from a world backup (one loaded from disk, or one just exported).</summary>
    public static SpineSnapshotImage FromBackup(SpineBackup backup)
    {
        SpineWorldShape shape = SpineWorldShape.Of(backup.Layout);
        var raw = new List<(SpineBackupPart, int, string, int, int, byte[])>(backup.Sections.Count);
        foreach (SpineBackupSection section in backup.Sections)
            raw.Add((section.Part, section.Index, section.Name, section.Width, section.Height, section.Bytes));
        var clock = new SpineClock(backup.Clock.Frame, backup.Clock.Time, backup.Clock.Dt, backup.Clock.Beat);
        return Pack(shape, clock, backup.PoolBytes, backup.ListAddresses, backup.BufferAddresses, backup.Fills, backup.Histories, raw);
    }
}
