using System;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The deliberate device-loss reproduction (Docs/xslang/spine.md §12.5): a wild write through a <c>pool Buffer</c>'s
/// <c>.slot()</c> pointer loses the GPU device. Explicit: it takes the shared test device down, so it runs only when
/// asked for on its own (<c>dotnet test Slang/Tests --filter FullyQualifiedName~SpineDeviceLossTests</c>).
/// </summary>
[TestFixture, Explicit, NonParallelizable]
public sealed class SpineDeviceLossTests
{
    private const string WildWrite = """
        pool Buffer boom[1] { type: uint, rows: 16 };
        void Frame() { Lose(); }
        void Lose() {
            uint* p = boom.slot(0u);
            p[0xfffffff0u] = 1u;
        }
        """;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void WildPointerWriteLosesTheDevice()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("lose.xs", WildWrite)]);
        Exception? lost = GpuSpine.Require().Run(plan, device => Run(device, plan));
        Assert.That(lost, Is.InstanceOf<InvalidOperationException>());
        Assert.That(lost!.Message, Does.Contain("DEVICE_LOST").IgnoreCase);
    }

    private static Exception? Run(GraphicsDevice device, SpinePlan plan)
    {
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        using Texture target = Texture.Create2D(device, "spine:loss-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
            TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
        long run = 0;
        try
        {
            for (int frame = 0; frame < 8; frame++)
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)frame, frame * 0.016f, 0.016f, 0f));
                Fence fence = device.SubmitAndAcquireFence(commands);
                device.WaitForFence(fence);
                run++;
            }
        }
        catch (Exception error)
        {
            return error;
        }
        return null;
    }
}
