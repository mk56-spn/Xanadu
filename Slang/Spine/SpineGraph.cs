using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A Spine plan as the render graph the IDE draws (<see cref="StackGraph"/>): a pass for each step in the order it runs and
/// for each look, a resource for each component, tag, list, pool, inbox and outbox they share, grouped by module. Which
/// buffers a step touches is what its compiled code does (<see cref="Doll1Step.ReadsSlots"/>); which components,
/// which all live in the one world buffer, is what its source says (<see cref="SpineUses"/>).
/// </summary>
public static class SpineGraph
{
    public static StackGraph Of(SpinePlan plan)
    {
        var passes = new List<GraphPass>();
        var resources = new List<GraphResource>();
        var edges = new List<GraphEdge>();
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        var slots = new Dictionary<int, int>();

        void Slot(int slot, string name, long bytes, string called, string detail) => slots[slot] = Add(GraphResourceKind.Buffer, name, bytes, detail, called);

        int Add(GraphResourceKind kind, string name, long bytes, string detail, string? called = null)
        {
            places[name] = resources.Count;
            resources.Add(new GraphResource(kind, name, bytes) { Detail = detail, Called = called });
            return resources.Count - 1;
        }

        void Edge(int pass, int resource, GraphAccess how)
        {
            int at = edges.FindIndex(e => e.Pass == pass && e.Resource == resource);
            if (at < 0)
                edges.Add(new GraphEdge(pass, resource, how));
            else
                edges[at] = edges[at] with { Access = edges[at].Access | how };
        }

        Add(GraphResourceKind.Frame, SpineUses.Frame, 0, "");
        foreach (SpineSurfacePool pool in plan.SurfacePools)
            Add(GraphResourceKind.Image, pool.Name, 0, $"{pool.Format} · {(pool.ScreenSized ? "screen" : $"{pool.Width}×{pool.Height}")}{(pool.Count > 1 ? $" × {pool.Count}" : "")}{(pool.History ? " · last frame" : "")}");
        foreach (SpineComponentSlot c in plan.Components)
            Add(GraphResourceKind.Buffer, c.Name, 0, $"{c.Stride} B an entity", "component");
        foreach (SpineTagBit tag in plan.Tags)
            Add(GraphResourceKind.Buffer, tag.Name, 0, "", "tag");
        foreach (SpinePrefabSlot prefab in plan.Prefabs)
            Add(GraphResourceKind.Buffer, prefab.Name, 0, "", "prefab");
        foreach (SpineListSlot list in plan.Lists)
            Slot(list.BdaSlot, list.Shown, (long)list.Stride * list.Capacity, "list", $"{list.Type} · {list.Capacity} rows");
        foreach (SpineEventSlot evt in plan.Events)
            Slot(evt.BdaSlot, evt.Name, (long)Math.Max(1, evt.Stride) * evt.Capacity, "event", $"{evt.Name} · {evt.Capacity} a frame");
        foreach (SpineRelationSlot relation in plan.Relations)
            Slot(relation.RowsBdaSlot, relation.Name, relation.RowsBytes(relation.Capacity), "relation", $"{relation.Name} by {relation.Key} · {relation.Capacity} rows");
        foreach (SpineBufferSlot buffer in plan.Buffers)
            if (!buffer.Hidden)
                Slot(buffer.BdaSlot, buffer.Shown, buffer.Bytes, buffer.Singleton ? "singleton" : "pool", (buffer.Asset ?? buffer.File) is { } from ? $"{buffer.Type} · {from}" : buffer.Type);
        foreach (SpineInboxSlot inbox in plan.Inboxes)
            Slot(inbox.BdaSlot, inbox.Name, 0, "inbox", inbox.Type);
        foreach (SpineOutboxSlot outbox in plan.Outboxes)
            Slot(outbox.BdaSlot, outbox.Name, (long)outbox.Stride * outbox.Capacity, "outbox", outbox.Type);

        int Pass(string name, bool compute, Doll1Step? step)
        {
            SpineUses? uses = plan.Uses.GetValueOrDefault(step?.Name ?? name);
            passes.Add(new GraphPass(name, compute ? StackRole.Graph : StackRole.Shade, compute, step?.Rounds ?? 1,
                step is null || step.Args is not null ? 0 : (long)step.DirectX * step.DirectY * step.GroupSizeX * step.GroupSizeY)
            {
                Place = compute ? NodePlace.Prelude : NodePlace.Exit,
                Kind = compute ? NodeKind.Compute : NodeKind.Draw,
                Indirect = step is not null && (step.Args is not null || step.Batched || step.Prewritten),
            });
            foreach (string read in uses?.Reads ?? [])
                if (places.TryGetValue(read, out int at))
                    Edge(passes.Count - 1, at, GraphAccess.Read);
            foreach (string write in uses?.Writes ?? [])
                if (places.TryGetValue(write, out int at))
                    Edge(passes.Count - 1, at, GraphAccess.Write);
            return passes.Count - 1;
        }

        foreach (Doll1Step step in plan.Doll1Steps)
        {
            if (Hidden(step.Name))
                continue;
            int pass = Pass(step.Label, compute: true, step);
            foreach (int slot in step.ReadsSlots)
                if (slots.TryGetValue(slot, out int at))
                    Edge(pass, at, GraphAccess.Read);
            foreach (int slot in step.WritesSlots)
                if (slots.TryGetValue(slot, out int at))
                    Edge(pass, at, GraphAccess.Write);
        }
        foreach (GeometryShaderEntry mesh in plan.Shaders.Geometry.DistinctBy(g => g.Name))
            Edge(Pass(mesh.Name, compute: false, null), places[SpineUses.Frame], GraphAccess.Write);
        foreach (CornerShaderEntry corner in plan.Shaders.Corners)
            Edge(Pass(corner.Name, compute: false, null), places[SpineUses.Frame], GraphAccess.Write);
        foreach (FragmentShaderEntry look in plan.Shaders.Fragments)
            Pass(look.Name, compute: false, null);

        // What nothing here touches (a module's components this program never uses) says nothing about how it runs.
        HashSet<int> used = [.. edges.Select(e => e.Resource), places[SpineUses.Frame]];
        int[] kept = new int[resources.Count];
        var shown = new List<GraphResource>();
        for (int i = 0; i < resources.Count; i++)
        {
            kept[i] = shown.Count;
            if (used.Contains(i) && !SpinePick.Owns(resources[i].Name) && !SpineWorldList.Owns(resources[i].Name) && !SpineKindRows.Owns(resources[i].Name) && !SpineTimeline.Owns(resources[i].Name) && !SpineWatch.Owns(resources[i].Name))
                shown.Add(resources[i]);
        }
        return StackGraph.From(passes, shown, [.. edges.Select(e => e with { Resource = kept[e.Resource] })],
            [.. plan.Doll1Steps.Where(s => !Hidden(s.Name) && plan.Uses.ContainsKey(s.Name))
                .Select(s => (s.Label, plan.Uses[s.Name].Module))
                .Concat(plan.Uses.Where(u => passes.Exists(p => p.Name == u.Key)).Select(u => (u.Key, u.Value.Module)))
                .DistinctBy(p => p.Item1)
                .GroupBy(p => p.Module)
                .Select(g => new GraphGroup(Regex.Replace(g.Key, @"^.*/|\.xs$", ""), [.. g.Select(p => p.Item1)]))]);
    }

    /// <summary>The plan's nodes as a cut counts them (<c>DebugStepCut</c>): each step by its call path or name, null for one the IDE added.</summary>
    public static string?[] Nodes(SpinePlan plan) => [.. plan.Doll1Steps.Select(step => Hidden(step.Name) ? null : step.Label)];

    /// <summary>Whether a step is the IDE's, not the program's.</summary>
    private static bool Hidden(string step) => StackGraph.Generated(step) || step == SpinePick.Frame || SpineWorldList.IsStep(step) || SpineKindRows.IsStep(step) || SpineTimeline.IsStep(step) || SpineWatch.IsStep(step);
}
