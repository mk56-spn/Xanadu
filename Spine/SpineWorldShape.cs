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
        IReadOnlyList<SpineListSlot> lists, IReadOnlyList<SpineBufferSlot> buffers, IReadOnlyList<SpineRelationSlot> relations,
        IReadOnlyList<SpineBackupSurface> surfaces)
    {
        World = world;
        Components = components;
        Tags = tags;
        Lists = lists;
        Buffers = buffers;
        Relations = relations;
        Surfaces = surfaces;
        Id = Fingerprint(world, components, tags, lists, buffers, relations, surfaces);
    }

    public SpineWorldLayout World { get; }
    public IReadOnlyList<SpineComponentSlot> Components { get; }
    public IReadOnlyList<SpineTagBit> Tags { get; }
    public IReadOnlyList<SpineListSlot> Lists { get; }
    public IReadOnlyList<SpineBufferSlot> Buffers { get; }
    public IReadOnlyList<SpineRelationSlot> Relations { get; }
    public IReadOnlyList<SpineBackupSurface> Surfaces { get; }

    /// <summary>A hash of everything that decides how the world's bytes are laid out.</summary>
    public string Id { get; }

    /// <summary>
    /// This shape with its tags and its systems' lists (<c>system__name</c>) named as <paramref name="renamed"/> says
    /// (old to new), so a carry into a renamed stack's plan matches them by name.
    /// </summary>
    public SpineWorldShape Renamed(IReadOnlyDictionary<string, string> renamed)
    {
        string Tag(string name) => renamed.TryGetValue(name, out string? now) ? now : name;
        string List(string name)
        {
            int at = name.IndexOf("__", StringComparison.Ordinal);
            return at > 0 && renamed.TryGetValue(name[..at], out string? now) ? now + name[at..] : name;
        }
        return new(World, Components, [.. Tags.Select(t => t with { Name = Tag(t.Name) })],
            [.. Lists.Select(l => l with { Name = List(l.Name) })], Buffers, Relations, Surfaces);
    }

    public static SpineWorldShape Of(SpinePlan plan) =>
        new(plan.World, plan.Components, plan.Tags, plan.Lists, plan.Buffers, plan.Relations,
            [.. plan.SurfacePools.Select(SpineSurfaceMatch.Of)]);

    public static SpineWorldShape Of(SpineBackupLayout layout)
    {
        var world = new SpineWorldLayout(layout.Ids, layout.CpuIds, layout.Components, layout.Tags, layout.Queries,
            layout.Archetypes, layout.Commands, layout.ValueBytes, layout.DeclaredPoolBytes);
        var components = new SpineComponentSlot[layout.ComponentSlots.Count];
        for (int i = 0; i < components.Length; i++)
        {
            SpineBackupComponent c = layout.ComponentSlots[i];
            var fields = new Dictionary<string, SpineFieldSlot>(StringComparer.Ordinal);
            foreach (SpineBackupField f in c.Fields)
                fields[f.Name] = new SpineFieldSlot(f.Offset, f.Size, f.Whole, f.Signed);
            components[i] = new SpineComponentSlot(c.Name, c.Kind, c.Stride, fields, null);
        }
        var tags = layout.TagSlots.Select(t => new SpineTagBit(t.Name, t.Kind)).ToArray();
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
            buffers[i] = new SpineBufferSlot(b.Name, b.Type, 0, b.Stride, b.Count, b.Rows, b.File, b.Asset);
        }
        var relations = new SpineRelationSlot[layout.Relations.Count];
        for (int i = 0; i < relations.Length; i++)
        {
            SpineBackupRelation r = layout.Relations[i];
            relations[i] = new SpineRelationSlot(r.Name, i, r.Key, r.KeyType, 0, 0, 0, r.Stride, r.Capacity, 0);
        }
        return new SpineWorldShape(world, components, tags, lists, buffers, relations, layout.Surfaces);
    }

    public SpineBackupLayout ToBackupLayout() => new(
        World.Ids, World.CpuIds, World.Components, World.Kinds - World.Components, World.Queries, World.Archetypes,
        World.Commands, World.ValueBytes, World.PoolBytes,
        [.. Components.Select(c => new SpineBackupComponent(c.Name, c.Kind, c.Stride,
            [.. c.Fields.OrderBy(f => f.Value.Offset).Select(f => new SpineBackupField(f.Key, f.Value.Offset, f.Value.Size, f.Value.Whole, f.Value.Signed))]))],
        [.. Tags.Select(t => new SpineBackupTag(t.Name, t.Kind))],
        [.. Lists.Select(l => new SpineBackupList(l.Name, l.Type, l.Stride, l.Capacity))],
        [.. Buffers.Select(b => new SpineBackupBuffer(b.Name, b.Type, b.Stride, b.Count, b.Rows, b.File, b.Asset))],
        [.. Relations.Select(r => new SpineBackupRelation(r.Name, r.Key, r.KeyType, r.Stride, r.Capacity))],
        [.. Surfaces]);

    private static string Fingerprint(SpineWorldLayout w, IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags,
        IReadOnlyList<SpineListSlot> lists, IReadOnlyList<SpineBufferSlot> buffers, IReadOnlyList<SpineRelationSlot> relations,
        IReadOnlyList<SpineBackupSurface> surfaces)
    {
        var text = new StringBuilder();
        text.Append($"w:{w.Ids},{w.CpuIds},{w.Components},{w.Kinds},{w.Queries},{w.Archetypes},{w.Commands},{w.ValueBytes},{w.PoolBytes};");
        foreach (SpineComponentSlot c in components)
        {
            text.Append($"c:{c.Name},{c.Kind},{c.Stride};");
            foreach (KeyValuePair<string, SpineFieldSlot> f in c.Fields.OrderBy(f => f.Value.Offset))
                text.Append($"f:{f.Key},{f.Value.Offset},{f.Value.Size},{f.Value.Whole},{f.Value.Signed};");
        }
        foreach (SpineTagBit t in tags)
            text.Append($"t:{t.Name},{t.Kind};");
        foreach (SpineListSlot l in lists)
            text.Append($"l:{l.Name},{l.Type},{l.Stride},{l.Capacity};");
        foreach (SpineBufferSlot b in buffers)
            text.Append($"b:{b.Name},{b.Type},{b.Stride},{b.Count},{b.Rows};");
        foreach (SpineRelationSlot r in relations)
            text.Append($"r:{r.Name},{r.Key},{r.KeyType},{r.Stride},{r.Capacity};");
        foreach (SpineBackupSurface s in surfaces)
            text.Append($"s:{s.Name},{s.Format},{s.Width},{s.Height},{s.ScreenSized},{s.Mips},{s.DepthStencil},{s.MultiFrame},{s.History},{s.Count};");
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
        && shape.Tags.Zip(next.Tags).All(p => p.First.Name == p.Second.Name && p.First.Kind == p.Second.Kind);
}
