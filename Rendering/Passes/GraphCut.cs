using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// Run to pass (Docs/shader-ide.md "Compute debugging"): the nodes of a material's plan that run this frame. Without a
/// <see cref="CanvasMaterial.Cut"/> the plan runs whole, but for the watch's before copies, which only mean something
/// around a cut. Cut at node k, the stack's own nodes run up to and including k and none after; the generated ones (the
/// debug ring's clear, the watch copies) all run, so what the cut frame left is reported; and the before copies run just
/// before node k, so DATA can show a watched list on both sides of it. A plan with neither is handed back as it is.
/// </summary>
internal sealed class GraphCut
{
    private readonly List<GraphNode> _nodes = [];

    /// <summary>The nodes to run, in order. The list is reused by the next call: walk it before asking again.</summary>
    public IReadOnlyList<GraphNode> Of(CanvasMaterial? material, GraphPlan plan, CompiledBuild? build)
    {
        int? cut = material?.Cut;
        if (build is null || (cut is null && !build.Snapshots))
            return plan.Nodes;
        _nodes.Clear();
        IReadOnlyList<GraphNode> nodes = plan.Nodes;
        for (int k = 0; k < nodes.Count; k++)
        {
            GraphNode node = nodes[k];
            if (k == cut)
                foreach (GraphNode before in nodes)
                    if (Pass(before, build) is { Before: true })
                        _nodes.Add(before);
            CompiledPass? pass = Pass(node, build);
            if (pass is { Before: true })
                continue;
            if (cut is null || k <= cut || pass is { Generated: true })
                _nodes.Add(node);
        }

        return _nodes;
    }

    /// <summary>The pass a node calls; null for the item's own quad and for a set the GPU picks between.</summary>
    private static CompiledPass? Pass(GraphNode node, CompiledBuild build) =>
        node.Kind == NodeKind.Shade || node.Call.Picked ? null : build.Passes[node.Call.Pass];
}
