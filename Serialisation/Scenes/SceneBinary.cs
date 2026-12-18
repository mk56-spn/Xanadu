using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Xanadu.Serialisation.Scenes;

/// <summary>A scene file that can't be read.</summary>
public sealed class SceneFormatException(string message) : Exception(message);

/// <summary>
/// A scene file (<c>.xscene</c>), word-aligned so the GPU writes and reads the same words the file holds: header
/// <c>XSCN</c>, version, total words, entity count and scene id (u32 each, little endian); then each entity: its local
/// id (its record's index plus one), parent local id, sibling index, saved components (name, fields: name, type, word count, words), tags and relations (name,
/// fields). A string is its UTF-8 byte length then its bytes packed little endian into words. Local ids are entity
/// positions plus one; an <c>Entity</c> field or link relation key holds its target's local id (0: none).
/// </summary>
public static class SceneBinary
{
    /// <summary>"XSCN" as the first word.</summary>
    public const uint Magic = 0x4E435358u;

    public const uint Version = 1u;

    /// <summary>Words before the entities: magic, version, total words, entity count, scene id.</summary>
    public const int HeaderWords = 5;

    public static int WordCount(string type) => type switch
    {
        "bool" or "uint" or "int" or "float" or "Entity" => 1,
        "uint2" or "int2" or "float2" => 2,
        "uint3" or "int3" or "float3" => 3,
        "uint4" or "int4" or "float4" => 4,
        _ => throw new SceneFormatException($"unknown scene field type {type}"),
    };

    public static byte[] Write(SceneDocument document)
    {
        List<uint> words = [Magic, Version, 0u, (uint)document.Entities.Count, document.SceneId];
        for (int i = 0; i < document.Entities.Count; i++)
        {
            SceneEntity entity = document.Entities[i];
            words.Add((uint)(i + 1));
            words.Add(entity.ParentLocal);
            words.Add(entity.ChildIndex);
            words.Add((uint)entity.Components.Count);
            foreach (SceneComponentData component in entity.Components)
            {
                WriteString(words, component.Name);
                WriteFields(words, component.Fields);
            }
            words.Add((uint)entity.Tags.Count);
            foreach (string tag in entity.Tags)
                WriteString(words, tag);
            words.Add((uint)entity.Relations.Count);
            foreach (SceneRelationData relation in entity.Relations)
            {
                WriteString(words, relation.Name);
                WriteFields(words, relation.Fields);
            }
        }
        words[2] = (uint)words.Count;
        return ToBytes(words.ToArray());
    }

    public static SceneDocument Read(ReadOnlySpan<byte> bytes)
    {
        uint[] words = ToWords(bytes);
        if (words.Length < HeaderWords || words[0] != Magic)
            throw new SceneFormatException("not a scene file (no XSCN at its start)");
        if (words[1] != Version)
            throw new SceneFormatException($"scene version {words[1]} isn't supported (this reader takes {Version})");
        if (words[2] != words.Length)
            throw new SceneFormatException($"says {words[2]} words, but holds {words.Length}");
        uint count = words[3];
        if (count > (uint)(words.Length - HeaderWords) / 3u)
            throw new SceneFormatException($"says {count} entities, more than the file can hold");
        int at = HeaderWords;
        List<SceneEntity> entities = [];
        for (int i = 0; i < count; i++)
        {
            uint id = Next(words, ref at, "an entity's local id");
            if (id != (uint)(i + 1))
                throw new SceneFormatException($"entity {i + 1} says its local id is {id}");
            uint parent = Next(words, ref at, "an entity's parent"), index = Next(words, ref at, "an entity's sibling index");
            List<SceneComponentData> components = ReadComponents(words, ref at);
            uint tagCount = Next(words, ref at, "an entity's tag count");
            if (tagCount > (uint)(words.Length - at))
                throw new SceneFormatException($"entity {i + 1} says {tagCount} tags, more than the file holds");
            List<string> tags = [];
            for (int k = 0; k < tagCount; k++)
                tags.Add(ReadString(words, ref at));
            List<SceneRelationData> relations = ReadRelations(words, ref at);
            entities.Add(new SceneEntity(parent, index, components, tags, relations));
        }
        if (at != words.Length)
            throw new SceneFormatException($"holds {words.Length - at} words after its last entity");
        return new SceneDocument(words[4], entities);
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

    private static void WriteFields(List<uint> words, IReadOnlyList<SceneFieldData> fields)
    {
        words.Add((uint)fields.Count);
        foreach (SceneFieldData field in fields)
        {
            int expected = WordCount(field.Type);
            if (field.Words.Length != expected)
                throw new SceneFormatException($"field {field.Name} is {field.Type}, {expected} words, not {field.Words.Length}");
            WriteString(words, field.Name);
            WriteString(words, field.Type);
            words.Add((uint)expected);
            words.AddRange(field.Words);
        }
    }

    private static List<SceneComponentData> ReadComponents(uint[] words, ref int at)
    {
        uint count = Next(words, ref at, "a component count");
        if (count > (uint)(words.Length - at))
            throw new SceneFormatException($"says {count} components, more than the file holds");
        List<SceneComponentData> components = [];
        for (int i = 0; i < count; i++)
        {
            string name = ReadString(words, ref at);
            components.Add(new SceneComponentData(name, ReadFields(words, ref at)));
        }
        return components;
    }

    private static List<SceneRelationData> ReadRelations(uint[] words, ref int at)
    {
        uint count = Next(words, ref at, "a relation count");
        if (count > (uint)(words.Length - at))
            throw new SceneFormatException($"says {count} relations, more than the file holds");
        List<SceneRelationData> relations = [];
        for (int i = 0; i < count; i++)
        {
            string name = ReadString(words, ref at);
            relations.Add(new SceneRelationData(name, ReadFields(words, ref at)));
        }
        return relations;
    }

    private static List<SceneFieldData> ReadFields(uint[] words, ref int at)
    {
        uint count = Next(words, ref at, "a field count");
        if (count > (uint)(words.Length - at))
            throw new SceneFormatException($"says {count} fields, more than the file holds");
        List<SceneFieldData> fields = [];
        for (int i = 0; i < count; i++)
        {
            string name = ReadString(words, ref at);
            string type = ReadString(words, ref at);
            int expected = WordCount(type);
            uint length = Next(words, ref at, $"field {name}'s word count");
            if (length != expected)
                throw new SceneFormatException($"field {name} is {type} ({expected} words), not {length}");
            if (length > (uint)(words.Length - at))
                throw new SceneFormatException($"field {name} says {length} words, more than the file holds");
            fields.Add(new SceneFieldData(name, type, words.AsSpan(at, (int)length).ToArray()));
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

    private static string ReadString(uint[] words, ref int at)
    {
        uint length = Next(words, ref at, "a string length");
        int count = checked((int)((length + 3u) / 4u));
        if (count > words.Length - at)
            throw new SceneFormatException($"string says {length} bytes, more than the file holds");
        byte[] bytes = new byte[length];
        for (int i = 0; i < count; i++)
        {
            uint word = words[at + i];
            for (int b = 0; b < 4 && i * 4 + b < length; b++)
                bytes[i * 4 + b] = (byte)(word >> (8 * b));
        }
        at += count;
        return Encoding.UTF8.GetString(bytes);
    }

    private static uint Next(uint[] words, ref int at, string what)
    {
        if (at >= words.Length)
            throw new SceneFormatException($"the file ends before {what}");
        return words[at++];
    }
}
