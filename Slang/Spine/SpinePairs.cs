using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>One pipeline a pass draws with: a vertex source (0 the <c>DrawRect</c> quad, then each corner system) and a look.</summary>
public readonly record struct SpinePair(int Source, int Fragment);

/// <summary>
/// The pipelines a plan's passes hold (Docs/xslang/spine.md §9.3 item 8): only the vertex source and look pairs an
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
}
