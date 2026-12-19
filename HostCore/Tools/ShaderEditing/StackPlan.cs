using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One pass of a stack's plan (a <c>[Pass]</c>, a draw, the item's own quad).</summary>
internal struct PlanPass : ITag { }

/// <summary>A plan's <c>List</c> or <c>Stored</c>.</summary>
internal struct BufferResource : ITag { }

/// <summary>A plan's <c>Image</c>.</summary>
internal struct ImageResource : ITag { }

/// <summary>The target's depth.</summary>
internal struct DepthResource : ITag { }

/// <summary>The target's colour, where the stack draws.</summary>
internal struct FrameResource : ITag { }

/// <summary>A copy of the frame drawn so far, sampled by a shade.</summary>
internal struct ScreenResource : ITag { }

/// <summary>Marked on a plan resource whose live GPU data the IDE watches in the DATA dock.</summary>
internal struct Watched : ITag { }

/// <summary>A pass using a resource, and how (read, write or both); the resource's incoming links are its users.</summary>
internal struct Access(Entity target, GraphAccess how) : ILinkRelation
{
    public Entity Target = target;
    public GraphAccess How = how;

    public readonly Entity GetRelationKey() => Target;
}

/// <summary>
/// The open stack's plan as entities: one per pass (<see cref="PlanPass"/>) and per
/// resource (a kind tag), children of <see cref="Root"/>, each with its <see cref="Name"/>, the passes linked to what
/// they read and write. Made again from each good compile's <see cref="StackGraph"/>, keeping an entity whose name
/// is still planned, so a selection survives typing. The graph's numbers (sizes, threads, formats) stay on the graph
/// (<see cref="Shown"/>); the entities are who is who and who touches whom.
/// </summary>
internal sealed class StackPlan(EntityStore entities) : IDisposable
{
    private static readonly Tags Kinds = Tags.Get<BufferResource, ImageResource, DepthResource, FrameResource, ScreenResource>();

    public Entity Root { get; } = entities.CreateEntity();

    /// <summary>The graph the entities were last made from; null before a good compile.</summary>
    public StackGraph? Shown { get; private set; }

    /// <summary>Changes whenever the entities, their links, the selection or watches change; never the same for two plans.</summary>
    public int Version { get; private set; } = ++_versions;

    /// <summary>Changes only when the set of watched resources changes, triggering a recompile with watch lowering.</summary>
    public int WatchVersion { get; private set; }

    private static int _versions;

    /// <summary>The one selected pass or resource; null when none is.</summary>
    public Entity Picked => Root.ChildEntities.FirstOrDefault(child => child.Tags.Has<Selected>());

    public IEnumerable<Entity> Passes => Root.ChildEntities.Where(child => child.Tags.Has<PlanPass>());

    public IEnumerable<Entity> Resources => Root.ChildEntities.Where(child => child.Tags.HasAny(Kinds));

    /// <summary>Watched buffer resource names, in plan order.</summary>
    public string[] WatchedBuffers =>
        [.. Root.ChildEntities.Where(child => child.Tags.Has<BufferResource>() && child.Tags.Has<Watched>()).Select(child => child.GetComponent<Name>().Value)];

    /// <summary>The watched image resource name, if any (at most one image is watched at a time).</summary>
    public string? WatchedImage =>
        Root.ChildEntities.FirstOrDefault(child => child.Tags.Has<ImageResource>() && child.Tags.Has<Watched>()) is { IsNull: false } img
            ? img.GetComponent<Name>().Value
            : null;

    /// <summary>Every watched resource entity (buffers and image), in plan order.</summary>
    public IEnumerable<Entity> WatchedResources =>
        Root.ChildEntities.Where(child => child.Tags.Has<Watched>());

    /// <summary>Whether <paramref name="thing"/> can be watched (a user buffer or image).</summary>
    public static bool IsWatchable(Entity thing) =>
        !thing.IsNull && (thing.Tags.Has<BufferResource>() || thing.Tags.Has<ImageResource>()) && !StackGraph.Generated(thing.GetComponent<Name>().Value);

    /// <summary>
    /// Whether DATA can show <paramref name="thing"/> of this plan: in a GPU world, its lists, pools, events, relations,
    /// components and tags (<see cref="Xanadu.Slang.Spine.SpineRows"/>), not its inboxes and outboxes.
    /// </summary>
    public bool CanWatch(Entity thing) =>
        IsWatchable(thing) && (Shown is not { IsWorld: true } || ResourceOf(thing)?.Called is null or "list" or "pool" or "event" or "relation" or "component" or "tag");

    /// <summary>Toggles watching <paramref name="thing"/>; watching a canvas stack's image unwatches the one before (its viewer copies one).</summary>
    public bool ToggleWatch(Entity thing) => Watch(thing, !thing.Tags.Has<Watched>());

    /// <summary>Sets whether <paramref name="thing"/> is watched; returns true when it is now watched.</summary>
    public bool Watch(Entity thing, bool on)
    {
        if (!CanWatch(thing))
            return false;
        if (on && thing.Tags.Has<ImageResource>() && Shown is not { IsWorld: true })
            foreach (Entity other in Root.ChildEntities)
                if (other != thing && other.Tags.Has<ImageResource>() && other.Tags.Has<Watched>())
                    other.SetTag<Watched>(false);
        if (thing.Tags.Has<Watched>() == on)
            return on;
        thing.SetTag<Watched>(on);
        WatchVersion++;
        Version = ++_versions;
        return on;
    }

