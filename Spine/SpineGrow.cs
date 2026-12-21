using System;
using MoonWorks.Graphics;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// Shared dynamic-buffer growth helpers for Spine storage buffers (Docs/xslang/spine.md §10.6):
/// doubles capacity (at least what the GPU asked for, bounded by 32-bit buffer size), falls back to the exact
/// requested size if doubling does not fit, and defers old buffers to <see cref="SpineRetire"/>.
/// </summary>
internal static class SpineGrow
{
    public const BufferUsageFlags StorageUsage =
        BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead;

    /// <summary>Next size: double <paramref name="current"/>, at least <paramref name="needed"/>, clamped to <paramref name="max"/>.</summary>
    public static long NextSize(long current, long needed, long max, string what)
    {
        if (needed > max)
            throw SpineWorldFullException.TooLarge(what, needed);
        long doubled = current <= long.MaxValue / 2 ? current * 2 : long.MaxValue;
        return Math.Min(Math.Max(doubled, needed), max);
    }

    /// <summary>A size, up to <paramref name="most"/>, that leaves a quarter free over <paramref name="used"/>: the current one while it does.</summary>
    public static int Ahead(int now, uint used, int most) =>
        now >= most || used <= now / 4 * 3 ? now : (int)Math.Min(NextPowerOfTwo((used * 4L + 2) / 3), most);

    /// <summary>Rounds <paramref name="value"/> up to a power of two (minimum 1).</summary>
    public static long NextPowerOfTwo(long value)
    {
        long p = 1;
        while (p < value && p <= long.MaxValue / 2)
            p <<= 1;
        return p;
    }

    /// <summary>Allocates a buffer for <paramref name="targetBytes"/>, retrying once with exact <paramref name="neededBytes"/> if out of memory.</summary>
    public static (Buffer Buffer, long Bytes) Allocate(GraphicsDevice device, string name, string what, long targetBytes, long currentBytes, long neededBytes,
        BufferUsageFlags usage = StorageUsage)
    {
        try
        {
            return (SpineAlloc.Buffer(device, name, $"{what} (growing from {currentBytes} to {targetBytes} bytes, {neededBytes} needed)", checked((uint)targetBytes), usage), targetBytes);
        }
        catch (SpineWorldFullException) when (targetBytes > neededBytes)
        {
            return (SpineAlloc.Buffer(device, name, $"{what} (growing from {currentBytes} to {neededBytes} bytes)", checked((uint)neededBytes), usage), neededBytes);
        }
    }
}
