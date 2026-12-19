using System;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A world hands back an image of a <c>pool Surface</c> (<c>IGpuBridge.RequestSurface</c>) as the frame it was asked before
/// left it, in the pool's own texels, once that frame is done; a big one smaller. DATA shows a watched pool so.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineRequestSurfaceGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Two small float images, the second brighter; one that keeps its last frame and draws the frame's number; a big one.
    private const string Source = """
        pool Surface pair[2] { format: rgba32f, size: (4, 2), life: one_frame };
        pool Surface trail[1] { format: r32f, size: (2, 2), life: multi_frame, history: true };
        pool Surface big[1] { format: rgba8, size: (2560, 720), life: one_frame };
        component Shade { float add; }
        tag Count;
        tag Flat;

        system setup once {
            list uint state[1];
            if (state[0] != 0u) return;
            for (uint i = 0u; i < 2u; i++) {
                let e = spawn;
                add Shade(add: float(i) * 10.0) to e;
                add DrawRect(rect: float4(0.0, 0.0, 4.0, 2.0)) to e;
                add Target(pair.slot(i)) to e;
            }
            let t = spawn;
            add Count to t;
            add DrawRect(rect: float4(0.0, 0.0, 2.0, 2.0)) to t;
            add Target(trail.claim()) to t;
            let b = spawn;
            add Flat to b;
            add DrawRect(rect: float4(0.0, 0.0, 2560.0, 720.0)) to b;
            add Target(big.claim()) to b;
            state[0] = 1u;
        }

        system paint_pair each fragment px of entity e (in DrawRect d, in Shade s) {
            merge float4(floor(px.screenUv * float2(4.0, 2.0)) + s.add, 0.5, 1.0) into e.target;
        }
        system paint_trail each fragment px of entity e (in DrawRect d) with Count {
            merge float4(float(frameIndex), 0.0, 0.0, 1.0) into e.target;
        }
        system paint_big each fragment px of entity e (in DrawRect d) with Flat {
            merge float4(1.0, 0.0, 1.0, 1.0) into e.target;
        }
        """;

    [Test]
    public void AnImageRequestedComesBackAsTheFrameLeftIt()
    {
        SpinePlan plan = SpineBackend.Compile([("surface.xs", Source)]);
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Texture.Create2D(device, "spine:surface-request-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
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
            // Over two frames, so the history pool is asked once for each of its halves.
            for (int i = 0; i < 2; i++)
            {
                world.Bridge.RequestSurface("pair", i);
                world.Bridge.RequestSurface("trail", 0);
                world.Bridge.RequestSurface("big", 0);
                world.Bridge.RequestSurface("pair", 9);
                float frame = run;
                Frame();

                SurfaceImage pair = world.Bridge.TakeSurface("pair")!;
                Assert.That((pair.Index, pair.Width, pair.Height, pair.Format), Is.EqualTo((i, 4, 2, SurfaceTexels.Rgba32F)));
                float[] texels = MemoryMarshal.Cast<byte, float>(pair.Texels).ToArray();
                Assert.That(texels[..4], Is.EqualTo(new[] { i * 10f, i * 10f, 0.5f, 1f }), "the first texel");
                Assert.That(texels[^4..], Is.EqualTo(new[] { 3 + i * 10f, 1 + i * 10f, 0.5f, 1f }), "the last texel");
                Assert.That(world.Bridge.TakeSurface("pair"), Is.Null, "handed over once");

                SurfaceImage trail = world.Bridge.TakeSurface("trail")!;
                Assert.That(MemoryMarshal.Cast<byte, float>(trail.Texels).ToArray(), Is.EqualTo(new[] { frame, frame, frame, frame }),
                    "a history pool's image is the one this frame drew");

                SurfaceImage big = world.Bridge.TakeSurface("big")!;
                Assert.That((big.Width, big.Height, big.FullWidth, big.FullHeight), Is.EqualTo((1280, 360, 2560, 720)));
                Assert.That(big.Texels, Has.Length.EqualTo(1280 * 360 * 4));
                Assert.That(big.Texels[^4..], Is.EqualTo(new byte[] { 255, 0, 255, 255 }));
            }
            return 0;
        });
    }
}
