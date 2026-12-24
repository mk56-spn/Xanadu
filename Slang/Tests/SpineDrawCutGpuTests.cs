using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A <c>DrawRect</c>'s <c>cut</c> takes away what is outside it and leaves the rest as it was: the look still sees the
/// whole rect. One without a <c>cut</c> draws whole.
/// </summary>
[TestFixture]
public sealed class SpineDrawCutGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Three 4×1 images, each texel its place along the whole rect + 1 (so 0 is undrawn): whole, its middle, nothing.
    private const string Source = """
        pool Surface strip[3] { format: r32f, size: (4, 1), life: one_frame };
        tag Ramp;

        void Start() { Setup(); }
        void Setup()
        {
            cmd.Spawn(Ramp, Target(strip.slot(0)), DrawRect(float4(0.0, 0.0, 4.0, 1.0)));
            cmd.Spawn(Ramp, Target(strip.slot(1)), DrawRect(rect: float4(0.0, 0.0, 4.0, 1.0), cut: float4(1.0, 0.0, 3.0, 1.0)));
            cmd.Spawn(Ramp, Target(strip.slot(2)), DrawRect(rect: float4(0.0, 0.0, 4.0, 1.0), cut: float4(5.0, 0.0, 9.0, 1.0)));
        }
        void Frame() { }

        colour RampLook(Ramp, Pixel px) { return float4(1.0 + floor(px.uv.x * px.rectSize.x), 0.0, 0.0, 1.0); }
        """;

    [Test]
    public void ACutRectKeepsItsPlaceUnderTheLook()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("cut.xs", Source)]);
        GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Texture.Create2D(device, "spine:cut-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            long run = 0;
            void Frame()
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
            }
            Frame();
            Frame();
            float[][] wanted = [[1, 2, 3, 4], [0, 2, 3, 0], [0, 0, 0, 0]];
            for (int i = 0; i < wanted.Length; i++)
            {
                world.Bridge.RequestSurface("strip", i);
                Frame();
                SurfaceImage strip = world.Bridge.TakeSurface("strip")!;
                Assert.That(MemoryMarshal.Cast<byte, float>(strip.Texels).ToArray(), Is.EqualTo(wanted[i]), $"strip {i}");
            }
            return 0;
        });
    }
}
