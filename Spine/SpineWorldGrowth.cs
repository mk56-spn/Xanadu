using System;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// Grows a world's heap pool past the plan's declared bytes (Docs/xslang/spine.md §10.6): the GPU's allocator raises
/// the pool error word with the bytes a playback needed and keeps that playback's commands and scratch pending; between
/// frames the CPU allocates a bigger world buffer (double, at least what that playback needed, bounded by what the device
/// will allocate), copies the old world into it whole (<see cref="SpineCarry.CopyWorldWhole"/>: the heap pool is the last
/// region, so every offset stays put and the BDA tables are refreshed), stages the new capacity and clears the error
/// word, and the runner replays the pending playback's late phases. A device that will not allocate the bigger buffer
/// stops the world loudly (<see cref="SpineWorldFullException"/>). The GPU reports; the CPU only sizes and copies.
/// </summary>
internal sealed class SpineWorldGrowth(GraphicsDevice device, SpinePlan plan, SpinePools pools)
{
    private const BufferUsageFlags Usage = BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead;
    private long _needed, _target;

    /// <summary>The GPU reported the pool full asking for <paramref name="requested"/> bytes with <paramref name="current"/> capacity.</summary>
    public void Schedule(uint requested, long current)
    {
        long doubled = current <= long.MaxValue / 2 ? current * 2 : long.MaxValue;
        _needed = Math.Max(_needed, requested);
        _target = Math.Max(_target, Math.Max(doubled, requested));
    }

    /// <summary>The next world buffer must hold at least <paramref name="poolBytes"/> (a snapshot put back into a smaller world).</summary>
    public void EnsureAtLeast(long poolBytes)
    {
        _needed = Math.Max(_needed, poolBytes);
        _target = Math.Max(_target, poolBytes);
    }

    /// <summary>A grow was asked for and is done on the next <see cref="Grow"/>.</summary>
    public bool Pending => _target > pools.PoolBytes;

    /// <summary>Allocates the bigger world buffer, records its copy from the old one and swaps it in before this frame's work.</summary>
    public void Grow(CommandBuffer cmd)
    {
        long current = pools.PoolBytes;
        if (_target <= current)
        {
            (_needed, _target) = (0, 0);
            return;
        }
        long needed = Math.Max(current + 1, _needed);
        long baseBytes = plan.World.Bytes - plan.World.PoolBytes;
        long maxPool = uint.MaxValue - baseBytes;
        if (needed > maxPool)
            throw SpineWorldFullException.TooLarge("the world buffer", baseBytes + needed);
        long target = Math.Min(Math.Max(_target, needed), maxPool);
        (_needed, _target) = (0, 0);

        Buffer next;
        try
        {
            next = Allocate(target, current, needed);
        }
        catch (SpineWorldFullException) when (target > needed)
        {
            // The doubled buffer didn't fit: try just what the failed frame needed before giving up loudly.
            target = needed;
            next = Allocate(target, current, needed);
        }
        pools.ReplaceWorld(cmd, next, target);
        DeviceLayer.Barrier(cmd);
    }

    private Buffer Allocate(long target, long current, long needed) =>
        SpineAlloc.Buffer(device, "spine:world",
            $"the world buffer (growing the heap pool from {current} to {target} bytes, {needed} needed)",
            SpineAlloc.WorldBufferBytes(plan.World, target), Usage);
}
