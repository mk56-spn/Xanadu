using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Spine;

/// <summary>
/// The layout of the plan a snapshot came from (Docs/engine.md step 6): what a carry needs to put a world back into
/// the same plan whole or into a recompiled one by name, and what a world backup file records so a later session can
/// carry a loaded world too.
/// </summary>
internal sealed class SpineWorldShape
{
    private SpineWorldShape(SpineWorldLayout world, IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags,
        IReadOnlyList<SpinePrefabSlot> prefabs, IReadOnlyList<SpineListSlot> lists, IReadOnlyList<SpineBufferSlot> buffers, IReadOnlyList<SpineRelationSlot> relations,
        IReadOnlyList<SpineBackupSurface> surfaces, IReadOnlyList<string> modules)
    {
        World = world;
        Components = components;
        Tags = tags;
        Prefabs = prefabs;
        Lists = lists;
        Buffers = buffers;
        Relations = relations;
        Surfaces = surfaces;
        Modules = modules;
        Id = Fingerprint(world, components, tags, prefabs, lists, buffers, relations, surfaces, modules);
    }

    public SpineWorldLayout World { get; }
    public IReadOnlyList<SpineComponentSlot> Components { get; }
    public IReadOnlyList<SpineTagBit> Tags { get; }
    public IReadOnlyList<SpinePrefabSlot> Prefabs { get; }
    public IReadOnlyList<SpineListSlot> Lists { get; }

    /// <summary>The plan's <c>pool Buffer</c>s but its working memory (<see cref="SpineBufferSlot.Scratch"/>), which no snapshot or carry holds.</summary>
    public IReadOnlyList<SpineBufferSlot> Buffers { get; }
    public IReadOnlyList<SpineRelationSlot> Relations { get; }
    public IReadOnlyList<SpineBackupSurface> Surfaces { get; }

    /// <summary>The modules whose state the world holds: the <c>Start</c> of any other is still to run (Docs/xslang/frame-lists.md §7).</summary>
    public IReadOnlyList<string> Modules { get; }

    /// <summary>A hash of everything that decides how the world's bytes are laid out.</summary>
    public string Id { get; }

    /// <summary>
    /// This shape with its tags, its prefabs and its systems' lists (<c>system__name</c>) named as <paramref name="renamed"/> says
    /// (old to new), so a carry into a renamed stack's plan matches them by name.
    /// </summary>
    public SpineWorldShape Renamed(IReadOnlyDictionary<string, string> renamed)
    {
        string Now(string name) => renamed.TryGetValue(name, out string? now) ? now : name;
        string List(string name)
        {
            int at = name.IndexOf("__", StringComparison.Ordinal);
            return at > 0 && renamed.TryGetValue(name[..at], out string? now) ? now + name[at..] : name;
        }
        return new(World, Components, [.. Tags.Select(t => t with { Name = Now(t.Name) })], [.. Prefabs.Select(p => p with { Name = Now(p.Name) })],
            [.. Lists.Select(l => l with { Name = List(l.Name) })], Buffers, Relations, Surfaces, Modules);
    }

    public static SpineWorldShape Of(SpinePlan plan) =>
        new(plan.World, plan.Components, plan.Tags, plan.Prefabs, plan.Lists, [.. plan.Buffers.Where(b => !b.Scratch)], plan.Relations,
            [.. plan.SurfacePools.Select(SpineSurfaceMatch.Of)], plan.Modules);

    public static SpineWorldShape Of(SpineBackupLayout layout)
    {
        var world = new SpineWorldLayout(layout.Ids, layout.CpuIds, layout.Components, layout.Tags, layout.Queries,
            layout.Archetypes, layout.Commands, layout.ValueBytes, layout.DeclaredPoolBytes, new SpineRowNotes(layout.Notes));
        var components = new SpineComponentSlot[layout.ComponentSlots.Count];
        for (int i = 0; i < components.Length; i++)
        {
            SpineBackupComponent c = layout.ComponentSlots[i];
            var fields = new Dictionary<string, SpineFieldSlot>(StringComparer.Ordinal);
            foreach (SpineBackupField f in c.Fields)
                fields[f.Name] = new SpineFieldSlot(f.Offset, f.Size, f.Whole, f.Signed);
            components[i] = new SpineComponentSlot(c.Name, c.Kind, c.Stride, fields, null, Uncompared: c.Uncompared);
        }
        var tags = layout.TagSlots.Select(t => new SpineTagBit(t.Name, t.Kind)).ToArray();
        var prefabs = layout.Prefabs.Select(p => new SpinePrefabSlot(p.Name, p.Number, p.Span)).ToArray();
        var lists = new SpineListSlot[layout.Lists.Count];
        for (int i = 0; i < lists.Length; i++)
        {
            SpineBackupList list = layout.Lists[i];
            lists[i] = new SpineListSlot(list.Name, list.Type, 0, list.Stride, list.Capacity);
        }
        var buffers = new SpineBufferSlot[layout.Buffers.Count];
        for (int i = 0; i < buffers.Length; i++)
        {
            SpineBackupBuffer b = layout.Buffers[i];
            buffers[i] = new SpineBufferSlot(b.Name, b.Type, 0, b.Stride, b.Count, b.Rows, b.File, b.Asset)
                { Uncompared = b.Uncompared, Fields = b.Fields.ToDictionary(f => f.Name, f => new SpineFieldSlot(f.Offset, f.Size, f.Whole, f.Signed), StringComparer.Ordinal) };
        }
        var relations = new SpineRelationSlot[layout.Relations.Count];
        for (int i = 0; i < relations.Length; i++)
        {
            SpineBackupRelation r = layout.Relations[i];
            relations[i] = new SpineRelationSlot(r.Name, i, r.Key, r.KeyType, 0, 0, 0, r.Stride, r.Capacity);
        }
        return new SpineWorldShape(world, components, tags, prefabs, lists, buffers, relations, layout.Surfaces, layout.Modules);
    }

