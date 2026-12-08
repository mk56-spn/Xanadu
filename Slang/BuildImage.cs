using System.Numerics;

namespace Xanadu.Slang;

/// <summary>The texture dimensionality of a graph image.</summary>
public enum ImageKind
{
    Texture2D,
    Texture3D,
    Texture2DArray,
}

/// <summary>Hardware stencil behavior on a <c>[Draw]</c> or <c>[MeshDraw]</c> pass targeting a <c>[DepthStencil]</c> image.</summary>
public enum StencilMode
{
    None,
    /// <summary>Z-fail (Carmack's Reverse) two-sided shadow volume: depth test Less, depth write off, back depth-fail IncWrap, front depth-fail DecWrap.</summary>
    Volume,
    /// <summary>Passes where stencil == 0; depth test and depth write off.</summary>
    Equal,
    /// <summary>Passes where stencil != 0; depth test and depth write off.</summary>
    NotEqual,
}

/// <summary>
/// An image a graph declares: <c>Image&lt;T&gt; name;</c>, <c>Image3D&lt;T&gt; name;</c>, or <c>ImageArray&lt;T&gt; name;</c>,
/// with a <c>[Scale(s)]</c> or <c>[Size(w, h)]</c> (<see cref="ImageSize"/>), optional <c>[Mips]</c>/<c>[Mips(n)]</c>,
/// <c>[Layers(n)]</c>, and <c>[Clear(value)]</c>.
/// </summary>
/// <param name="Format">Its texel format as Slang names it, worked out from what it holds (<see cref="BuildDeclarations"/>).</param>
/// <param name="Clear">What every texel holds before the item's first node touches it.</param>
/// <param name="Life">How long what it holds lasts: the frame, or longer.</param>
/// <param name="Source">For a <see cref="ImageLife.History"/>, the image (its place) it is last frame's copy of; -1 otherwise.</param>
/// <param name="Size">How big it is: the item's box (the default), a part of it, or fixed.</param>
/// <param name="Channels">For a packed texture (<see cref="ImagePacking"/>), each channel's clear; null: every channel is <paramref name="Clear"/>.</param>
/// <param name="Shared">
/// Marked <c>[Shared]</c>: the frame's one image of this name and format, whatever material declares it, cleared at its
/// first use in the frame. Its size is the screen's (<paramref name="Size"/> scales the screen, or is fixed), so it is
/// read and written at <c>i.pixel</c>, not <c>group.pixel</c>.
/// </param>
/// <param name="View">
/// Marked <c>[View]</c>: the host's, drawn before the graph runs from the canvas subtree its material names under this
/// name. rgba8 and the screen's size like a shared one, read at <c>i.pixel</c>; nothing in the graph writes it.
/// </param>
/// <param name="Depth">
/// Marked <c>[Depth]</c>: a 32-bit hardware depth texture (<c>d32f</c>), written as a <c>[Draw]</c> or <c>[MeshDraw]</c>'s
/// depth target and read through <c>sampled()</c>.
/// </param>
/// <param name="Kind">Whether it is 2D, 3D volume, or 2D array.</param>
/// <param name="DepthOrLayers">Volume depth for <see cref="ImageKind.Texture3D"/>, layer count for <see cref="ImageKind.Texture2DArray"/>, 1 for 2D.</param>
/// <param name="Mips">Mip count: 1 for single-level, 0 for full chain (<c>[Mips]</c>), or explicit <c>n &gt;= 2</c> (<c>[Mips(n)]</c>).</param>
public sealed record BuildImage(string Name, string Format, string Type, float Clear, int Start, int End,
    ImageLife Life = ImageLife.Frame, int Source = -1, ImageSize Size = default, float[]? Channels = null, bool Shared = false,
    bool View = false, bool Depth = false, ImageKind Kind = ImageKind.Texture2D, int DepthOrLayers = 1, int Mips = 1, bool Stencil = false,
    string? Bundle = null)
{
    /// <summary>The frame's, not an item's: <c>[Shared]</c> or <c>[View]</c>, sized against the screen, read at <c>i.pixel</c>.</summary>
    public bool Screen => Shared || View;

    /// <summary>What a texel holds before the first node touches it, channel by channel.</summary>
    public Vector4 ClearTexel => Channels is { } c ? new(c[0], c[1], c[2], c[3]) : new(Clear);

    /// <summary>Actual mip level count for a texture of dimensions <paramref name="width"/> × <paramref name="height"/> (× <paramref name="depth"/>).</summary>
    public static uint MipCount(int mips, uint width, uint height, uint depth = 1)
    {
        if (mips == 1)
            return 1u;
        uint full = (uint)(BitOperations.Log2(Math.Max(1u, Math.Max(Math.Max(width, height), depth))) + 1);
        return mips <= 0 ? full : Math.Min((uint)mips, full);
    }

    /// <summary>Slang expression giving this image's logical dimensions (<c>img.size</c>).</summary>
    public string SizeExpression()
    {
        if (Kind == ImageKind.Texture3D)
            return $"float3({Size.Width}, {Size.Height}, {DepthOrLayers})";
        if (Size.Fixed)
            return $"float2({Size.Width}, {Size.Height})";
        string basis = Screen ? "frame.screen" : "boxSize";
        return Size.Box ? basis : $"max(ceil({basis} * {Size.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}), float2(1.0))";
    }
}

/// <summary>
/// An image's size: an image is the item's box, <c>[Scale(s)]</c> the box times s (rounded up),
/// <c>[Size(w, h)]</c> fixed. Only a fixed image can be the material's, written by a <c>[Pass]</c>.
/// </summary>
/// <param name="Scale">Texels per pixel of the box; 0 means the default, 1.</param>
public readonly record struct ImageSize(float Scale = 0, int Width = 0, int Height = 0)
{
    public bool Fixed => Width > 0;

    /// <summary>Whether it is the box's own size, texel for pixel.</summary>
    public bool Box => !Fixed && (Scale == 0 || Scale == 1);

    /// <summary>The texels it covers for a box this big: fixed, or the box scaled and rounded up.</summary>
    public (uint Width, uint Height) For(int width, int height) => Fixed
        ? ((uint)Width, (uint)Height)
        : Box ? ((uint)width, (uint)height) : (Scaled(width), Scaled(height));

    private uint Scaled(int size) => (uint)Math.Max(1, Math.Ceiling(size * Scale));
}

/// <summary>How long an image's texels last.</summary>
public enum ImageLife
{
    /// <summary>The frame: taken from a pool, cleared, given back when the frame is done.</summary>
    Frame,

    /// <summary><c>[Kept]</c>: the item's own from frame to frame, cleared only when made (and when its box's size changes).</summary>
    Kept,

    /// <summary>
    /// <c>[Cached]</c>: held like a kept image, but filled only when it goes stale: when it is made (a new compile, a new
    /// size, a new item) or the material's values or host buffers change. A node that touches only cached images and
    /// writes no buffer is skipped in between (<see cref="GraphNode.Fills"/>), so drawing a cached image costs a read.
    /// </summary>
    Cached,

    /// <summary>
    /// <c>[History(source)] Image&lt;T&gt; name;</c>: what the source held at the end of last frame, cleared like the source
    /// on the first. The runner swaps the two each frame, so nothing is copied.
    /// </summary>
    History,
}
