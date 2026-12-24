using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// A snapshot kept in host RAM (Docs/engine.md step 6): the source plan's shape and identity, the clock it last ran at,
/// the original buffer addresses and every buffer's bytes compressed with <see cref="WorldPack"/>. Restoring one
/// (<see cref="SpineSnapshot.Materialize"/>) uploads it to device buffers and carries it as a device snapshot would.
/// </summary>
internal sealed class SpineSnapshotImage
{
    public sealed record Section(SpineBackupPart Part, int Index, string Name, int RawBytes, int Width, int Height, byte[] Packed);

    public SpineSnapshotImage(SpineWorldShape shape, SpineClock clock, long poolBytes, IReadOnlyList<ulong> listAddresses,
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
        Held = sections.FirstOrDefault(s => s.Part == SpineBackupPart.Meta) is { } meta
            && MemoryMarshal.Cast<byte, uint>(Unpack(meta))[SpineWorldLayout.HeldWord] != 0u;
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

    /// <summary>Whether the world stood held halfway through a frame, for want of room (Docs/xslang/spine.md §10.6), as it was copied.</summary>
    public bool Held { get; }

    public byte[] Unpack(Section section) => WorldPack.Unpack(section.Packed, section.RawBytes);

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
        Section[] sections = [.. backup.Sections.Select(s =>
            new Section(s.Part, s.Index, s.Name, s.Bytes.Length, s.Width, s.Height, WorldPack.Pack(s.Bytes)))];
        var clock = new SpineClock(backup.Clock.Frame, backup.Clock.Time, backup.Clock.Dt, backup.Clock.Beat);
        return new SpineSnapshotImage(shape, clock, backup.PoolBytes, backup.ListAddresses, backup.BufferAddresses, backup.Fills, backup.Histories, sections);
    }
}
