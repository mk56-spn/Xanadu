using System.Collections.Generic;
using System.Linq;
using Xanadu.Rendering;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>What the UI may ask about materials (<see cref="HostPlatform"/>), answered by the renderer's pipelines.</summary>
internal static class HostMaterials
{
    public static void Use(CanvasRenderer renderer)
    {
        HostPlatform.MaterialReady = renderer.Pipelines.Ready;
        HostPlatform.DescribeMaterial = material => Describe(renderer, material);
    }

    /// <summary>A material's values as the compiled effect declares them, for the F2 tuner.</summary>
    private static IReadOnlyList<MaterialParam>? Describe(CanvasRenderer renderer, CanvasMaterial material)
    {
        CanvasEffect effect = renderer.Pipelines.Effect(material);
        return effect == renderer.Pipelines.Plain ? null : effect.Compiled.Params.Select(MaterialParams.Describe).ToList();
    }
}
