using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// INSPECT's ENTITY (<c>ide.inspect</c>) while it picked a Spine entity (<see cref="SpineInspection"/>): its rows (its id
/// and revision, the others drawn at the pixel, its tags, each component with its fields' values, its place in the
/// entity tree, its relations; an entity named is a row that inspects it), the picker's kinds, and what INSPECT asks of
/// it, each a world edit (<see cref="SpineEdit"/>, undone, redone and saved with the scene like any): a field set by name
/// (<see cref="SpinePreview.Write"/>, a burst on one field one undo step), a component or tag added or removed, a child
/// spawned, a parent given (the next entity picked, while <see cref="ParentPick"/> waits for one) or taken.
/// </summary>
internal sealed class EntityPanel
{
    /// <summary>Other entities at the pixel offered.</summary>
    private const int MostOthers = 8;

    /// <summary>The most rows the picker lists (<c>ide.inspect</c>'s <c>MaxKinds</c>).</summary>
    private const int MostKinds = 1024;

    /// <summary>The fields the rows numbered, in the order made: (component, field).</summary>
    private readonly List<(string Component, string Field)> _fields = [];

    /// <summary>The child waiting for a parent: its id + 1; 0 while none waits.</summary>
    private uint _parentFor;

    public bool ParentPick => _parentFor != 0;

    /// <summary>The name of field <paramref name="number"/> as a condition says it (<see cref="WatchedValue"/>); null when no row has that number.</summary>
    public string? FieldName(uint number) => number < _fields.Count ? $"{_fields[(int)number].Component}.{_fields[(int)number].Field}" : null;

    /// <summary>What the rows depend on: names, rows, links and tree members, not the values they hold.</summary>
    public static string Shape(SpineInspection inspection)
    {
        uint id = inspection.Entity - 1;
        if (inspection.Picked is not { } picked)
            return $"{id}";
        string components = string.Join(",", picked.Components.Select(c => c.Name + ":" + string.Join(",", c.Fields.Select(f => f.Name))));
        string relations = string.Join(";", picked.Relations.Select(r => $"{r.Name}:{r.KeyType}:{r.Key}:{string.Join(",", r.Fields.Select(f => f.Name))}"));
        return $"{id}|{string.Join(",", picked.Prefabs)}|{string.Join(",", picked.Tags)}|{components}|{picked.Parent}|{picked.ChildTotal}:{string.Join(",", picked.Children)}|{relations}";
    }

    public static string Title(SpineInspection inspection) =>
        inspection.Picked is { } picked ? $"ENTITY {inspection.Entity - 1}   rev {picked.Revision}" : $"ENTITY {inspection.Entity - 1}   gone";

