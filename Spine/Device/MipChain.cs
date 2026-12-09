using MoonWorks.Graphics;

namespace Xanadu.Spine.Device;

/// <summary>A texture's mip levels, each blitted down from the one above (the backdrop pyramid frosted glass reads).</summary>
public static class MipChain
{
    public static void Build(CommandBuffer cmd, Texture mipTarget)
    {
        uint w = mipTarget.Width;
        uint h = mipTarget.Height;
        for (uint m = 0; m + 1 < mipTarget.LevelCount; m++)
        {
            uint nw = Math.Max(1u, w >> 1);
            uint nh = Math.Max(1u, h >> 1);
            cmd.Blit(new BlitInfo
            {
                Source = new BlitRegion { Texture = mipTarget.Handle, MipLevel = m, W = w, H = h },
                Destination = new BlitRegion { Texture = mipTarget.Handle, MipLevel = m + 1, W = nw, H = nh },
                Filter = Filter.Linear,
            });
            w = nw;
            h = nh;
        }
    }
}
