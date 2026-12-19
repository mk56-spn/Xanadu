using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>Runs a frame-list program on the GPU and hands back its <c>singleton Probe</c>, a word a field.</summary>
internal static class FrameProbe
{
    private static readonly string Probe = FrameCompiler.SingletonBuffer("Probe");

    /// <summary>The probe after <paramref name="frames"/> frames, the plan loaded again keeping the world after <paramref name="reloadAfter"/>.</summary>
    public static uint[] Run(SpinePlan plan, int frames, int reloadAfter = -1)
    {
        uint[] probe = [];
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Texture.Create2D(device, "spine:frames-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            byte[]? bytes = null;
            for (long run = 0; run < frames; run++)
            {
                if (run == reloadAfter)
                    world.Load(plan, keep: true);
                if (run == frames - 1)
                    world.Bridge.RequestBuffer(Probe);
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run);
                bytes ??= world.Bridge.TakeBuffer(Probe);
            }
            Assert.That(bytes, Is.Not.Null, "the probe came back");
            probe = MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
            return 0;
        });
        return probe;
    }
}
