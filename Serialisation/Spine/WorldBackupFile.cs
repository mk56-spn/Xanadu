using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Xanadu.Core.Storage;

namespace Xanadu.Serialisation.Spine;

/// <summary>
/// A world backup's file (<c>.world</c>, Docs/engine.md step 6): bytes in and out, no paths. Little-endian binary:
/// <c>XWB9</c>, the plan's identity, the world's layout (including its surface pools), clock, tape, original buffer
/// addresses and history parity, then every buffer's and kept surface texture's bytes compressed with
/// <see cref="WorldPack"/>. Reading is bounded by the file's own length so a damaged file fails with
/// <see cref="InvalidDataException"/>.
/// </summary>
public static class WorldBackupFile
{
    private static readonly byte[] Magic = "XWB9"u8.ToArray();
    private const int MostSlots = 1 << 16;

    public static byte[] Write(SpineBackup backup)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        w.Write(backup.PlanId);
        w.Write(backup.Clock.Frame);
        w.Write(backup.Clock.Time);
        w.Write(backup.Clock.Dt);
        w.Write(backup.Clock.Beat);
        WriteTape(w, backup.Tape);
        w.Write(backup.PoolBytes);
        w.Write(backup.Fills.Count);
        foreach (SpineBackupFill fill in backup.Fills)
        {
            w.Write(fill.Pool);
            w.Write(fill.Count);
        }
        w.Write(backup.Histories.Count);
        foreach (SpineBackupHistory history in backup.Histories)
        {
            w.Write(history.Pool);
            w.Write(history.Flipped);
        }
        WriteLayout(w, backup.Layout);
        w.Write(backup.ListAddresses.Count);
        foreach (ulong address in backup.ListAddresses)
            w.Write(address);
        w.Write(backup.BufferAddresses.Count);
        foreach (SpineBackupBufferAddress address in backup.BufferAddresses)
        {
            w.Write(address.Name);
            w.Write(address.Address);
        }
        w.Write(backup.Sections.Count);
        foreach (SpineBackupSection section in backup.Sections)
        {
            w.Write((byte)section.Part);
            w.Write(section.Index);
            w.Write(section.Name);
            w.Write(section.Width);
            w.Write(section.Height);
            byte[] packed = WorldPack.Pack(section.Bytes);
            w.Write(section.Bytes.Length);
            w.Write(packed.Length);
            w.Write(packed);
        }
        w.Flush();
        return stream.ToArray();
    }

    public static SpineBackup Read(byte[] bytes)
    {
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.UTF8, leaveOpen: false);
            if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
                throw new InvalidDataException("not a world backup (no XWB9 at its start)");
            string planId = reader.ReadString();
            var clock = new SpineBackupClock(reader.ReadUInt32(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            SpineBackupTape tape = ReadTape(reader, bytes.Length);
            long poolBytes = reader.ReadInt64();
            int fillCount = Count(reader, "fills");
            var fills = new SpineBackupFill[fillCount];
            for (int i = 0; i < fillCount; i++)
                fills[i] = new SpineBackupFill(reader.ReadString(), reader.ReadInt32());
            int historyCount = Count(reader, "history pools");
            var histories = new SpineBackupHistory[historyCount];
            for (int i = 0; i < historyCount; i++)
                histories[i] = new SpineBackupHistory(reader.ReadString(), reader.ReadBoolean());
            SpineBackupLayout layout = ReadLayout(reader);
            int listCount = Count(reader, "list addresses");
            var listAddresses = new ulong[listCount];
            for (int i = 0; i < listCount; i++)
                listAddresses[i] = reader.ReadUInt64();
            int bufferCount = Count(reader, "buffer addresses");
            var bufferAddresses = new SpineBackupBufferAddress[bufferCount];
            for (int i = 0; i < bufferCount; i++)
            {
                string name = reader.ReadString();
                bufferAddresses[i] = new SpineBackupBufferAddress(name, reader.ReadUInt64());
            }
            int sectionCount = Count(reader, "sections");
            var sections = new SpineBackupSection[sectionCount];
            for (int i = 0; i < sectionCount; i++)
            {
                var part = (SpineBackupPart)reader.ReadByte();
                if (!Enum.IsDefined(part))
                    throw new InvalidDataException($"unknown section part {(byte)part}");
                int index = reader.ReadInt32();
                string name = reader.ReadString();
                int width = reader.ReadInt32();
                int height = reader.ReadInt32();
                if (width < 0 || height < 0 || width > MostSlots || height > MostSlots)
                    throw new InvalidDataException($"a section claims a {width}x{height} texture");
                int rawLength = reader.ReadInt32();
                int packedLength = reader.ReadInt32();
                if (rawLength < 0 || rawLength > (1 << 30) || packedLength < 0 || packedLength > bytes.Length - reader.BaseStream.Position)
                    throw new InvalidDataException($"a section claims {rawLength} raw and {packedLength} packed bytes");
                byte[] packed = reader.ReadBytes(packedLength);
                if (packed.Length != packedLength)
                    throw new InvalidDataException("the file ends inside a section");
                byte[] raw = rawLength == 0 ? [] : WorldPack.Unpack(packed, rawLength);
                if (raw.Length != rawLength)
                    throw new InvalidDataException($"a section says {rawLength} bytes but holds {raw.Length}");
                sections[i] = new SpineBackupSection(part, index, name, raw, width, height);
            }
            if (reader.BaseStream.Position != bytes.Length)
                throw new InvalidDataException("the file holds bytes past its last section");
            return new SpineBackup(planId, layout, clock, poolBytes, listAddresses, bufferAddresses, tape, fills, histories, sections);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("the world backup is truncated", exception);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentOutOfRangeException or OverflowException or OutOfMemoryException)
        {
            throw new InvalidDataException("the world backup is damaged", exception);
        }
    }

    private static void WriteTape(BinaryWriter w, SpineBackupTape tape)
    {
        w.Write(tape.FromStart);
        byte[] raw = WorldBackupTape.Encode(tape.Frames);
        byte[] packed = WorldPack.Pack(raw);
        w.Write(raw.Length);
        w.Write(packed.Length);
        w.Write(packed);
    }

    private static SpineBackupTape ReadTape(BinaryReader r, int fileLength)
    {
        bool fromStart = r.ReadBoolean();
        int rawLength = r.ReadInt32(), packedLength = r.ReadInt32();
        if (rawLength < 0 || rawLength > (1 << 30) || packedLength < 0 || packedLength > fileLength - r.BaseStream.Position)
            throw new InvalidDataException($"the tape claims {rawLength} raw and {packedLength} packed bytes");
        byte[] packed = r.ReadBytes(packedLength);
        if (packed.Length != packedLength)
            throw new InvalidDataException("the file ends inside its tape");
        byte[] raw = rawLength == 0 ? [] : WorldPack.Unpack(packed, rawLength);
        if (raw.Length != rawLength)
            throw new InvalidDataException($"the tape says {rawLength} bytes but holds {raw.Length}");
        return new SpineBackupTape(WorldBackupTape.Decode(raw), fromStart);
    }

    private static void WriteLayout(BinaryWriter w, SpineBackupLayout layout)
    {
        w.Write(layout.Ids);
        w.Write(layout.CpuIds);
        w.Write(layout.Components);
        w.Write(layout.Tags);
        w.Write(layout.Queries);
        w.Write(layout.Archetypes);
        w.Write(layout.Commands);
        w.Write(layout.ValueBytes);
        w.Write(layout.DeclaredPoolBytes);
        w.Write(layout.Notes.Count);
        foreach (int note in layout.Notes)
            w.Write(note);
        w.Write(layout.ComponentSlots.Count);
        foreach (SpineBackupComponent component in layout.ComponentSlots)
        {
            w.Write(component.Name);
            w.Write(component.Kind);
            w.Write(component.Stride);
            WriteFields(w, component.Fields);
            w.Write(component.Uncompared);
        }
        w.Write(layout.TagSlots.Count);
        foreach (SpineBackupTag tag in layout.TagSlots)
        {
            w.Write(tag.Name);
            w.Write(tag.Kind);
        }
        w.Write(layout.Prefabs.Count);
        foreach (SpineBackupPrefab prefab in layout.Prefabs)
        {
            w.Write(prefab.Name);
            w.Write(prefab.Number);
            w.Write(prefab.Span);
        }
        w.Write(layout.Lists.Count);
        foreach (SpineBackupList list in layout.Lists)
        {
            w.Write(list.Name);
            w.Write(list.Type);
            w.Write(list.Stride);
            w.Write(list.Capacity);
        }
        w.Write(layout.Buffers.Count);
        foreach (SpineBackupBuffer buffer in layout.Buffers)
        {
            w.Write(buffer.Name);
            w.Write(buffer.Type);
            w.Write(buffer.Stride);
            w.Write(buffer.Count);
            w.Write(buffer.Rows);
            WriteOptional(w, buffer.File);
            WriteOptional(w, buffer.Asset);
            WriteFields(w, buffer.Fields);
            w.Write(buffer.Uncompared);
        }
        w.Write(layout.Relations.Count);
        foreach (SpineBackupRelation relation in layout.Relations)
        {
            w.Write(relation.Name);
            w.Write(relation.Key);
            w.Write(relation.KeyType);
            w.Write(relation.Stride);
            w.Write(relation.Capacity);
        }
        w.Write(layout.Surfaces.Count);
        foreach (SpineBackupSurface surface in layout.Surfaces)
        {
            w.Write(surface.Name);
            w.Write(surface.Format);
            w.Write(surface.Width);
            w.Write(surface.Height);
            w.Write(surface.ScreenSized);
            w.Write(surface.Mips);
            w.Write(surface.DepthStencil);
            w.Write(surface.MultiFrame);
            w.Write(surface.History);
            w.Write(surface.Count);
        }
        w.Write(layout.Modules.Count);
        foreach (string module in layout.Modules)
            w.Write(module);
    }

    private static void WriteFields(BinaryWriter w, IReadOnlyList<SpineBackupField> fields)
    {
        w.Write(fields.Count);
        foreach (SpineBackupField field in fields)
        {
            w.Write(field.Name);
            w.Write(field.Offset);
            w.Write(field.Size);
            w.Write(field.Whole);
            w.Write(field.Signed);
        }
    }

    private static SpineBackupField[] ReadFields(BinaryReader r)
    {
        var fields = new SpineBackupField[Count(r, "fields")];
        for (int f = 0; f < fields.Length; f++)
            fields[f] = new SpineBackupField(r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean());
        return fields;
    }

    private static SpineBackupLayout ReadLayout(BinaryReader r)
    {
        int ids = r.ReadInt32(), cpuIds = r.ReadInt32(), components = r.ReadInt32(), tags = r.ReadInt32();
        int queries = r.ReadInt32(), archetypes = r.ReadInt32(), commands = r.ReadInt32(), valueBytes = r.ReadInt32();
        long declaredPool = r.ReadInt64();
        var notes = new int[Count(r, "row notes")];
        for (int i = 0; i < notes.Length; i++)
            notes[i] = r.ReadInt32();
        int componentCount = Count(r, "components");
        var componentSlots = new SpineBackupComponent[componentCount];
        for (int i = 0; i < componentCount; i++)
        {
            string name = r.ReadString();
            int kind = r.ReadInt32(), stride = r.ReadInt32(), fieldCount = Count(r, "component fields");
            var fields = new SpineBackupField[fieldCount];
            for (int f = 0; f < fieldCount; f++)
                fields[f] = new SpineBackupField(r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean());
            componentSlots[i] = new SpineBackupComponent(name, kind, stride, fields, r.ReadBoolean());
        }
        int tagCount = Count(r, "tags");
        var tagSlots = new SpineBackupTag[tagCount];
        for (int i = 0; i < tagCount; i++)
            tagSlots[i] = new SpineBackupTag(r.ReadString(), r.ReadInt32());
        int prefabCount = Count(r, "prefabs");
        var prefabs = new SpineBackupPrefab[prefabCount];
        for (int i = 0; i < prefabCount; i++)
            prefabs[i] = new SpineBackupPrefab(r.ReadString(), r.ReadInt32(), r.ReadInt32());
        int listCount = Count(r, "lists");
        var lists = new SpineBackupList[listCount];
        for (int i = 0; i < listCount; i++)
            lists[i] = new SpineBackupList(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32());
        int bufferCount = Count(r, "pool buffers");
        var buffers = new SpineBackupBuffer[bufferCount];
        for (int i = 0; i < bufferCount; i++)
        {
            string name = r.ReadString(), type = r.ReadString();
            int stride = r.ReadInt32(), count = r.ReadInt32(), rows = r.ReadInt32();
            buffers[i] = new SpineBackupBuffer(name, type, stride, count, rows, ReadOptional(r), ReadOptional(r), ReadFields(r), r.ReadBoolean());
        }
        int relationCount = Count(r, "relations");
        var relations = new SpineBackupRelation[relationCount];
        for (int i = 0; i < relationCount; i++)
            relations[i] = new SpineBackupRelation(r.ReadString(), r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32());
        int surfaceCount = Count(r, "surface pools");
        var surfaces = new SpineBackupSurface[surfaceCount];
        for (int i = 0; i < surfaceCount; i++)
            surfaces[i] = new SpineBackupSurface(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(),
                r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean(), r.ReadInt32());
        var modules = new string[Count(r, "modules")];
        for (int i = 0; i < modules.Length; i++)
            modules[i] = r.ReadString();
        return new SpineBackupLayout(ids, cpuIds, components, tags, queries, archetypes, commands, valueBytes, declaredPool,
            componentSlots, tagSlots, prefabs, lists, buffers, relations, surfaces, modules) { Notes = notes };
    }

    private static int Count(BinaryReader r, string what)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > MostSlots)
            throw new InvalidDataException($"implausible {what} count {count}");
        return count;
    }

    private static void WriteOptional(BinaryWriter w, string? text)
    {
        w.Write(text is not null);
        if (text is not null)
            w.Write(text);
    }

    private static string? ReadOptional(BinaryReader r) => r.ReadBoolean() ? r.ReadString() : null;
}
