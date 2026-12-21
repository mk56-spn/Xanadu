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
/// pairs with each corner system whose columns and tags it names too; a look that doesn't pairs with the quad only. A draw's
/// pipeline is its pair's place in this list; draw prep skips an entity whose source and look make no pair.
/// </summary>
public static class SpinePairs
{
    public static IReadOnlyList<SpinePair> Of(SpineIr ir)
    {
        var pairs = new List<SpinePair>();
        for (int f = 0; f < ir.FragmentSystems.Count; f++)
        {
            HashSet<string> wears = Wears(ir.FragmentSystems[f].Domain.Columns, ir.FragmentSystems[f].Domain.With);
            if (!wears.Contains(DynamicMesh.Name))
            {
                pairs.Add(new SpinePair(0, f));
                continue;
            }

            for (int c = 0; c < ir.CornerSystems.Count; c++)
                if (Wears(ir.CornerSystems[c].Corner.Columns, ir.CornerSystems[c].Corner.With).IsSubsetOf(wears))
                    pairs.Add(new SpinePair(c + 1, f));
        }

        if (pairs.Count > SpinePlan.MaxPipelines)
            throw new XsError("spine", 0,
                $"{ir.FragmentSystems.Count} looks over {ir.CornerSystems.Count} corner systems make {pairs.Count} pipelines; a pass holds {SpinePlan.MaxPipelines}");
        return pairs;
    }

    /// <summary>What an entity must have for a look or a geometry system: the components it reads, and what it filters by.</summary>
    private static HashSet<string> Wears(IReadOnlyList<Column> columns, IReadOnlyList<string>? with) => [.. columns.Select(c => c.Type), .. with ?? []];

    /// <summary>
    /// The meshlet systems each look is drawn over: a look pairs with every meshlet system it shares a component or tag
    /// with (the shape a meshlet system cuts, or anything else both name), in the order the systems are written. Draw prep draws an
    /// entity with the first pair of its look whose meshlet system's columns the entity wears all of.
    /// </summary>
    public static IReadOnlyList<SpineMeshPair> Mesh(SpineIr ir)
    {
        var pairs = new List<SpineMeshPair>();
        for (int f = 0; f < ir.FragmentSystems.Count; f++)
        {
            HashSet<string> wears = Wears(ir.FragmentSystems[f].Domain.Columns, ir.FragmentSystems[f].Domain.With);
            if (wears.Contains(DynamicMesh.Name))
                continue;
            for (int g = 0; g < ir.GeometrySystems.Count; g++)
                if (Wears(ir.GeometrySystems[g].Meshlet.Columns ?? [], ir.GeometrySystems[g].Meshlet.With).Overlaps(wears))
                    pairs.Add(new SpineMeshPair(g, f));
        }

        if (pairs.Count > SpinePlan.MaxGeometry)
            throw new XsError("spine", 0, $"{pairs.Count} meshlet systems with their looks; a plan draws with {SpinePlan.MaxGeometry} at most");
        return pairs;
    }
}