    /// <summary>The entity's rows, under one top row; its fields numbered for <see cref="Request"/>.</summary>
    public void Add(IdeRowsBuilder b, SpineInspection inspection, SpinePlan? plan)
    {
        _fields.Clear();
        uint id = inspection.Entity - 1;
        int top = b.Add(Title(inspection), -1, "entity");
        uint[] others = [.. inspection.Under.Where(u => u != id).Take(MostOthers)];
        if (others.Length > 0)
        {
            int here = b.Add("drawn here too", top, "here");
            foreach (uint other in others)
                b.Add($"entity {other}", here, $"{other}", new IdeRowAct(IdeRowAct.Entity, other + 1, 0, 0));
        }
        if (inspection.Picked is not { } picked)
            return;
        if (picked.Prefabs.Count > 0)
        {
            // What it was made from, then each it is built on.
            int prefab = b.Add("prefab", top, "prefab");
            foreach (string name in picked.Prefabs)
                b.Add(name, prefab, name, new IdeRowAct(IdeRowAct.Kind, KindOf(plan, name, component: false), 0, 0));
        }
        if (picked.Tags.Count > 0)
        {
            int tags = b.Add("tags", top, "tags");
            foreach (string tag in picked.Tags)
                b.Add(tag, tags, tag, new IdeRowAct(IdeRowAct.Kind, KindOf(plan, tag, component: false), 0, 0));
        }
        foreach ((string name, IReadOnlyList<SpinePickedField> fields) in picked.Components)
        {
            if (SceneWriteBack.IsNumber(name))
                continue;
            int at = b.Add(name, top, "c:" + name, new IdeRowAct(IdeRowAct.Kind, KindOf(plan, name, component: true), 0, 0));
            foreach (SpinePickedField field in fields)
            {
                int count = field.Numbers.Length;
                bool editable = count is > 0 and <= 4;
                uint scalar = field.Whole ? field.Signed ? IdeRowAct.Int : IdeRowAct.UInt : IdeRowAct.Float;
                b.Add($"{field.Name}: {field.Text}", at, field.Name,
                    new IdeRowAct(IdeRowAct.Field, (uint)_fields.Count, (uint)count, scalar | (editable ? IdeRowAct.Editable : 0)), Numbers(field));
                _fields.Add((name, field.Name));
            }
        }
        if (picked.Parent is not null || picked.ChildTotal > 0)
        {
            int tree = b.Add("tree", top, "tree");
            if (picked.Parent is { } parent)
                b.Add($"parent   entity {parent}", tree, "parent", new IdeRowAct(IdeRowAct.Entity, parent + 1, 0, 0));
            if (picked.ChildTotal > 0)
            {
                int shown = picked.Children.Count;
                int children = b.Add(shown < picked.ChildTotal ? $"children ({shown} of {picked.ChildTotal})" : $"children ({picked.ChildTotal})", tree, "children");
                foreach (uint child in picked.Children)
                    b.Add($"entity {child}", children, $"{child}", new IdeRowAct(IdeRowAct.Entity, child + 1, 0, 0));
            }
        }
        if (picked.Relations.Count > 0)
        {
            int relations = b.Add("relations", top, "relations");
            for (int r = 0; r < picked.Relations.Count; r++)
            {
                SpinePickedRelation relation = picked.Relations[r];
                string key = relation.Link ? $"entity {relation.Key}" : relation.KeyType == "int" ? ((int)relation.Key).ToString() : relation.Key.ToString();
                int at = b.Add($"{relation.Name}   key {key}", relations, $"{r}:{relation.Name}",
                    relation.Link ? new IdeRowAct(IdeRowAct.Entity, relation.Key + 1, 0, 0) : default);
                foreach (SpinePickedField field in relation.Fields)
                    b.Add($"{field.Name}: {field.Text}", at, field.Name);
            }
        }
    }

    /// <summary>
    /// The picker's rows: every component, then every tag, each keyed by its kind's number + 1, then every prefab, keyed by its
    /// number after those; those worn dimmed.
    /// </summary>
    public static IdeFileRow[] Kinds(SpinePlan? plan, SpinePicked? picked)
    {
        if (plan is null)
            return [];
        HashSet<string> worn = picked is null ? [] : [.. picked.Tags, .. picked.Prefabs, .. picked.Components.Select(c => c.Name)];
        List<IdeFileRow> rows = [];
        void Add(string name, uint parent, uint key, uint flags) =>
            rows.Add(new IdeFileRow { Name = IdeFileRow.Name48.Of(name), Parent = parent, Key = key, Flags = flags });
        Add("COMPONENTS", IdeFileRow.None, 0x80000001u, IdeFileRow.Branch | IdeFileRow.Reveal);
        for (int i = 0; i < plan.Components.Count; i++)
            if (!SceneWriteBack.IsNumber(plan.Components[i].Name))
                Add(plan.Components[i].Name, 0, (uint)i + 1, worn.Contains(plan.Components[i].Name) ? IdeFileRow.Dimmed : 0);
        uint tags = (uint)rows.Count;
        Add("TAGS", IdeFileRow.None, 0x80000002u, IdeFileRow.Branch | IdeFileRow.Reveal);
        for (int i = 0; i < plan.Tags.Count; i++)
            Add(plan.Tags[i].Name, tags, (uint)(plan.Components.Count + i) + 1, worn.Contains(plan.Tags[i].Name) ? IdeFileRow.Dimmed : 0);
        uint prefabs = (uint)rows.Count;
        Add("PREFABS", IdeFileRow.None, 0x80000003u, IdeFileRow.Branch | IdeFileRow.Reveal);
        foreach (SpinePrefabSlot prefab in plan.Prefabs.Take(MostKinds - rows.Count))
            Add(prefab.Name, prefabs, (uint)(plan.KindCount + prefab.Number), worn.Contains(prefab.Name) ? IdeFileRow.Dimmed : 0);
        return [.. rows];
    }

