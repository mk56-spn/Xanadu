using System;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Spine;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A world hands back a system-local list as it does a <c>pool Buffer</c> (<c>IGpuBridge.RequestBuffer</c>, by the list's
/// generated name): the bytes after the frame it was asked before, once that frame is done. DATA reads both so.
/// </summary>
[TestFixture]
public sealed class SpineRequestBufferGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        pool Buffer marks[1] { type: int, rows: 3 };

        singleton Seen { uint rows[3]; }

        void Frame() { Tally(); }
        void Tally()
        {
            Seen.rows[0] += 1;
            Seen.rows[2] = 0xA5A5A5A5;
            marks[1] = -int(Seen.rows[0]);
        }
        """;

    [Test]
    public void ASingletonAndAPoolRequestedComeBackAsTheFrameLeftThem()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("request.xs", Source)]);
        string seenIn = FrameCompiler.SingletonBuffer("Seen");
        GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Texture.Create2D(device, "spine:request-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            byte[]? seen = null, marks = null;
            for (long run = 0; run < 3; run++)
            {
                if (run == 2)
                {
                    world.Bridge.RequestBuffer(seenIn);
                    world.Bridge.RequestBuffer("marks");
                }
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run);
                seen ??= world.Bridge.TakeBuffer(seenIn);
                marks ??= world.Bridge.TakeBuffer("marks");
            }
            Assert.That(seen, Is.Not.Null, "the singleton came back");
            Assert.That(MemoryMarshal.Cast<byte, uint>(seen).ToArray()[..3], Is.EqualTo(new[] { 3u, 0u, 0xA5A5A5A5u }));
            Assert.That(MemoryMarshal.Cast<byte, int>(marks).ToArray()[..3], Is.EqualTo(new[] { 0, -3, 0 }));
            Assert.That(world.Bridge.TakeBuffer(seenIn), Is.Null, "handed over once");
            return 0;
        });
    }
}
