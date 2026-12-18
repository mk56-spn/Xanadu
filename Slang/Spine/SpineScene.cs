using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Scenes, prefabs and saving on the Spine (Docs/xslang/spine.md §9.4i, Docs/engine.md step 5). A plan with an indexed
/// <c>SceneId { uint scene; }</c> component gets a generated step (<see cref="Step"/>) and two built-in channels with the
/// host: <see cref="Inbox"/> carries requests (save, load, instance) and scene bytes, <see cref="Outbox"/> answers a save
/// with the file's words. A request is a header of five words (number, op, scene id, parent/free, payload word count)
/// followed by the payload; a save response is four words (number echoed, status 1 ok, scene id, word count) followed by
/// the <c>.xscene</c> file's words, which <see cref="SpineScene.SaveFile"/> decodes. What is saved is every entity whose
/// <c>SceneId</c> equals the scene: its <c>[Saved]</c> components and relations by field name and type, its
/// <c>[Saved]</c> tags, its place in the entity tree and its link targets remapped to local ids. Loading spawns fresh
/// entities at playback (raising Spawned / Added / TagAdded / RelationAdded as gameplay does), resolves local targets
/// back to the new entities, and attaches a prefab's roots under a parent when asked.
/// </summary>
public static class SpineScene
{
    /// <summary>The component (by authored name) that puts an entity in a scene; its one field is the scene's id.</summary>
    public const string SceneComponent = "SceneId";

    /// <summary>The host-&gt;GPU channel: <c>uint</c> words of requests and scene file payloads.</summary>
    public const string Inbox = "spineSceneIn";

    /// <summary>The GPU-&gt;host channel: <c>uint</c> words of save responses.</summary>
    public const string Outbox = "spineSceneOut";

    /// <summary>Words one save response can hold, its header included; a larger scene fails loudly (status 0).</summary>
    public const int OutboxWords = 8192;

    /// <summary>The most entities one scene file instance may hold: the loader's local-id map.</summary>
    public const int MaxEntities = 4096;

    public const uint OpSave = 1u, OpLoad = 2u, OpInstance = 3u;
    public const int RequestHeaderWords = 5, ResponseHeaderWords = 4;

    /// <summary>The generated step's name (hidden from the graph: starts <c>xanadu</c>).</summary>
    public const string Step = "xanaduScene";

    /// <summary>The file's magic <c>XSCN</c> as a word, its version, and the words before its entities.</summary>
    public const uint FileMagic = 0x4E435358u, FileVersion = 1u;
    public const int FileHeaderWords = 5;

    /// <summary>The save response from an outbox's words: its request number, whether it succeeded, the scene and the file's words.</summary>
    public readonly record struct SaveFile(uint Number, bool Ok, uint SceneId, uint[] Words);

