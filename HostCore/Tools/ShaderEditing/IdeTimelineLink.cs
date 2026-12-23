using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The TIMELINE panel (<c>ide.timeline</c>) across the bridge: the marks the world doesn't have yet, up to
/// <see cref="MostSent"/> a frame, the names when they change, the rows there are, and the events that wait. The world says
/// how far it has them; layout, zoom, hit testing and drawing are its own, and a seek comes back as any other request.
/// </summary>
internal sealed class IdeTimelineLink
{
    private const int MostSent = 4096, NameChars = 32;

    private static readonly InboxId<IdeDockRow> AtInbox = new("ideTimelineAt");
    private static readonly InboxId<TimelineMark> MarksInbox = new("ideTimelineMarks");
    private static readonly InboxId<IdeGameRow.Words> NamesInbox = new("ideTimelineNames");
    private static readonly InboxId<IdeGameRow.Words> RowsInbox = new("ideTimelineRows");
    private static readonly InboxId<uint> RowNumbersInbox = new("ideTimelineRowNumbers");
    private static readonly InboxId<IdeDockRow> WaitsInbox = new("ideTimelineWaits");
    private static readonly OutboxId<uint> AckOutbox = new("ideTimelineAck");
    private static readonly (uint, string)[] FixedRows =
    [
        (TimelineCollect.InputRow, "Input"), (TimelineCollect.SoundRow, "Sounds"), (TimelineCollect.MusicRow, "Music"),
        (TimelineCollect.BeatRow, "Beats"), (TimelineCollect.SpawnRow, "Spawned"), (TimelineCollect.DeleteRow, "Deleted"),
    ];

    private uint _edit, _have, _names;

    /// <summary>The game's timeline to show; null while none runs.</summary>
    public TimelineCollect? Source { get; set; }

    /// <summary>The world was made again: it has nothing.</summary>
    public void Restart() => (_edit, _have, _names) = (0, 0, 0);

    public void Read(IGpuBridge bridge)
    {
        if (bridge.ReadOutbox(AckOutbox) is { Length: >= 3 } ack)
            (_edit, _have, _names) = (ack[0], ack[1], ack[2]);
    }

    public void Send(IGpuBridge bridge)
    {
        Span<IdeDockRow> at = bridge.WriteInbox(AtInbox, 3);
        at.Clear();
        if (Source is not { Record: var record } source)
            return;
        record.Dropped(_edit);
        uint from = Math.Clamp(Math.Min(_have, record.Cut), record.First, record.End);
        int count = (int)Math.Min(record.End - from, MostSent);
        Span<TimelineMark> marks = bridge.WriteInbox(MarksInbox, count);
        for (int i = 0; i < count; i++)
            marks[i] = record[from + (uint)i];

        List<(uint Row, string Name)> rows = [.. FixedRows, .. source.EventRows];
        Span<IdeGameRow.Words> rowNames = bridge.WriteInbox(RowsInbox, rows.Count);
        Span<uint> rowNumbers = bridge.WriteInbox(RowNumbersInbox, rows.Count);
        for (int i = 0; i < rows.Count; i++)
            (rowNumbers[i], rowNames[i]) = (rows[i].Row, Words(rows[i].Name));

        Span<IdeDockRow> waits = bridge.WriteInbox(WaitsInbox, source.Waits.Count);
        for (int i = 0; i < waits.Length; i++)
            waits[i] = new IdeDockRow(BitConverter.SingleToUInt32Bits(source.Waits[i].Due), source.Waits[i].What, source.Waits[i].Count, 0);

        if (_names != record.NamesNumber + 1)
        {
            Span<IdeGameRow.Words> names = bridge.WriteInbox(NamesInbox, record.Names.Count);
            for (int i = 0; i < names.Length; i++)
                names[i] = Words(record.Names[i]);
        }

        at[0] = new IdeDockRow(record.Edit, record.Cut, record.First, record.End);
        at[1] = new IdeDockRow(from, (uint)count, record.NamesNumber, (uint)record.Names.Count);
        at[2] = new IdeDockRow((uint)rows.Count, (uint)waits.Length, BitConverter.SingleToUInt32Bits(record.Start ?? 0f), 0);
    }

    /// <summary>A name in the font's characters, its end cut when it is long.</summary>
    private static IdeGameRow.Words Words(string name) =>
        IdeGameRow.Words.Of(IdeRowsBuilder.Plain(name.Length <= NameChars ? name : $"{name[..(NameChars - 2)]}.."));
}