    /// <summary>Carries out an ask of INSPECT's about the picked entity; false when it isn't one of these.</summary>
    public bool Request(IdeRequest request, Entity session, SpinePreview spine, IdePanelRows rows)
    {
        uint picked = spine.Inspection.Entity;
        SpinePlan? plan = spine.Plan;
        switch (request.Verb)
        {
            case IdeRequest.PickEntity when request.Key != 0:
                if (_parentFor != 0 && request.Key != _parentFor)
                    spine.Run.Edit(SpineEdit.Reparent(_parentFor - 1, request.Key - 1));
                else
                    spine.Inspection.Choose(request.Key - 1);
                _parentFor = 0;
                return true;
            case IdeRequest.SetField when picked != 0 && request.Key < _fields.Count && rows.FieldEdit.Field == request.Key:
                (string component, string field) = _fields[(int)request.Key];
                if (session.Tags.Has<Designing>())
                {
                    // The UI section edits the scenes: the value is a step of its document.
                    if (spine.Inspection.Picked is { } widget && SceneFieldSet.Of(widget, component, field, rows.FieldEdit.Value) is { } set)
                        session.EmitSignal(set);
                    return true;
                }
                spine.Write(picked - 1, component, field, rows.FieldEdit.Value);
                if (rows.FieldEdit.Done && spine.Inspection.Picked is { } edited)
                    SceneWriteBack.Write(session, edited, component, field, rows.FieldEdit.Value);
                return true;
            case IdeRequest.AddKind or IdeRequest.RemoveKind when picked != 0 && plan is not null && request.Key != 0:
                bool on = request.Verb == IdeRequest.AddKind;
                int kind = (int)request.Key - 1;
                if (kind < plan.Components.Count)
                    spine.Run.Edit(SpineEdit.Component(picked - 1, plan.Components[kind].Name, on));
                else if (kind < plan.KindCount)
                    spine.Run.Edit(SpineEdit.Tag(picked - 1, plan.Tags[kind - plan.Components.Count].Name, on));
                else if (kind - plan.KindCount < plan.Prefabs.Count)
                    spine.Run.Edit(SpineEdit.Tag(picked - 1, plan.Prefabs[kind - plan.KindCount].Name, on));
                return true;
            case IdeRequest.Spawn:
                spine.Run.Edit(SpineEdit.Spawn(picked != 0 ? picked - 1 : SpineEdit.None));
                return true;
            case IdeRequest.ParentPick:
                _parentFor = _parentFor != 0 || picked == 0 ? 0 : picked;
                return true;
            case IdeRequest.Unparent when picked != 0:
                spine.Run.Edit(SpineEdit.Reparent(picked - 1, SpineEdit.None));
                return true;
        }
        return request.Verb is IdeRequest.SetField or IdeRequest.AddKind or IdeRequest.RemoveKind or IdeRequest.Unparent or IdeRequest.PickEntity;
    }

    /// <summary>A component's, tag's or prefab's number + 1 among the plan's (in that order), 0 when the plan has none of that name.</summary>
    private static uint KindOf(SpinePlan? plan, string name, bool component)
    {
        if (plan is null)
            return 0;
        if (component)
        {
            for (int i = 0; i < plan.Components.Count; i++)
                if (plan.Components[i].Name == name)
                    return (uint)i + 1;
            return 0;
        }
        for (int i = 0; i < plan.Tags.Count; i++)
            if (plan.Tags[i].Name == name)
                return (uint)(plan.Components.Count + i) + 1;
        return plan.Prefabs.FirstOrDefault(p => p.Name == name) is { } prefab ? (uint)(plan.KindCount + prefab.Number) : 0;
    }

    private static Vector4 Numbers(SpinePickedField field)
    {
        float N(int i) => i < field.Numbers.Length ? field.Numbers[i] : 0f;
        return new Vector4(N(0), N(1), N(2), N(3));
    }
}