    /// <summary>
    /// <paramref name="ir"/> with the scene's channels, its generated step and the <c>SceneId</c> index required, when it
    /// declares an indexed <c>SceneId { uint scene; }</c>. A plan without one is returned unchanged.
    /// </summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        SpineComponent? scene = ir.Components.FirstOrDefault(c => Authored(ir, c.Name) == SceneComponent);
        if (scene is null)
            return ir;
        if (scene.Index != ComponentIndexKind.Value || scene.IndexValueType != "uint" || scene.IndexField is null)
            throw new XsError(scene.SourceLabel, scene.Line,
                $"{SceneComponent} is the scene's membership component: declare it indexed component {SceneComponent} {{ uint scene; }}");
        if (ir.Inboxes.Any(i => i.Name == Inbox) || ir.Outboxes.Any(o => o.Name == Outbox))
            throw new XsError(scene.SourceLabel, scene.Line, $"{Inbox} and {Outbox} are the scene channels' names; the plan reserves them");
        List<SpineLocalList> lists =
        [
            new(Step, "map", "uint", MaxEntities.ToString()),
            new(Step, "offsets", "uint", MaxEntities.ToString()),
        ];
        return ir with
        {
            Inboxes = [.. ir.Inboxes, new SpineInbox(Inbox, "uint", null)],
            Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", OutboxWords.ToString(), false)],
            Doll1Systems = [.. ir.Doll1Systems, new SpineDoll1System(Step, false, new OnceDomain(), [], [], [], null, null, null,
                "_spineSceneStep();", [], lists, 0, "spine-scene")],
            RequiredIndexes = [.. ir.RequiredIndexes, scene.Name],
        };
    }

    /// <summary>The author's name of a declaration (<c>SceneId</c> of its emitted name in a package).</summary>
    internal static string Authored(SpineIr ir, string emitted) =>
        ir.Names.TryGetValue(emitted, out PackageNameRef name) ? name.Name : emitted;

    /// <summary>The plan's saved kinds and layouts, by authored name and with their reflected field offsets.</summary>
    internal static SpineSavedLayout Layout(SpineIr ir, SpineSlots reflected, Func<string, string> show)
    {
        List<SpineSavedKind> Components()
        {
            List<SpineSavedKind> list = [];
            foreach (SpineComponent c in ir.Components.Where(c => c.Saved))
            {
                string name = show(c.Name);
                SpineComponentSlot slot = reflected.Components.First(x => x.Name == c.Name);
                list.Add(new SpineSavedKind(name, slot.Kind, Fields(c.BodyText, c.SourceLabel, c.Line, $"component {name}", slot.Fields)));
            }
            return list;
        }

        List<SpineSavedKind> Tags = [.. ir.Tags.Where(t => t.Saved).Select(t =>
        {
            string name = show(t.Name);
            SpineTagBit slot = reflected.Tags.First(x => x.Name == t.Name);
            return new SpineSavedKind(name, slot.Kind, []);
        })];

        List<SpineSavedKind> Relations()
        {
            List<SpineSavedKind> list = [];
            foreach (SpineRelation r in ir.Relations.Where(r => r.Saved))
            {
                string name = show(r.Name);
                SpineRelationSlot slot = reflected.Relations.First(x => x.Name == r.Name);
                list.Add(new SpineSavedKind(name, slot.Ordinal, Fields(r.BodyText, r.SourceLabel, r.Line, $"relation {name}", slot.Fields),
                    r.Key, show(r.KeyType)));
            }
            return list;
        }

        SpineComponent? scene = ir.Components.FirstOrDefault(c => Authored(ir, c.Name) == SceneComponent);
        SpineSavedKind? sceneId = null;
        if (scene is { } membership)
        {
            string name = show(membership.Name);
            SpineComponentSlot slot = reflected.Components.First(x => x.Name == membership.Name);
            sceneId = new SpineSavedKind(name, slot.Kind, Fields(membership.BodyText, membership.SourceLabel, membership.Line, $"component {name}", slot.Fields));
        }
        return new SpineSavedLayout(Components(), Tags, Relations(), sceneId);
    }

    private static IReadOnlyList<SpineSavedField> Fields(string body, string label, int line, string kind, IReadOnlyDictionary<string, SpineFieldSlot> layout)
    {
        List<(string Name, string Type)> parsed = SpineSavedFields.Read(body, label, line, kind);
        List<SpineSavedField> fields = [];
        foreach ((string name, string type) in parsed)
        {
            if (!layout.TryGetValue(name, out SpineFieldSlot at))
                throw new XsError(label, line, $"{kind}: saved field {name} has no place in the row");
            fields.Add(new SpineSavedField(name, type, at.Offset, at.Size));
        }
        return fields;
    }

    /// <summary>The inbox's request words for <paramref name="op"/>, echoed back by <paramref name="number"/>; its payload is a <c>.xscene</c> file's words for a load or instance.</summary>
    public static uint[] Request(uint number, uint op, uint sceneId, uint parent, ReadOnlySpan<uint> payload)
    {
        uint[] words = new uint[RequestHeaderWords + payload.Length];
        words[0] = number;
        words[1] = op;
        words[2] = sceneId;
        words[3] = parent;
        words[4] = (uint)payload.Length;
        payload.CopyTo(words.AsSpan(RequestHeaderWords));
        return words;
    }

    /// <summary>The save response in an outbox's words; null when none or it is a malformed response.</summary>
    public static SaveFile? SaveFileOf(ReadOnlySpan<uint> words)
    {
        if (words.Length < ResponseHeaderWords)
            return null;
        uint count = words[3];
        if (count > (uint)(words.Length - ResponseHeaderWords))
            count = (uint)(words.Length - ResponseHeaderWords);
        return new SaveFile(words[0], words[1] == 1u, words[2], words.Slice(ResponseHeaderWords, (int)count).ToArray());
    }
}
