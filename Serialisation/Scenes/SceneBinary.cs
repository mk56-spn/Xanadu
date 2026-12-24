using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Xanadu.Serialisation.Scenes;

/// <summary>A scene file that can't be read.</summary>
public sealed class SceneFormatException(string message) : Exception(message);

/// <summary>
/// A scene file (<c>.xscene</c>), word-aligned so the GPU writes and reads the same words the file holds. Header:
/// <c>XSCN</c>, version, total words, entity count, scene id and the word the records start at (u32 each, little
/// endian); then an offset table of entity count + 1 words (the word each entity's record starts at, the last the file's
/// end), then each entity's record: local id (its index plus one), parent local id, sibling index, the scene it is in (0: the file's own), its saved components
/// (name, fields: name, type, word count, words; an array's elements one after another), tags and relations (name, fields), all in plan declaration order. A
/// string is its UTF-8 byte length then its bytes packed little endian into words. Local ids are entity positions plus
/// one; an <c>Entity</c> field or link relation key holds its target's local id (0: none). The offset table lets a
/// loader find every entity's record in parallel.
/// </summary>
public static class SceneBinary
{
    /// <summary>"XSCN" as the first word.</summary>
    public const uint Magic = 0x4E435358u;

    public const uint Version = 2u;

    /// <summary>Words before the offset table: magic, version, total words, entity count, scene id, records at.</summary>
    public const int HeaderWords = 7;

    /// <summary>The header word holding the version the game gave the file when it saved it.</summary>
    public const int GameVersionAt = 6;

    /// <summary>Words an entity's record takes at least: local id, parent, sibling index, nested scene and three counts.</summary>
    public const int MinEntityWords = 7;

    /// <summary>The word count of one value of a field type this reader knows; false for one it doesn't (its words still skip it).</summary>
    public static bool TryWordCount(string type, out int words)
    {
        string scalar = type.TrimEnd('2', '3', '4', 'x');
        string size = type[scalar.Length..];
        words = (scalar, size.Length) switch
        {
            ("Entity", 0) => 1,
            ("bool" or "uint" or "int" or "float" or "half", 0) => 1,
            ("bool" or "uint" or "int" or "float" or "half", 1) when size[0] != 'x' => size[0] - '0',
            ("float", 3) when size[0] != 'x' && size[1] == 'x' && size[2] != 'x' => (size[0] - '0') * (size[2] - '0'),
            _ => 0,
        };
        return words != 0;
    }

    public static int WordCount(string type) =>
        TryWordCount(type, out int words) ? words : throw new SceneFormatException($"unknown scene field type {type}");

    public static byte[] Write(SceneDocument document)
    {
        int count = document.Entities.Count;
        int recordsAt = HeaderWords + count + 1;
        List<uint> offsets = [];
        List<uint> records = [];
        int at = recordsAt;
        for (int i = 0; i < count; i++)
        {
            offsets.Add((uint)at);
            SceneEntity entity = document.Entities[i];
            records.Add((uint)(i + 1));
            records.Add(entity.ParentLocal);
            records.Add(entity.ChildIndex);
            records.Add(entity.SceneId);
            records.Add((uint)entity.Components.Count);
            foreach (SceneComponentData component in entity.Components)
            {
                WriteString(records, component.Name);
                WriteFields(records, component.Fields);
            }
            records.Add((uint)entity.Tags.Count);
            foreach (string tag in entity.Tags)
                WriteString(records, tag);
            records.Add((uint)entity.Relations.Count);
            foreach (SceneRelationData relation in entity.Relations)
            {
                WriteString(records, relation.Name);
                WriteFields(records, relation.Fields);
            }
            at = recordsAt + records.Count;
        }
        offsets.Add((uint)at);
        List<uint> words = [Magic, Version, (uint)at, (uint)count, document.SceneId, (uint)recordsAt, document.GameVersion];
        words.AddRange(offsets);
        words.AddRange(records);
        return ToBytes(words.ToArray());
    }

