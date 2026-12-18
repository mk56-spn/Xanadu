using System;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// Every buffer, transfer buffer and texture the Spine makes goes through here: MoonWorks hands back null when the
/// device is out of memory (SDL_GPUBuffer etc. fail), and a null later crashes on a null reference. Instead it raises
/// <see cref="SpineWorldFullException"/> naming what failed and how big, as a full cap does (Docs/xslang/spine.md §10.6).
/// </summary>
internal static class SpineAlloc
{
    /// <summary>Test/limit hook: an allocation larger than this many bytes fails as out-of-memory (unset: no limit).</summary>
    private const string LimitVariable = "XANADU_SPINE_ALLOC_LIMIT";

    private static void Check(long bytes, string what)
    {
        if (long.TryParse(Environment.GetEnvironmentVariable(LimitVariable), out long limit) && limit > 0 && bytes > limit)
            throw SpineWorldFullException.Allocation(what, bytes);
    }

    public static Buffer Buffer(GraphicsDevice device, string name, string what, uint bytes, BufferUsageFlags usage)
    {
        Check(bytes, what);
        return MoonWorks.Graphics.Buffer.Create<byte>(device, name, usage, bytes)
            ?? throw SpineWorldFullException.Allocation(what, bytes);
    }

    public static TransferBuffer Transfer(GraphicsDevice device, string name, string what, TransferBufferUsage usage, uint bytes)
    {
        Check(bytes, what);
        return TransferBuffer.Create<byte>(device, name, usage, bytes)
            ?? throw SpineWorldFullException.Allocation(what, bytes);
    }

    public static Texture Texture2D(GraphicsDevice device, string name, string what, uint width, uint height, TextureFormat format,
        TextureUsageFlags usage, uint levels = 1, SampleCount samples = SampleCount.One) =>
        Texture.Create2D(device, name, width, height, format, usage, levels, samples)
        ?? throw SpineWorldFullException.Allocation(what, $"{width}x{height} {format}, {levels} level{(levels == 1 ? "" : "s")}");

    public static Texture Texture2DArray(GraphicsDevice device, string name, string what, uint width, uint height, uint layers,
        TextureFormat format, TextureUsageFlags usage, uint levels = 1) =>
        Texture.Create2DArray(device, name, width, height, layers, format, usage, levels)
        ?? throw SpineWorldFullException.Allocation(what, $"{width}x{height}x{layers} {format}, {levels} level{(levels == 1 ? "" : "s")}");

    /// <summary>The world buffer's bytes for a heap pool of <paramref name="poolBytes"/>; a device buffer is 32-bit.</summary>
    public static uint WorldBufferBytes(SpineWorldLayout layout, long poolBytes)
    {
        long bytes = layout.Bytes - layout.PoolBytes + poolBytes;
        if (bytes > uint.MaxValue || bytes < 0)
            throw SpineWorldFullException.TooLarge("the world buffer", bytes);
        return (uint)bytes;
    }
}
