using System;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The world's heap pool grows on the GPU when it runs full (Docs/xslang/spine.md §10.6): a small declared pool fills,
/// the GPU raises the pool word, the CPU copies the world into a bigger buffer between frames and the world goes on
/// with its entities intact; a pool or texture the device cannot allocate stops the world loudly with
/// <see cref="SpineWorldFullException"/> naming what failed and how big, never a null reference.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineGrowTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string GrowSource = """
        world { pool: 40960 }
        component Alpha { float4 v; }
        component Beta { float4 v; }
        outbox uint4 seen[4];
        system setup once {
            list uint made[2];
            if (frameIndex != 0u) return;
            let e = spawn;
            add Alpha(v: float4(1.0, 0.0, 0.0, 0.0)) to e;
            made[0] = e.id + 1u;
        }
        system bump after setup each entity e (inout Alpha a) {
            a.v.x += 1.0;
        }
        system fill after bump each i < 16 {
            list uint ids[16];
            if (frameIndex < 1u || frameIndex > 63u) return;
            let e = spawn;
            add Alpha(v: float4(10.0, 0.0, 0.0, 0.0)) to e;
            add Beta(v: float4(0.0, 0.0, 0.0, 0.0)) to e;
            Entity root = entityOf(setup.made[0] - 1u);
            add child e to root;
            ids[i] = e.id + 1u;
        }
        system check after fill each i < 1 {
            if (setup.made[0] == 0u) return;
            Entity m = entityOf(setup.made[0] - 1u);
            uint ok = 0u;
            for (uint k = 0u; k < 16u; k++) {
                if (fill.ids[k] == 0u) continue;
                Entity f = entityOf(fill.ids[k] - 1u);
                if (has<Alpha>(f) && has<Beta>(f) && parentOf(f).id == m.id) ok++;
            }
            seen[0] = uint4(m.id, has<Alpha>(m) ? 1u : 0u, uint(get<Alpha>(m).v.x), ok);
            seen[1] = uint4(childCount(m), 0u, 0u, 0u);
        }
        """;

    [Test]
    public void APoolThatRunsFullGrowsAndTheWorldKeepsRunning()
    {
        const int Frames = 72;
        SpinePlan plan = SpineBackend.Compile([("grow.xs", GrowSource)]);
        (Row[] rows, SpineWorldGauges? gauges) = GpuSpine.Require().Run(device =>
        {
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            using Texture target = Texture.Create2D(device, "spine:grow-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            var id = new OutboxId<Row>("seen");
            world.Bridge.ReadOutbox(id);
            long run = 0;
            for (int frame = 0; frame < Frames; frame++)
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)frame, frame * 0.016f, 0.016f, 0f));
                Fence fence = device.SubmitAndAcquireFence(commands);
                device.WaitForFence(fence);
                run++;
            }
            world.Listen(run - 1);
            return (world.Bridge.ReadOutbox(id).ToArray(), world.Gauges);
        });
        Assert.That(rows, Is.Not.Empty);
        Row last = rows[0];
        Assert.That(last.Y, Is.EqualTo(1u), "the marker entity is still alive after the pool grew");
        Assert.That(last.Z, Is.EqualTo((uint)(Frames + 1)), "its component was updated every frame (intact through growth)");
        Assert.That(last.W, Is.EqualTo(16u), "the entities spawned after growth all exist with both components, children of the marker");
        Assert.That(rows[1].X, Is.GreaterThanOrEqualTo(16u), "the tree survived the growth: the marker's children are still linked");
        long poolCap = gauges!.Caps.Single(cap => cap.Name == "pool").Cap;
        Assert.That(poolCap, Is.GreaterThan(plan.World.PoolBytes), "the pool grew past what the stack declared");
    }

    [Test]
    public void AWorldBufferTooLargeForTheDeviceStopsLoudlyAndLeavesTheWorldUsable()
    {
        SpinePlan tooBig = SpineBackend.Compile([("toobig.xs", """
            world { pool: 4294967296 }
            component Box { float x; }
            system s once { let e = spawn; add Box(x: 1.0) to e; }
            """)]);
        SpinePlan good = SpineBackend.Compile([("good.xs", """
            component Box { float x; }
            system s once { let e = spawn; add Box(x: 1.0) to e; }
            """)]);
        Exception? fault = GpuSpine.Require().Run(device =>
        {
            using ISpineWorld world = SpineWorlds.Create(device);
            Exception? caught = null;
            try { world.Load(tooBig); }
            catch (Exception error) { caught = error; }
            // The failed load left no world behind; the same world loads a plan that fits and runs it.
            Assert.That(world.Active, Is.False);
            world.Load(good);
            using Texture target = Texture.Create2D(device, "spine:toobig-target", 32, 32, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            CommandBuffer commands = device.AcquireCommandBuffer();
            world.RunFrame(commands, target, 0, -1, new SpineClock(0, 0f, 0.016f, 0f));
            Fence fence = device.SubmitAndAcquireFence(commands);
            device.WaitForFence(fence);
            Assert.That(world.Active, Is.True);
            return caught;
        });
        Assert.That(fault, Is.InstanceOf<SpineWorldFullException>());
        Assert.That(fault!.Message, Does.Contain("SPINE WORLD FULL").And.Contain("world buffer"));
    }

    private const string LimitVariable = "XANADU_SPINE_ALLOC_LIMIT";

    [Test]
    public void AnAllocationOverTheDeviceLimitLoadsNoWorldAndNamesWhatAndHowBig()
    {
        SpinePlan plan = SpineBackend.Compile([("load.xs", """
            component Box { float x; }
            system s once { let e = spawn; add Box(x: 1.0) to e; }
            """)]);
        string? before = Environment.GetEnvironmentVariable(LimitVariable);
        Environment.SetEnvironmentVariable(LimitVariable, (32L * 1024 * 1024).ToString());
        try
        {
            Exception? fault = GpuSpine.Require().Run(device =>
            {
                using ISpineWorld world = SpineWorlds.Create(device);
                try { world.Load(plan); }
                catch (Exception error) { return error; }
                return null;
            });
            Assert.That(fault, Is.InstanceOf<SpineWorldFullException>());
            Assert.That(fault!.Message, Does.Contain("SPINE WORLD FULL").And.Contain("world buffer").And.Contain("bytes"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(LimitVariable, before);
        }
    }

    [Test]
    public void AGrowthTheDeviceRefusesStopsLoudlyNamingTheWorldBuffer()
    {
        SpinePlan plan = SpineBackend.Compile([("growfail.xs", GrowSource)]);
        string? before = Environment.GetEnvironmentVariable(LimitVariable);
        // The world as declared fits exactly; doubling it past its pool cannot.
        Environment.SetEnvironmentVariable(LimitVariable, plan.World.Bytes.ToString());
        try
        {
            Exception? fault = GpuSpine.Require().Run(device =>
            {
                using ISpineWorld world = SpineWorlds.Create(device);
                world.Load(plan);
                using Texture target = Texture.Create2D(device, "spine:growfail-target", 32, 32, TextureFormat.R8G8B8A8Unorm,
                    TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
                long run = 0;
                try
                {
                    for (int frame = 0; frame < 12; frame++)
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
            });
            Assert.That(fault, Is.InstanceOf<SpineWorldFullException>());
            Assert.That(fault!.Message, Does.Contain("SPINE WORLD FULL").And.Contain("world buffer").And.Contain("growing the heap pool"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(LimitVariable, before);
        }
    }
}
