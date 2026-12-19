using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>A saved component: its emitted Slang name and authored name, kind and fields.</summary>
internal sealed record SceneComponentCode(string Emitted, string Show, int Kind, IReadOnlyList<SavedLeaf> Fields);

/// <summary>A saved tag: its emitted name, authored name and kind.</summary>
internal sealed record SceneTagCode(string Emitted, string Show, int Kind);

/// <summary>A saved relation: its names, ordinal, link key and fields.</summary>
internal sealed record SceneRelationCode(string Emitted, string Show, int Ordinal, bool Link, string Key, IReadOnlyList<SavedLeaf> Fields);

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
            foreach (SavedLeaf f in c.Fields) { Intern(f.Name); Intern(f.Type); }
        }
        foreach (SceneTagCode t in tags)
            Intern(t.Show);
        foreach (SceneRelationCode r in relations)
        {
            Intern(r.Show);
            foreach (SavedLeaf f in r.Fields) { Intern(f.Name); Intern(f.Type); }
        }
    }

    public static SpineSceneCode? Create(SpineIr ir, SpineSlots slots)
    {
        SpineComponent? scene = ir.Components.FirstOrDefault(c => SpineScene.Authored(ir, c.Name) == SpineScene.SceneComponent);
        if (scene is null || scene.IndexField is null)
            return null;
        SpineComponentSlot sceneSlot = slots.Components.First(c => c.Name == scene.Name);
        SpineSavedTypes types = SpineSavedTypes.Of(ir);
        List<SceneComponentCode> components = [];
        foreach (SpineComponent comp in ir.Components.Where(c => c.Saved && c.Name != scene.Name))
        {
            string name = SpineScene.Authored(ir, comp.Name);
            SpineComponentSlot slot = slots.Components.First(x => x.Name == comp.Name);
            components.Add(new SceneComponentCode(comp.Name, name, slot.Kind, SpineSavedFields.Read(comp.BodyText, comp.SourceLabel, comp.Line, $"component {name}", types)));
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
                SpineSavedFields.Read(rel.BodyText, rel.SourceLabel, rel.Line, $"relation {name}", types)));
        }
        return new SpineSceneCode(ir, slots, scene, sceneSlot, components, tags, relations);
    }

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

    /// <summary>The Slang counting a leaf's elements: 1, or its array's length.</summary>
    public static string Elements(SavedLeaf leaf) => leaf.Length is null ? "1u" : $"uint({leaf.Length})";

    /// <summary>The Slang expressions of one element's scene words; an <c>Entity</c> is remapped by <paramref name="entityLocal"/>.</summary>
    public static IReadOnlyList<string> WordExprs(SavedLeaf leaf, string access, Func<string, string> entityLocal)
    {
        if (leaf.Type == "Entity")
            return [entityLocal(access)];
        (string scalar, int rows, int columns) = Shape(leaf.Type);
        string[] parts = rows > 1 ? [.. from r in Enumerable.Range(0, rows) from c in Enumerable.Range(0, columns) select $"{access}[{r}][{c}]"]
            : columns > 1 ? [.. "xyzw"[..columns].Select(c => $"{access}.{c}")]
            : [access];
        return [.. parts.Select(part => scalar switch
        {
            "bool" => $"({part} ? 1u : 0u)",
            "uint" => $"uint({part})",
            "half" => $"asuint(float({part}))",
            _ => $"asuint({part})",
        })];
    }

    /// <summary>
    /// The Slang expression reading one element's words at <paramref name="at"/> in <paramref name="ptr"/>; an <c>Entity</c>
    /// reads a local id through <paramref name="resolve"/>.
    /// </summary>
    public static string ReadField(SavedLeaf leaf, string ptr, string at, Func<string, string> resolve)
    {
        string W(int k) => $"{ptr}[{at} + {k}u]";
        if (leaf.Type == "Entity")
            return resolve(W(0));
        if (leaf.Enum is { } named)
            return $"{named}({W(0)})";
        (string scalar, int rows, int columns) = Shape(leaf.Type);
        string[] parts = [.. Enumerable.Range(0, rows * columns).Select(k => scalar switch
        {
            "bool" => $"{W(k)} != 0u",
            "uint" => W(k),
            "int" => $"asint({W(k)})",
            "half" => $"half(asfloat({W(k)}))",
            _ => $"asfloat({W(k)})",
        })];
        return parts.Length == 1 ? parts[0] : $"{leaf.Type}({string.Join(", ", parts)})";
    }

    /// <summary>A leaf type's scalar, rows and columns: <c>float3</c> is one row of three, <c>float3x4</c> three rows of four.</summary>
    private static (string Scalar, int Rows, int Columns) Shape(string type)
    {
        string scalar = type.TrimEnd('2', '3', '4', 'x');
        string size = type[scalar.Length..];
        return size.Length switch
        {
            0 => (scalar, 1, 1),
            1 => (scalar, 1, size[0] - '0'),
            _ => (scalar, size[0] - '0', size[2] - '0'),
        };
    }
}
