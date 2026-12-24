using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>Runs a frame-list program on the GPU and hands back its <c>singleton Probe</c>, a word a field.</summary>
internal sealed class FrameProbe : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly Texture _target;
    private long _run;

    private FrameProbe(GraphicsDevice device, SpinePlan plan, uint size = 16)
    {
        _device = device;
        _target = Texture.Create2D(device, "spine:frames-test-target", size, size, TextureFormat.R8G8B8A8Unorm,
            TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
        World = SpineWorlds.Create(device);
        World.Load(plan);
    }

    public ISpineWorld World { get; }

    /// <summary>Runs <paramref name="frames"/> frames; the probe as the last one leaves it.</summary>
    public uint[] Run(int frames = 1) => Run([.. Enumerable.Range(0, frames).Select(f => (_run + f) / 240.0)], 1 / 240.0);

    /// <summary>Runs a frame that ends at each of <paramref name="ends"/> (seconds), the first <paramref name="first"/> long; the probe as the last one leaves it.</summary>
    public uint[] Run(IReadOnlyList<double> ends, double? first = null)
    {
        string probe = FrameCompiler.SingletonBuffer("Probe");
        for (int f = 0; f < ends.Count; f++)
        {
            if (f == ends.Count - 1)
                World.Bridge.RequestBuffer(probe);
            double length = f > 0 ? ends[f] - ends[f - 1] : first ?? ends[0];
            Frame(ends[f], length);
        }
        byte[]? bytes = World.Bridge.TakeBuffer(probe);
        Assert.That(bytes, Is.Not.Null, "the probe came back");
        return MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
    }

    /// <summary>Runs one frame, hearing of the GPU's work only <paramref name="late"/> frames after it was done.</summary>
    public void Frame(double end, double length, int late = 0)
    {
        CommandBuffer commands = _device.AcquireCommandBuffer();
        World.RunFrame(commands, _target, _run, _run - 1 - late, new SpineClock((uint)_run, (float)end, (float)length, 0f));
        Fence fence = _device.SubmitAndAcquireFence(commands);
        _device.WaitForFence(fence);
        _device.ReleaseFence(fence);
        World.Listen(_run++ - late);
    }

    /// <summary>The world as it is after <paramref name="frame"/> frames of 1/60 s; one more is played on the way.</summary>
    public SpineBackup Backup(int slot, int frame)
    {
        // A world still held gets its room in frames that take no time.
        for (int tries = 0; !World.Settled && tries < 50; tries++)
            Frame(frame / 60.0, 0);
        World.Snapshot(slot, spill: true);
        Frame((frame + 1) / 60.0, 1 / 60.0);
        for (int tries = 0; World.SnapshotInfo(slot) is not { InRam: true }; tries++)
        {
            Assert.That(tries, Is.LessThan(2000), "the snapshot reached RAM");
            System.Threading.Thread.Sleep(1);
            Listen();
        }
        Assert.That(World.ExportSnapshot(slot, out SpineBackup? backup));
        return backup!;
    }

    /// <summary>Hears of all the GPU has done.</summary>
    public void Listen() => World.Listen(_run - 1);

    /// <summary>Plays with a world of <paramref name="plan"/> on the GPU, which <paramref name="play"/> may load <paramref name="later"/> into.</summary>
    public static void Play(SpinePlan plan, Action<FrameProbe> play, params SpinePlan[] later) => GpuSpine.Require().Run([plan, .. later], device =>
    {
        using var probe = new FrameProbe(device, plan);
        play(probe);
        return 0;
    });

    /// <summary>The same with a target <paramref name="size"/> pixels wide and high, for what is laid out on it.</summary>
    public static void Play(SpinePlan plan, uint size, Action<FrameProbe> play) => GpuSpine.Require().Run([plan], device =>
    {
        using var probe = new FrameProbe(device, plan, size);
        play(probe);
        return 0;
    });

    /// <summary>The probe after <paramref name="frames"/> frames, the plan loaded again keeping the world after <paramref name="reloadAfter"/>.</summary>
    public static uint[] Run(SpinePlan plan, int frames, int reloadAfter = 0)
    {
        uint[] seen = [];
        Play(plan, world =>
        {
            if (reloadAfter > 0)
            {
                world.Run(reloadAfter);
                world.World.Load(plan, keep: true);
            }
            seen = world.Run(frames - reloadAfter);
        });
        return seen;
    }

    public void Dispose()
    {
        World.Dispose();
        _target.Dispose();
    }
}
