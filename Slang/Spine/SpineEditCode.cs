using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>A component the edit step copies by kind: its emitted name, kind, its <c>Entity</c> fields and, for a link component, its link field.</summary>
internal sealed record EditComponentCode(string Name, int Kind, IReadOnlyList<string> EntityFields, string? Link);

/// <summary>A relation the edit step captures and copies: its emitted name, ordinal, key field, whether the key is an entity, and its <c>Entity</c> fields (the key among them for a link relation).</summary>
internal sealed record EditRelationCode(string Name, int Ordinal, string Key, bool Link, IReadOnlyList<string> EntityFields);

/// <summary>
/// What the edit step's generated Slang (<see cref="SpineEditHeader"/>) is made from: each component's and relation's
/// <c>Entity</c> fields (a duplicate remaps those aimed inside the copy; a delete keeps the link components and link
/// relation rows aimed at its subtree from outside) and the layout hash the journal is kept under.
/// </summary>
internal sealed class SpineEditCode
{
    public required IReadOnlyList<EditComponentCode> Components { get; init; }
    public required IReadOnlyList<EditRelationCode> Relations { get; init; }
    public required uint Layout { get; init; }
    public required bool Indexed { get; init; }

    /// <summary>The kinds of the tags that name a scene's entities, and the function that spawns one of the palette's widgets; null in a build without it.</summary>
    public required IReadOnlyList<int> SceneNames { get; init; }
    public string? Palette { get; init; }

    /// <summary>The links: components whose one field links them to another entity.</summary>
    public IEnumerable<EditComponentCode> Links => Components.Where(c => c.Link is not null);

    public static SpineEditCode? Create(SpineIr ir, SpineSlots slots)
    {
        if (!ir.Inboxes.Any(i => i.Name == SpineEdits.Inbox))
            return null;
        SpineSavedTypes types = SpineSavedTypes.Of(ir);
        List<EditComponentCode> components = [];
        foreach (SpineComponent comp in ir.Components)
        {
            SpineComponentSlot slot = slots.Components.First(c => c.Name == comp.Name);
            string? link = comp.Index == ComponentIndexKind.Link ? comp.IndexField : null;
            components.Add(new EditComponentCode(comp.Name, slot.Kind, EntityFields(comp.BodyText, comp.SourceLabel, comp.Line, types), link));
        }
        List<EditRelationCode> relations = [];
        foreach (SpineRelation rel in ir.Relations)
        {
            SpineRelationSlot slot = slots.Relations.First(r => r.Name == rel.Name);
            relations.Add(new EditRelationCode(rel.Name, slot.Ordinal, rel.Key, rel.IsLink, EntityFields(rel.BodyText, rel.SourceLabel, rel.Line, types)));
        }
        return new SpineEditCode
        {
            Components = components,
            Relations = relations,
            Layout = SpineEdits.Layout(ir),
            Indexed = slots.Indexes.Any(i => i.ComponentKind >= 0),
            SceneNames = SpineEditScene.Names(ir, slots),
            Palette = ir.Helpers.FirstOrDefault(h => h.Name == ScenePalette.Spawner)?.Name,
        };
    }

    /// <summary>The fields of a declaration body that hold one <c>Entity</c>; none when the body isn't plain fields.</summary>
    private static List<string> EntityFields(string body, string label, int line, SpineSavedTypes types)
    {
        try
        {
            return [.. SpineSavedFields.Read(body, label, line, "edit", types).Where(f => f.Type == "Entity" && f.Length is null).Select(f => f.Access)];
        }
        catch (XsError)
        {
            return [];
        }
    }
}
