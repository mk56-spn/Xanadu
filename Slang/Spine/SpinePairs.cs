using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>One pipeline a pass draws with: a vertex source (0 the <c>DrawRect</c> quad, then each corner system) and a look.</summary>
public readonly record struct SpinePair(int Source, int Fragment);

/// <summary>A meshlet system drawn with a look: one mesh shader and pipeline (<see cref="SpinePairs.Mesh"/>).</summary>
public readonly record struct SpineMeshPair(int Geometry, int Fragment);

/// <summary>
/// The pipelines a plan's passes hold: only the vertex source and look pairs an
/// entity can reach, not every source with every look. A look that reads <c>DynamicMesh</c> is drawn over a mesh, so it
/// pairs with each corner system whose columns it reads too; a look that doesn't pairs with the quad only. A draw's
/// pipeline is its pair's place in this list; draw prep skips an entity whose source and look make no pair.
/// </summary>
public static class SpinePairs
{
    public static IReadOnlyList<SpinePair> Of(SpineIr ir)
    {
        var pairs = new List<SpinePair>();
        for (int f = 0; f < ir.FragmentSystems.Count; f++)
        {
            IReadOnlyList<Column> reads = ir.FragmentSystems[f].Domain.Columns;
            if (!reads.Any(c => c.Type == DynamicMesh.Name))
            {
                pairs.Add(new SpinePair(0, f));
                continue;
            }

            for (int c = 0; c < ir.CornerSystems.Count; c++)
                if (ir.CornerSystems[c].Corner.Columns.All(col => reads.Any(r => r.Type == col.Type)))
                    pairs.Add(new SpinePair(c + 1, f));
        }

        if (pairs.Count > SpinePlan.MaxPipelines)
            throw new XsError("spine", 0,
                $"{ir.FragmentSystems.Count} looks over {ir.CornerSystems.Count} corner systems make {pairs.Count} pipelines; a pass holds {SpinePlan.MaxPipelines}");
        return pairs;
    }

    /// <summary>
    /// The meshlet systems each look is drawn over: a look pairs with every meshlet system it reads a column of (the
    /// shape a meshlet system cuts, or anything else it reads), in the order the systems are written. Draw prep draws an
    /// entity with the first pair of its look whose meshlet system's columns the entity wears all of.
    /// </summary>
    public static IReadOnlyList<SpineMeshPair> Mesh(SpineIr ir)
    {
        var pairs = new List<SpineMeshPair>();
        for (int f = 0; f < ir.FragmentSystems.Count; f++)
        {
            FragmentDomain look = ir.FragmentSystems[f].Domain;
            if (look.Columns.Any(c => c.Type == DynamicMesh.Name))
                continue;
            for (int g = 0; g < ir.GeometrySystems.Count; g++)
                if (ir.GeometrySystems[g].Meshlet.Columns is { Count: > 0 } cols
                    && cols.Any(col => look.Columns.Any(r => r.Type == col.Type) || look.With.Contains(col.Type)))
                    pairs.Add(new SpineMeshPair(g, f));
        }

        if (pairs.Count > SpinePlan.MaxGeometry)
            throw new XsError("spine", 0, $"{pairs.Count} meshlet systems with their looks; a plan draws with {SpinePlan.MaxGeometry} at most");
        return pairs;
    }
}
