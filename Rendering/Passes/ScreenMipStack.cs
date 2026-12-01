using MoonWorks.Graphics;
using Xanadu.Rendering.Gpu;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// Builds the screen copy's Gaussian blur pyramid through the <c>Assets/Shaders/Engine/screen_mips</c>
/// graph stack (Docs/render-graph.md): six <c>[Pixels]</c> passes downsample into pooled images, which
/// then blit into <see cref="FrameTargets.Screen"/>'s mip levels 1..6.
/// </summary>
internal sealed class ScreenMipStack(GraphRunner graphs, FrameTargets targets)
{
    public const string Path = "Assets/Shaders/Engine/screen_mips";

    private readonly CanvasMaterial _material = new(Path, instance: "screen_mips");

    public void Build(CommandBuffer commands)
    {
        if (graphs.RunHostedPixels(commands, _material) is not { } set)
            return;

        int levels = Math.Min(set.Images.Length, (int)targets.ScreenLevels - 1);
        for (int k = 0; k < levels; k++)
        {
            uint dstW = Math.Max(1u, targets.Width >> (k + 1));
            uint dstH = Math.Max(1u, targets.Height >> (k + 1));
            (uint srcW, uint srcH) = set.Extents[k];
            commands.Blit(new BlitInfo
            {
                Source = new BlitRegion { Texture = set.Images[k].Handle, W = srcW, H = srcH },
                Destination = new BlitRegion { Texture = targets.Screen.Handle, MipLevel = (uint)(k + 1), W = dstW, H = dstH },
                Filter = Filter.Linear,
            });
        }
    }
}