    /// <summary>
    /// Makes the entities match <paramref name="graph"/>: new names added, gone ones deleted, links made again. Nodes
    /// sharing a name (the rounds of a loop) are one pass entity.
    /// </summary>
    public void Follow(StackGraph graph)
    {
        Shown = graph;
        var kept = new HashSet<Entity>();
        Entity[] passes = [.. graph.Passes.Select(pass => Keep(pass.Name, Tags.Get<PlanPass>(), kept))];
        Entity[] resources = [.. graph.Resources.Select(resource => Keep(resource.Name, KindTag(resource.Kind), kept))];
        foreach (Entity gone in Root.ChildEntities.Where(child => !kept.Contains(child)).ToList())
            gone.DeleteEntity();

        foreach (Entity pass in passes)
        {
            foreach (Entity target in Targets(pass.GetRelations<Access>()))
                pass.RemoveRelation<Access>(target);
        }
        foreach (GraphEdge edge in graph.Edges)
        {
            Entity pass = passes[edge.Pass], resource = resources[edge.Resource];
            GraphAccess had = 0;
            foreach (Access use in pass.GetRelations<Access>())
                if (use.Target == resource)
                    had = use.How;
            pass.AddRelation(new Access(resource, had | edge.Access));
        }
        Version = ++_versions;
    }

    /// <summary>Selects <paramref name="thing"/> (one of the plan's), or nothing with a null entity.</summary>
    public void Pick(Entity thing)
    {
        foreach (Entity child in Root.ChildEntities)
            child.SetTag<Selected>(child == thing);
        Version = ++_versions;
    }

    /// <summary>The pass or resource of that name; a null entity when the plan has none.</summary>
    public Entity Named(string name) => Root.ChildEntities.FirstOrDefault(child => child.GetComponent<Name>().Value == name);

    /// <summary>The graph's resource an entity stands for, by name; null when it isn't one.</summary>
    public GraphResource? ResourceOf(Entity thing) =>
        thing.Tags.HasAny(Kinds) ? Shown?.Resources.FirstOrDefault(resource => resource.Name == thing.GetComponent<Name>().Value) : null;

    /// <summary>The graph's pass an entity stands for, by name; null when it isn't one.</summary>
    public GraphPass? PassOf(Entity thing) =>
        thing.Tags.Has<PlanPass>() ? Shown?.Passes.FirstOrDefault(pass => pass.Name == thing.GetComponent<Name>().Value) : null;

    /// <summary>How many of the plan's nodes a pass entity stands for: a pass the frame runs again in rounds counts each.</summary>
    public int Runs(Entity pass)
    {
        string name = pass.GetComponent<Name>().Value;
        return Shown?.Passes.Count(node => node.Name == name) ?? 0;
    }

    /// <summary>The entities a pass's links point at, copied out so the links can change.</summary>
    public static List<Entity> Targets<T>(Relations<T> links)
        where T : struct, ILinkRelation
    {
        var targets = new List<Entity>();
        foreach (T link in links)
            targets.Add(link.GetRelationKey());
        return targets;
    }

    /// <summary>The resources a pass uses <paramref name="how"/> (one of read or write).</summary>
    public static List<Entity> Used(Entity pass, GraphAccess how)
    {
        var targets = new List<Entity>();
        foreach (Access use in pass.GetRelations<Access>())
            if ((use.How & how) != 0)
                targets.Add(use.Target);
        return targets;
    }

    /// <summary>The passes that use a resource <paramref name="how"/> (one of read or write).</summary>
    public static List<Entity> Users(Entity resource, GraphAccess how)
    {
        var users = new List<Entity>();
        foreach (EntityLink<Access> link in resource.GetIncomingLinks<Access>())
            if ((link.Entity.GetRelation<Access, Entity>(resource).How & how) != 0)
                users.Add(link.Entity);
        return users;
    }

    private Entity Keep(string name, Tags kind, HashSet<Entity> kept)
    {
        // One entity a name: a pass the plan runs again (a round of a loop) is the same pass.
        Entity found = Root.ChildEntities.FirstOrDefault(child => child.Tags.HasAll(kind) && child.GetComponent<Name>().Value == name);
        if (found.IsNull)
        {
            found = Root.Store.CreateEntity(new Name(name));
            found.AddTags(kind);
            Root.AddChild(found);
        }
        kept.Add(found);
        return found;
    }

    private static Tags KindTag(GraphResourceKind kind) => kind switch
    {
        GraphResourceKind.Buffer => Tags.Get<BufferResource>(),
        GraphResourceKind.Image => Tags.Get<ImageResource>(),
        GraphResourceKind.Depth => Tags.Get<DepthResource>(),
        GraphResourceKind.Frame => Tags.Get<FrameResource>(),
        _ => Tags.Get<ScreenResource>(),
    };

    public void Dispose()
    {
        foreach (Entity child in Root.ChildEntities.ToList())
            child.DeleteEntity();
        Root.DeleteEntity();
    }
}
