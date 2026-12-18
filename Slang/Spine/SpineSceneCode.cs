using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>One saved field of a component or relation, by its authored name and canonical type.</summary>
internal sealed record SceneFieldCode(string Name, string Type);

/// <summary>A saved component: its emitted Slang name and authored name, kind and fields.</summary>
internal sealed record SceneComponentCode(string Emitted, string Show, int Kind, IReadOnlyList<SceneFieldCode> Fields);

/// <summary>A saved tag: its emitted name, authored name and kind.</summary>
internal sealed record SceneTagCode(string Emitted, string Show, int Kind);

/// <summary>A saved relation: its names, ordinal, link key and fields.</summary>
internal sealed record SceneRelationCode(string Emitted, string Show, int Ordinal, bool Link, string Key, IReadOnlyList<SceneFieldCode> Fields);

/// <summary>
/// What the scene step's generated Slang is emitted from: the scene component, the saved kinds (without the scene
/// membership component itself, which the loader always sets to the requested scene), and one table of name functions
/// for every string a scene file holds.
/// </summary>
internal sealed class SpineSceneCode
{
    private readonly Dictionary<string, int> _strings = new(StringComparer.Ordinal);
    public List<string> Strings { get; } = [];

    public SpineIr Ir { get; }
    public SpineSlots Slots { get; }
    public SpineComponent Scene { get; }
    public SpineComponentSlot SceneSlot { get; }
    public IReadOnlyList<SceneComponentCode> Components { get; }
    public IReadOnlyList<SceneTagCode> Tags { get; }
    public IReadOnlyList<SceneRelationCode> Relations { get; }

    public string IndexCount => SpineIndex.Helper("IndexCount", Scene.Name);
    public string IndexEntity => SpineIndex.Helper("IndexEntity", Scene.Name);
    public string IndexLower => $"_spineIndexLower_{Scene.Name}";
    public string IndexUpper => $"_spineIndexUpper_{Scene.Name}";
    public string IndexEntries => $"_spineIndexEntries_{Scene.Name}";
    public string StrId(string text) => $"_spineSceneIs_{Intern(text)}";

    private SpineSceneCode(SpineIr ir, SpineSlots slots, SpineComponent scene, SpineComponentSlot sceneSlot,
        IReadOnlyList<SceneComponentCode> components, IReadOnlyList<SceneTagCode> tags, IReadOnlyList<SceneRelationCode> relations)
    {
        Ir = ir;
        Slots = slots;
        Scene = scene;
        SceneSlot = sceneSlot;
        Components = components;
        Tags = tags;
        Relations = relations;
        foreach (SceneComponentCode c in components)
        {
            Intern(c.Show);
            foreach (SceneFieldCode f in c.Fields) { Intern(f.Name); Intern(f.Type); }
        }
        foreach (SceneTagCode t in tags)
            Intern(t.Show);
        foreach (SceneRelationCode r in relations)
        {
            Intern(r.Show);
            foreach (SceneFieldCode f in r.Fields) { Intern(f.Name); Intern(f.Type); }
        }
    }

    public static SpineSceneCode? Create(SpineIr ir, SpineSlots slots)
    {
        SpineComponent? scene = ir.Components.FirstOrDefault(c => SpineScene.Authored(ir, c.Name) == SpineScene.SceneComponent);
        if (scene is null || scene.IndexField is null)
            return null;
        SpineComponentSlot sceneSlot = slots.Components.First(c => c.Name == scene.Name);
        List<SceneComponentCode> components = [];
        foreach (SpineComponent comp in ir.Components.Where(c => c.Saved && c.Name != scene.Name))
        {
            string name = SpineScene.Authored(ir, comp.Name);
            SpineComponentSlot slot = slots.Components.First(x => x.Name == comp.Name);
            components.Add(new SceneComponentCode(comp.Name, name, slot.Kind, Parse(comp.BodyText, comp.SourceLabel, comp.Line, $"component {name}")));
        }
        List<SceneTagCode> tags = [];
        foreach (SpineTag tag in ir.Tags.Where(t => t.Saved))
        {
            SpineTagBit slot = slots.Tags.First(x => x.Name == tag.Name);
            tags.Add(new SceneTagCode(tag.Name, SpineScene.Authored(ir, tag.Name), slot.Kind));
        }
        List<SceneRelationCode> relations = [];
        foreach (SpineRelation rel in ir.Relations.Where(r => r.Saved))
        {
            string name = SpineScene.Authored(ir, rel.Name);
            SpineRelationSlot slot = slots.Relations.First(x => x.Name == rel.Name);
            relations.Add(new SceneRelationCode(rel.Name, name, slot.Ordinal, rel.IsLink, rel.Key,
                Parse(rel.BodyText, rel.SourceLabel, rel.Line, $"relation {name}")));
        }
        return new SpineSceneCode(ir, slots, scene, sceneSlot, components, tags, relations);
    }

