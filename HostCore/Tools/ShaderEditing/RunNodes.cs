using System.Linq;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The nodes of a stack's plan as run to pass names them (Docs/shader-ide.md "Compute debugging"), by their place in
/// the plan the renderer runs: each pass's name as the board and the RESOURCES panel give it, the item's quad as
/// <c>shade</c>, and null for a node the IDE's lowering generated (the debug ring's clear, a watch copy), which a cut
/// runs anyway and so is never a place to stop.
/// </summary>
internal static class RunNodes
{
    public static string?[] Of(CompiledShader stack, Func<string, BuildValue?> uniform)
    {
        GraphPlan plan = GraphPlan.Of(stack, uniform);
        var names = new string?[plan.Nodes.Count];
        for (int k = 0; k < names.Length; k++)
            names[k] = Name(plan.Nodes[k], stack.Build);
        return names;
    }

    private static string? Name(GraphNode node, CompiledBuild? build)
    {
        if (node.Kind == NodeKind.Shade || build is null)
            return "shade";
        if (node.Call.Picked)
            return string.Join(" | ", Enumerable.Range(0, node.Call.PickedCount).Select(p => build.Passes[node.Call.PickedPass(p)].Name));
        CompiledPass pass = build.Passes[node.Call.Pass];
        return pass.Generated ? null : pass.Name;
    }

    /// <summary>Where a run to <paramref name="name"/> stops: its first node after <paramref name="from"/>, else its first; -1 without one.</summary>
    public static int Next(string?[] nodes, string name, int? from)
    {
        int first = Array.IndexOf(nodes, name);
        if (first < 0 || from is not { } at)
            return first;
        int next = Array.IndexOf(nodes, name, Math.Min(at + 1, nodes.Length));
        return next >= 0 ? next : first;
    }

    /// <summary>The stack's own node one <paramref name="step"/> (+1 or -1) on from <paramref name="at"/>; <paramref name="at"/> when there's none.</summary>
    public static int Step(string?[] nodes, int at, int step)
    {
        for (int k = at + step; k >= 0 && k < nodes.Length; k += step)
            if (nodes[k] is not null)
                return k;
        return at;
    }

    /// <summary>The stack's own nodes up to <paramref name="at"/>, and of them all: <c>node 3 of 7</c>.</summary>
    public static (int Place, int Count) Count(string?[] nodes, int at)
    {
        int place = 0, count = 0;
        for (int k = 0; k < nodes.Length; k++)
        {
            if (nodes[k] is null)
                continue;
            count++;
            if (k <= at)
                place++;
        }

        return (place, count);
    }
}