    public static SceneDocument Read(ReadOnlySpan<byte> bytes) => ReadWords(ToWords(bytes));

    /// <summary>The scene a file's words hold; throws <see cref="SceneFormatException"/> naming what is wrong.</summary>
    public static SceneDocument ReadWords(ReadOnlySpan<uint> words)
    {
        if (words.Length < HeaderWords || words[0] != Magic)
            throw new SceneFormatException("not a scene file (no XSCN at its start)");
        if (words[1] != Version)
            throw new SceneFormatException($"scene version {words[1]} isn't supported (this reader takes {Version})");
        if (words[2] != (uint)words.Length)
            throw new SceneFormatException($"truncated: says {words[2]} words, but holds {words.Length}");
        uint count = words[3];
        long least = HeaderWords + (long)count + 1 + (long)count * MinEntityWords;
        if (least > words.Length)
            throw new SceneFormatException($"says {count} entities, more than the file's {words.Length} words can hold");
        int n = checked((int)count);
        int recordsAt = HeaderWords + n + 1;
        if (words[5] != (uint)recordsAt)
            throw new SceneFormatException($"says its records start at word {words[5]}, not {recordsAt} (after its {count} entity offsets)");
        int offsetsAt = HeaderWords;
        if (words[offsetsAt] != words[5])
            throw new SceneFormatException($"entity 1's record is at word {words[offsetsAt]}, but records start at word {words[5]}");
        for (int i = 0; i < n; i++)
            if (words[offsetsAt + i + 1] < words[offsetsAt + i])
                throw new SceneFormatException($"entity {i + 1}'s record ends before it starts (offset {words[offsetsAt + i + 1]} after {words[offsetsAt + i]})");
        if (words[offsetsAt + n] != (uint)words.Length)
            throw new SceneFormatException($"its last entity ends at word {words[offsetsAt + n]}, not the file's {words.Length}");
        List<SceneEntity> entities = [];
        for (int i = 0; i < n; i++)
        {
            int start = checked((int)words[offsetsAt + i]), end = checked((int)words[offsetsAt + i + 1]);
            uint[] record = words.Slice(start, end - start).ToArray();
            SceneEntity entity = ReadEntity(record, i, count);
            entities.Add(entity);
        }
        return new SceneDocument(words[4], entities, words[GameVersionAt]);
    }

