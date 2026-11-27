using System.IO;
using Xanadu.Model.Levels;

namespace Xanadu.Serialisation.Levels;

/// <summary>The XMF records of a map's placed items, one per item, little-endian: pads, updrafts, dash enders, teleporters, saws, and the cells of blocks and spikes.</summary>
internal static class XmfItemRecords
{
    /// <summary>A pad: its centre, its launch speed, its time (-1 fires on touch), then when it is in the level.</summary>
    internal static void WritePad(BinaryWriter writer, PadDocument pad)
    {
        writer.Write(pad.X);
        writer.Write(pad.Y);
        writer.Write(pad.Speed);
        writer.Write(pad.TimeMs);
        writer.Write(pad.FromMs);
        writer.Write(pad.ToMs);
    }

    internal static PadDocument ReadPad(BinaryReader reader)
    {
        var pad = new PadDocument { X = reader.ReadSingle(), Y = reader.ReadSingle(), Speed = reader.ReadSingle(), TimeMs = reader.ReadInt64() };
        if (XmfRecords.More(reader))
            pad = new PadDocument { X = pad.X, Y = pad.Y, Speed = pad.Speed, TimeMs = pad.TimeMs, FromMs = reader.ReadInt64(), ToMs = reader.ReadInt64() };
        if (!float.IsFinite(pad.X) || !float.IsFinite(pad.Y) || !float.IsFinite(pad.Speed))
            throw new FormatException("XMF pad is not on the field.");
        return pad;
    }

    /// <summary>An updraft: its emitter's centre, then its hover height.</summary>
    internal static void WriteDraft(BinaryWriter writer, DraftDocument draft)
    {
        writer.Write(draft.X);
        writer.Write(draft.Y);
        writer.Write(draft.Height);
    }

    internal static DraftDocument ReadDraft(BinaryReader reader)
    {
        var draft = new DraftDocument { X = reader.ReadSingle(), Y = reader.ReadSingle(), Height = reader.ReadSingle() };
        if (!float.IsFinite(draft.X) || !float.IsFinite(draft.Y) || !float.IsFinite(draft.Height))
            throw new FormatException("XMF draft is not on the field.");
        return draft;
    }

    /// <summary>A dash ender: its centre, then when it is in the level.</summary>
    internal static void WriteDashStop(BinaryWriter writer, DashStopDocument stop)
    {
        writer.Write(stop.X);
        writer.Write(stop.Y);
        writer.Write(stop.FromMs);
        writer.Write(stop.ToMs);
    }

    internal static DashStopDocument ReadDashStop(BinaryReader reader)
    {
        var stop = new DashStopDocument { X = reader.ReadSingle(), Y = reader.ReadSingle() };
        if (XmfRecords.More(reader))
            stop = new DashStopDocument { X = stop.X, Y = stop.Y, FromMs = reader.ReadInt64(), ToMs = reader.ReadInt64() };
        if (!float.IsFinite(stop.X) || !float.IsFinite(stop.Y))
            throw new FormatException("XMF dash ender is not on the field.");
        return stop;
    }

    /// <summary>A teleporter: its entry, its exit, then when it is in the level.</summary>
    internal static void WriteTeleporter(BinaryWriter writer, TeleporterDocument teleporter)
    {
        writer.Write(teleporter.X);
        writer.Write(teleporter.Y);
        writer.Write(teleporter.ExitX);
        writer.Write(teleporter.ExitY);
        writer.Write(teleporter.FromMs);
        writer.Write(teleporter.ToMs);
    }

    internal static TeleporterDocument ReadTeleporter(BinaryReader reader)
    {
        var teleporter = new TeleporterDocument
        {
            X = reader.ReadSingle(), Y = reader.ReadSingle(), ExitX = reader.ReadSingle(), ExitY = reader.ReadSingle(),
            FromMs = reader.ReadInt64(), ToMs = reader.ReadInt64(),
        };
        if (!float.IsFinite(teleporter.X) || !float.IsFinite(teleporter.Y) || !float.IsFinite(teleporter.ExitX) || !float.IsFinite(teleporter.ExitY))
            throw new FormatException("XMF teleporter is not on the field.");
        return teleporter;
    }

    /// <summary>A saw: its centre.</summary>
    internal static void WriteSaw(BinaryWriter writer, SawDocument saw)
    {
        writer.Write(saw.X);
        writer.Write(saw.Y);
    }

    internal static SawDocument ReadSaw(BinaryReader reader)
    {
        var saw = new SawDocument { X = reader.ReadSingle(), Y = reader.ReadSingle() };
        if (!float.IsFinite(saw.X) || !float.IsFinite(saw.Y))
            throw new FormatException("XMF saw is not on the field.");
        return saw;
    }

    /// <summary>A block's or a spike's cell: its top-left corner, then its size.</summary>
    internal static void WriteCell(BinaryWriter writer, CellDocument cell)
    {
        writer.Write(cell.X);
        writer.Write(cell.Y);
        writer.Write(cell.Width);
        writer.Write(cell.Height);
    }

    internal static CellDocument ReadCell(BinaryReader reader)
    {
        var cell = new CellDocument { X = reader.ReadSingle(), Y = reader.ReadSingle(), Width = reader.ReadSingle(), Height = reader.ReadSingle() };
        if (!float.IsFinite(cell.X) || !float.IsFinite(cell.Y) || !(cell.Width > 0) || !(cell.Height > 0))
            throw new FormatException("XMF cell is not on the field.");
        return cell;
    }
}
