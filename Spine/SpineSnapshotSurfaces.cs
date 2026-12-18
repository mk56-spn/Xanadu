using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using XSlang.Compiler;

namespace Xanadu.Spine;

/// <summary>
/// One pooled surface texture in a snapshot: the pool it belongs to, its slot (a History pool's two halves are
/// slots <c>0..count-1</c> and <c>count..2*count-1</c>), the texture holding its copy and the ordinal its section
/// is stored under among all of a plan's surface textures.
/// </summary>
internal readonly record struct SpineSurfaceTexture(int Index, SpineBackupSurface Pool, int Slot, Texture Texture);

/// <summary>
/// Surface pool descriptors and matching across plans (Docs/xslang/spine.md §12.3): a pool carries from one plan or
/// snapshot to another when its name, format and declaration still match; one that does not starts clear.
/// </summary>
internal static class SpineSurfaceMatch
{
    public static SpineBackupSurface Of(SpineSurfacePool sp) => new(sp.Name, Normalize(sp.Format), sp.Width, sp.Height,
        sp.ScreenSized, sp.Mips, sp.DepthStencil, sp.Life == PoolLife.MultiFrame, sp.History, sp.Count);

    public static bool Compatible(SpineBackupSurface a, SpineBackupSurface b) =>
        a.Name == b.Name && ParseFormat(a.Format) == ParseFormat(b.Format)
        && a.ScreenSized == b.ScreenSized && a.Width == b.Width && a.Height == b.Height
        && a.Mips == b.Mips && a.DepthStencil == b.DepthStencil && a.MultiFrame == b.MultiFrame
        && a.History == b.History && a.Count == b.Count;

    public static bool Compatible(SpineBackupSurface a, SpineSurfacePool b) => Compatible(a, Of(b));

    public static string Normalize(string format) => format.Trim().ToLowerInvariant();

    public static TextureFormat ParseFormat(string fmt) => Normalize(fmt) switch
    {
        "rgba8" or "rgba8unorm" => TextureFormat.R8G8B8A8Unorm,
        "rgba32f" => TextureFormat.R32G32B32A32Float,
        "rg16f" => TextureFormat.R16G16Float,
        "r32f" => TextureFormat.R32Float,
        _ => TextureFormat.R16G16B16A16Float,
    };

    public static uint LevelSize(uint size, int level) => Math.Max(1u, size >> level);

    public static uint LevelWidth(Texture t, int level) => LevelSize(t.Width, level);

    public static uint LevelHeight(Texture t, int level) => LevelSize(t.Height, level);

    public static long LevelBytes(TextureFormat format, uint width, uint height) => Texture.CalculateSize(format, width, height, 1);

    public static long TextureBytes(Texture texture)
    {
        long total = 0;
        for (int level = 0; level < texture.LevelCount; level++)
            total += LevelBytes(texture.Format, LevelWidth(texture, level), LevelHeight(texture, level));
        return total;
    }

    public static bool CanCopy(Texture from, Texture to) =>
        from.Type == to.Type && from.Format == to.Format && from.Width == to.Width && from.Height == to.Height
        && from.LevelCount == to.LevelCount && from.LayerCountOrDepth == to.LayerCountOrDepth;

    /// <summary>
    /// Whether <paramref name="texture"/> has the size and format <paramref name="pool"/> will resolve to when the world
    /// has not drawn its target yet: a screen-sized pool's size is checked only against the target's own textures.
    /// </summary>
    public static bool MatchesPlan(Texture texture, SpineBackupSurface pool) =>
        texture.Type == TextureType.TwoDimensional && texture.Format == ParseFormat(pool.Format)
        && (pool.ScreenSized || (texture.Width == (uint)Math.Max(1, pool.Width) && texture.Height == (uint)Math.Max(1, pool.Height)))
        && texture.LevelCount == (uint)Math.Max(1, pool.Mips) && texture.LayerCountOrDepth == 1;

    public static void CopyTexture(CopyPass copy, Texture from, Texture to)
    {
        for (int level = 0; level < from.LevelCount; level++)
        {
            uint w = LevelWidth(from, level), h = LevelHeight(from, level);
            copy.CopyTextureToTexture(new TextureLocation { Texture = from.Handle, MipLevel = (uint)level },
                new TextureLocation { Texture = to.Handle, MipLevel = (uint)level }, w, h, 1, cycle: false);
        }
    }

    /// <summary>The ordinal of <paramref name="poolIndex"/>'s first surface texture section.</summary>
    public static int BaseOrdinal(IReadOnlyList<SpineBackupSurface> surfaces, int poolIndex)
    {
        int at = 0;
        for (int i = 0; i < poolIndex; i++)
            at += surfaces[i].Slots;
        return at;
    }
}