    public static uint[] ToWords(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length % 4 != 0)
            throw new SceneFormatException($"its {bytes.Length} bytes aren't whole words");
        uint[] words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(i * 4, 4));
        return words;
    }

    public static byte[] ToBytes(ReadOnlySpan<uint> words)
    {
        byte[] bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4, 4), words[i]);
        return bytes;
    }

    private static SceneEntity ReadEntity(uint[] record, int index, uint count)
    {
        string where = $"entity {index + 1}";
        int at = 0;
        uint id = Next(record, ref at, where, "its local id");
        if (id != (uint)(index + 1))
            throw new SceneFormatException($"{where} says its local id is {id}");
        uint parent = Next(record, ref at, where, "its parent");
        if (parent > count)
            throw new SceneFormatException($"{where}'s parent local id {parent} is past the {count} entities");
        uint childIndex = Next(record, ref at, where, "its sibling index");
        uint scene = Next(record, ref at, where, "its scene");
        List<SceneComponentData> components = ReadComponents(record, ref at, where, count);
        uint tagCount = Next(record, ref at, where, "its tag count");
        if (tagCount > (uint)(record.Length - at))
            throw new SceneFormatException($"{where} says {tagCount} tags, more than its record holds");
        List<string> tags = [];
        for (int k = 0; k < tagCount; k++)
            tags.Add(ReadString(record, ref at, where));
        List<SceneRelationData> relations = ReadRelations(record, ref at, where, count);
        if (at != record.Length)
            throw new SceneFormatException($"{where} holds {record.Length - at} words after its last relation");
        return new SceneEntity(parent, childIndex, components, tags, relations, scene);
    }

    private static void WriteFields(List<uint> words, IReadOnlyList<SceneFieldData> fields)
    {
        words.Add((uint)fields.Count);
        foreach (SceneFieldData field in fields)
        {
            if (TryWordCount(field.Type, out int expected) && (field.Words.Length == 0 || field.Words.Length % expected != 0))
                throw new SceneFormatException($"field {field.Name} is {field.Type}, {expected} words a value, not {field.Words.Length}");
            WriteString(words, field.Name);
            WriteString(words, field.Type);
            words.Add((uint)field.Words.Length);
            words.AddRange(field.Words);
        }
    }

    private static List<SceneComponentData> ReadComponents(uint[] record, ref int at, string where, uint entities)
    {
        uint count = Next(record, ref at, where, "a component count");
        if (count > (uint)(record.Length - at))
            throw new SceneFormatException($"{where} says {count} components, more than its record holds");
        List<SceneComponentData> components = [];
        for (int i = 0; i < count; i++)
        {
            string name = ReadString(record, ref at, where);
            components.Add(new SceneComponentData(name, ReadFields(record, ref at, where, entities)));
        }
        return components;
    }

    private static List<SceneRelationData> ReadRelations(uint[] record, ref int at, string where, uint entities)
    {
        uint count = Next(record, ref at, where, "a relation count");
        if (count > (uint)(record.Length - at))
            throw new SceneFormatException($"{where} says {count} relations, more than its record holds");
        List<SceneRelationData> relations = [];
        for (int i = 0; i < count; i++)
        {
            string name = ReadString(record, ref at, where);
            relations.Add(new SceneRelationData(name, ReadFields(record, ref at, where, entities)));
        }
        return relations;
    }

    private static List<SceneFieldData> ReadFields(uint[] record, ref int at, string where, uint entities)
    {
        uint count = Next(record, ref at, where, "a field count");
        if (count > (uint)(record.Length - at))
            throw new SceneFormatException($"{where} says {count} fields, more than its record holds");
        List<SceneFieldData> fields = [];
        for (int i = 0; i < count; i++)
        {
            string name = ReadString(record, ref at, where);
            string type = ReadString(record, ref at, where);
            uint length = Next(record, ref at, where, $"field {name}'s word count");
            if (TryWordCount(type, out int expected) && (length == 0 || length % (uint)expected != 0))
                throw new SceneFormatException($"{where}: field {name} is {type} ({expected} words a value), not {length}");
            if (length > (uint)(record.Length - at))
                throw new SceneFormatException($"{where}: field {name} says {length} words, more than its record holds");
            uint[] value = record.AsSpan(at, (int)length).ToArray();
            if (type == "Entity")
                foreach (uint local in value)
                    if (local > entities)
                        throw new SceneFormatException($"{where}: field {name} links to local id {local}, past the {entities} entities");
            fields.Add(new SceneFieldData(name, type, value));
            at += (int)length;
        }
        return fields;
    }

    private static void WriteString(List<uint> words, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        words.Add((uint)bytes.Length);
        for (int i = 0; i < bytes.Length; i += 4)
        {
            uint word = 0u;
            for (int b = 0; b < 4 && i + b < bytes.Length; b++)
                word |= (uint)bytes[i + b] << (8 * b);
            words.Add(word);
        }
    }

    private static string ReadString(uint[] record, ref int at, string where)
    {
        uint length = Next(record, ref at, where, "a string length");
        long words = ((long)length + 3) / 4;
        if (words > record.Length - at)
            throw new SceneFormatException($"{where}: a string says {length} bytes, more than its record holds");
        byte[] bytes = new byte[length];
        for (int i = 0; i < words; i++)
        {
            uint word = record[at + i];
            for (int b = 0; b < 4 && i * 4 + b < length; b++)
                bytes[i * 4 + b] = (byte)(word >> (8 * b));
        }
        at += (int)words;
        return Encoding.UTF8.GetString(bytes);
    }

    private static uint Next(uint[] words, ref int at, string where, string what)
    {
        if (at >= words.Length)
            throw new SceneFormatException($"{where}'s record ends before {what}");
        return words[at++];
    }
}
