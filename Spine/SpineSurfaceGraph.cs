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
        Texture finalFrame,
        Texture? finalDepth,
        Texture? backdropMipTexture,
        uint backdropBindlessIndex,
        bool over)
    {
        // Over another renderer's frame (the host world before the §8.6 cutover), FinalFrame keeps what is there.
        LoadOp first = over ? LoadOp.Load : LoadOp.Clear;
        var passes = new List<SurfacePassPlan>(8);

        // 1. Offscreen Surface pool passes (SurfaceId = 1, 2, ...)
        uint nextSurfId = 1u;
        foreach (SpineSurfacePool sp in plan.SurfacePools)
        {
            int count = System.Math.Max(1, sp.Count);
            if (surfacePools.TryGetValue(sp.Name, out Texture?[]? arr))
            {
                surfaceDepthPools.TryGetValue(sp.Name, out Texture?[]? depthArr);
                for (int i = 0; i < count && i < arr.Length; i++)
                {
                    if (arr[i] is { } tex)
                    {
                        Texture? depth = depthArr is not null && i < depthArr.Length ? depthArr[i] : null;
                        passes.Add(new SurfacePassPlan(
                            $"{sp.Name}[{i}]", nextSurfId + (uint)i, Epoch: 0, tex, depth,
                            LoadOp.Clear, IsOffscreen: true, NeedsMsaaDepthCopy: false,
                            TriggersBackdropSnapshot: false, BackdropMipTarget: null, BackdropBindlessIndex: 0u));
                    }
                }
            }
            nextSurfId += (uint)count;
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
}