    private static List<SceneFieldCode> Parse(string body, string label, int line, string kind) =>
        [.. SpineSavedFields.Read(body, label, line, kind).Select(f => new SceneFieldCode(f.Name, f.Type))];

    private int Intern(string text)
    {
        if (_strings.TryGetValue(text, out int id))
            return id;
        id = Strings.Count;
        _strings[text] = id;
        Strings.Add(text);
        return id;
    }

    /// <summary>Words a string takes in a scene file: its byte length word, then its bytes packed into words.</summary>
    public static int EncodedWords(string text) => (Encoding.UTF8.GetByteCount(text) + 3) / 4 + 1;

    /// <summary>A string as a scene file holds it: its UTF-8 byte length, then its bytes packed into words.</summary>
    public static List<uint> EncodeString(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        List<uint> words = [(uint)bytes.Length];
        for (int i = 0; i < bytes.Length; i += 4)
        {
            uint word = 0u;
            for (int b = 0; b < 4 && i + b < bytes.Length; b++)
                word |= (uint)bytes[i + b] << (8 * b);
            words.Add(word);
        }
        return words;
    }

    /// <summary>The Slang expressions of a field's scene words in scalar layout; Entity fields are remapped by <paramref name="entityLocal"/>.</summary>
    public static IReadOnlyList<string> WordExprs(string type, string access, Func<string, string> entityLocal)
    {
        string U(string e) => $"asuint({e})";
        string[] Swizzle(int n) => [.. "xyzw".Substring(0, n).Select(c => $"{access}.{c}")];
        return type switch
        {
            "bool" => [$"({access} ? 1u : 0u)"],
            "uint" => [access],
            "int" or "float" => [U(access)],
            "uint2" => Swizzle(2),
            "uint3" => Swizzle(3),
            "uint4" => Swizzle(4),
            "int2" or "float2" => [.. Swizzle(2).Select(U)],
            "int3" or "float3" => [.. Swizzle(3).Select(U)],
            "int4" or "float4" => [.. Swizzle(4).Select(U)],
            "Entity" => [entityLocal($"{access}.id")],
            _ => throw new InvalidOperationException($"unsupported saved field type {type}"),
        };
    }

    /// <summary>
    /// The Slang expression reading a field's words at offset <paramref name="at"/> in <paramref name="ptr"/>;
    /// an <c>Entity</c> reads a local id through <paramref name="resolve"/>.
    /// </summary>
    public static string ReadField(string type, string ptr, string at, Func<string, string> resolve)
    {
        string W(int k) => $"{ptr}[{at} + {k}u]";
        if (type == "Entity")
            return resolve(W(0));
        if (type == "bool")
            return $"{W(0)} != 0u";
        if (type == "uint")
            return W(0);
        if (type == "int")
            return $"asint({W(0)})";
        if (type == "float")
            return $"asfloat({W(0)})";
        if (type.Length is 5 or 6 && type[^1] is >= '2' and <= '4' && type[..^1] is "uint" or "int" or "float")
        {
            int n = type[^1] - '0';
            string[] parts = [.. Enumerable.Range(0, n).Select(k =>
                type.StartsWith("float", StringComparison.Ordinal) ? $"asfloat({W(k)})"
                : type.StartsWith("int", StringComparison.Ordinal) ? $"asint({W(k)})" : W(k))];
            return $"{type[..^1]}{n}({string.Join(", ", parts)})";
        }
        throw new InvalidOperationException($"unsupported saved field type {type}");
    }
}
