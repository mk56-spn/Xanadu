using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Spine;

/// <summary>One scheduled Surface render pass (or Pass Epoch) in topological order.</summary>
internal sealed record SurfacePassPlan(
    string SurfaceName,
    uint SurfaceId,
    int Epoch,
    Texture ColorTarget,
    Texture? DepthTarget,
    LoadOp LoadOp,
    bool IsOffscreen,
    bool NeedsMsaaDepthCopy,
    bool TriggersBackdropSnapshot,
    Texture? BackdropMipTarget,
    uint BackdropBindlessIndex);

/// <summary>
/// Schedules active Surface render passes in topological order:
/// offscreen pooled <c>Surface</c> entities first, followed by <c>FinalFrame</c>
/// (split into Wall #1 Pass Epochs when any fragment shader declares <c>ReadsBackdrop</c>).
/// </summary>
internal static class SpineSurfaceGraph
{
    public static IReadOnlyList<SurfacePassPlan> Build(
        SpinePlan plan,
        IReadOnlyDictionary<string, Texture?[]> surfacePools,
        IReadOnlyDictionary<string, Texture?[]> surfaceDepthPools,
        IReadOnlyDictionary<string, bool> historyFlipped,
        Texture finalFrame,
        Texture? finalDepth,
        Texture? backdropMipTexture,
        uint backdropBindlessIndex,
        bool over)
    {
        // Over another renderer's frame (the host world before the §8.6 cutover), FinalFrame keeps what is there.
        LoadOp first = over ? LoadOp.Load : LoadOp.Clear;
        var passes = new List<SurfacePassPlan>(8);

        // 1. Offscreen Surface pool passes (SurfaceId = 1, 2, ... in declaration order), each pool after those it names.
        var firstIds = new Dictionary<string, uint>(System.StringComparer.Ordinal);
        uint nextId = 1u;
        foreach (SpineSurfacePool sp in plan.SurfacePools)
        {
            firstIds[sp.Name] = nextId;
            nextId += (uint)System.Math.Max(1, sp.Count);
        }
        foreach (SpineSurfacePool sp in Ordered(plan.SurfacePools))
        {
            uint nextSurfId = firstIds[sp.Name];
            int count = System.Math.Max(1, sp.Count);
            if (surfacePools.TryGetValue(sp.Name, out Texture?[]? arr))
            {
                surfaceDepthPools.TryGetValue(sp.Name, out Texture?[]? depthArr);
                int offset = sp.History && historyFlipped.TryGetValue(sp.Name, out bool flipped) && flipped ? count : 0;
                for (int i = 0; i < count && offset + i < arr.Length; i++)
                {
                    if (arr[offset + i] is { } tex)
                    {
                        Texture? depth = depthArr is not null && offset + i < depthArr.Length ? depthArr[offset + i] : null;
                        passes.Add(new SurfacePassPlan(
                            $"{sp.Name}[{i}]", nextSurfId + (uint)i, Epoch: 0, tex, depth,
                            LoadOp.Clear, IsOffscreen: true, NeedsMsaaDepthCopy: false,
                            TriggersBackdropSnapshot: false, BackdropMipTarget: null, BackdropBindlessIndex: 0u));
                    }
                }
            }
        }

        // 2. FinalFrame (SurfaceId = 0), with Wall #1 Pass Epoch split if any fragment reads backdrop
        bool hasBackdropReader = false;
        foreach (FragmentShaderEntry frag in plan.Shaders.Fragments)
        {
            if (frag.ReadsBackdrop) { hasBackdropReader = true; break; }
        }

        if (!hasBackdropReader)
        {
            passes.Add(new SurfacePassPlan(
                "FinalFrame", SurfaceId: 0u, Epoch: 0, finalFrame, DepthTarget: finalDepth,
                first, IsOffscreen: false, NeedsMsaaDepthCopy: false,
                TriggersBackdropSnapshot: false, BackdropMipTarget: null, BackdropBindlessIndex: 0u));
        }
        else
        {
            passes.Add(new SurfacePassPlan(
                "FinalFrame", SurfaceId: 0u, Epoch: 0, finalFrame, DepthTarget: finalDepth,
                first, IsOffscreen: false, NeedsMsaaDepthCopy: false,
                TriggersBackdropSnapshot: true, BackdropMipTarget: backdropMipTexture, BackdropBindlessIndex: 0u));
            passes.Add(new SurfacePassPlan(
                "FinalFrame", SurfaceId: 0u, Epoch: 1, finalFrame, DepthTarget: finalDepth,
                LoadOp.Load, IsOffscreen: false, NeedsMsaaDepthCopy: false,
                TriggersBackdropSnapshot: false, BackdropMipTarget: backdropMipTexture, BackdropBindlessIndex: backdropBindlessIndex));
        }

        return passes;
    }

    /// <summary>The pools in declaration order, except that a pool waits for every pool its <c>after</c> names.</summary>
    private static List<SpineSurfacePool> Ordered(IReadOnlyList<SpineSurfacePool> pools)
    {
        var done = new HashSet<string>(System.StringComparer.Ordinal);
        var order = new List<SpineSurfacePool>(pools.Count);
        var names = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (SpineSurfacePool sp in pools)
            names.Add(sp.Name);
        while (order.Count < pools.Count)
        {
            int before = order.Count;
            foreach (SpineSurfacePool sp in pools)
            {
                if (done.Contains(sp.Name))
                    continue;
                bool ready = true;
                foreach (string a in sp.After ?? [])
                {
                    if (!names.Contains(a))
                        throw new System.InvalidOperationException($"surface pool {sp.Name} is after {a}, which is no surface pool");
                    ready &= done.Contains(a);
                }
                if (!ready)
                    continue;
                done.Add(sp.Name);
                order.Add(sp);
                break;
            }
            if (order.Count == before)
                throw new System.InvalidOperationException("surface pools wait on each other in a ring (their after:)");
        }
        return order;
    }
}