    public SpineBackupLayout ToBackupLayout() => new(
        World.Ids, World.CpuIds, World.Components, World.Kinds - World.Components, World.Queries, World.Archetypes,
        World.Commands, World.ValueBytes, World.PoolBytes,
        [.. Components.Select(c => new SpineBackupComponent(c.Name, c.Kind, c.Stride,
            Fields(c.Fields), c.Uncompared))],
        [.. Tags.Select(t => new SpineBackupTag(t.Name, t.Kind))],
        [.. Prefabs.Select(p => new SpineBackupPrefab(p.Name, p.Number, p.Span))],
        [.. Lists.Select(l => new SpineBackupList(l.Name, l.Type, l.Stride, l.Capacity))],
        [.. Buffers.Select(b => new SpineBackupBuffer(b.Name, b.Type, b.Stride, b.Count, b.Rows, b.File, b.Asset, Fields(b.Fields), b.Uncompared))],
        [.. Relations.Select(r => new SpineBackupRelation(r.Name, r.Key, r.KeyType, r.Stride, r.Capacity))],
        [.. Surfaces], [.. Modules]) { Notes = World.Notes.Codes };

    private static SpineBackupField[] Fields(IReadOnlyDictionary<string, SpineFieldSlot> fields) =>
        [.. fields.OrderBy(f => f.Value.Offset).Select(f => new SpineBackupField(f.Key, f.Value.Offset, f.Value.Size, f.Value.Whole, f.Value.Signed))];

    private static string Fingerprint(SpineWorldLayout w, IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags,
        IReadOnlyList<SpinePrefabSlot> prefabs, IReadOnlyList<SpineListSlot> lists, IReadOnlyList<SpineBufferSlot> buffers, IReadOnlyList<SpineRelationSlot> relations,
        IReadOnlyList<SpineBackupSurface> surfaces, IReadOnlyList<string> modules)
    {
        var text = new StringBuilder();
        text.Append($"w:{w.Ids},{w.CpuIds},{w.Components},{w.Kinds},{w.Queries},{w.Archetypes},{w.Commands},{w.ValueBytes},{w.PoolBytes},{w.Notes};");
        foreach (SpineComponentSlot c in components)
        {
            text.Append($"c:{c.Name},{c.Kind},{c.Stride};");
            Leaves(c.Fields);
        }
        foreach (SpineTagBit t in tags)
            text.Append($"t:{t.Name},{t.Kind};");
        foreach (SpinePrefabSlot p in prefabs)
            text.Append($"p:{p.Name},{p.Number},{p.Span};");
        foreach (SpineListSlot l in lists)
            text.Append($"l:{l.Name},{l.Type},{l.Stride},{l.Capacity};");
        foreach (SpineBufferSlot b in buffers)
        {
            text.Append($"b:{b.Name},{b.Type},{b.Stride},{b.Count},{b.Rows};");
            Leaves(b.Fields);
        }
        foreach (SpineRelationSlot r in relations)
            text.Append($"r:{r.Name},{r.Key},{r.KeyType},{r.Stride},{r.Capacity};");
        foreach (SpineBackupSurface s in surfaces)
            text.Append($"s:{s.Name},{s.Format},{s.Width},{s.Height},{s.ScreenSized},{s.Mips},{s.DepthStencil},{s.MultiFrame},{s.History},{s.Count};");
        foreach (string module in modules)
            text.Append($"m:{module};");
        void Leaves(IReadOnlyDictionary<string, SpineFieldSlot> fields)
        {
            foreach (SpineBackupField f in Fields(fields))
                text.Append($"f:{f.Name},{f.Offset},{f.Size},{f.Whole},{f.Signed};");
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Whether two plans lay their worlds out alike, so one's archetype storage reads right as the other's.</summary>
    public static bool SameWorld(SpinePlan a, SpinePlan b) =>
        SameWorld(Of(a), b);

    public static bool SameWorld(SpineWorldShape shape, SpinePlan next) =>
        shape.World == next.World && shape.Components.Count == next.Components.Count && shape.Tags.Count == next.Tags.Count
        && shape.Components.Zip(next.Components).All(p => p.First.Name == p.Second.Name && p.First.Kind == p.Second.Kind
            && p.First.Stride == p.Second.Stride && p.First.Fields.Count == p.Second.Fields.Count
            && p.First.Fields.All(f => p.Second.Fields.TryGetValue(f.Key, out SpineFieldSlot g) && g == f.Value))
        && shape.Tags.Zip(next.Tags).All(p => p.First.Name == p.Second.Name && p.First.Kind == p.Second.Kind)
        && shape.Prefabs.Select(p => (p.Name, p.Number, p.Span)).SequenceEqual(next.Prefabs.Select(p => (p.Name, p.Number, p.Span)));
}
