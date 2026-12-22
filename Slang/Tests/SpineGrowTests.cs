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
[TestFixture]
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
            list uint ran[1];
            ran[0] += 1u;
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
            seen[1] = uint4(childCount(m), setup.ran[0], 0u, 0u);
        }
        """;

    [Test]
    public void APoolThatRunsFullGrowsAndTheWorldKeepsRunning()
    {
        const int Frames = 72;
        SpinePlan plan = SpineBackend.Compile([("grow.xs", GrowSource)]);
        (Row[] rows, SpineWorldGauges? gauges) = GpuSpine.Require().Run(plan, device =>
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
        // A frame cut short by the full pool is finished by the next call instead of a new frame starting.
        Assert.That(rows[1].Y, Is.InRange((uint)(Frames - 4), (uint)Frames), "nearly every call ran a frame");
        Assert.That(last.Z, Is.EqualTo(rows[1].Y + 1u), "its component was updated every frame the world ran (intact through growth)");
        Assert.That(last.W, Is.EqualTo(16u), "the entities spawned after growth all exist with both components, children of the marker");
        Assert.That(rows[1].X, Is.GreaterThanOrEqualTo(16u), "the tree survived the growth: the marker's children are still linked");
        long poolCap = gauges!.Caps.Single(cap => cap.Name == "pool").Cap;
        Assert.That(poolCap, Is.GreaterThan(plan.World.PoolBytes), "the pool grew past what the stack declared");
    }

    private const string ReplaySource = """
        world { pool: 8192 }
        component Alpha { float4 v; }
        tag Marked;
        tag Victim;
        relation Buff[16] by kind { uint kind; float left; }
        outbox uint4 seen[6];
        system setup once {
            list uint root[1];
            list uint victim[1];
            if (frameIndex != 0u) return;
            let r = spawn;
            add Victim to r;
            root[0] = r.id + 1u;
            let v = spawn;
            add Victim to v;
            victim[0] = v.id + 1u;
        }
        system fill after setup each i < 4 {
            list uint ids[4];
            if (frameIndex != 1u) return;
            let e = spawn;
            add Alpha(v: float4(10.0 + float(i), 0.0, 0.0, 0.0)) to e;
            add Marked to e;
            ids[i] = e.id + 1u;
            Entity root = entityOf(setup.root[0] - 1u);
            add child e to root;
            if (i == 0u) add Buff(kind: 3u, left: 2.5) to e;
            if (i == 3u) { Entity v = entityOf(setup.victim[0] - 1u); despawn v; }
        }
        system on_added each event a of Added<Alpha> {
            list uint tally[1];
            InterlockedAdd(tally[0], 1u);
        }
        system on_tag_added each event t of TagAdded<Marked> {
            list uint tally[1];
            InterlockedAdd(tally[0], 1u);
        }
        system on_rel_added each event r of RelationAdded<Buff> {
            list uint tally[1];
            InterlockedAdd(tally[0], 1u);
            seen[0] = uint4(r.entity.id, r.key, uint(r.value.left * 10.0), 0u);
        }
        system check after fill, on_added, on_tag_added, on_rel_added each i < 1 {
            if (frameIndex < 2u) return;
            uint alive = 0u, tags = 0u, vals = 0u, linked = 0u;
            uint rootId = setup.root[0] - 1u;
            for (uint k = 0u; k < 4u; k++) {
                Entity e = entityOf(fill.ids[k] - 1u);
                if (has<Alpha>(e)) { alive++; vals += uint(get<Alpha>(e).v.x); }
                if (has<Marked>(e)) tags++;
                if (parentOf(e).id == rootId) linked++;
            }
            Entity v = entityOf(setup.victim[0] - 1u);
            Entity first = entityOf(fill.ids[0] - 1u);
            seen[1] = uint4(alive, tags, vals, has<Victim>(v) ? 1u : 0u);
            seen[2] = uint4(on_added.tally[0], on_tag_added.tally[0], on_rel_added.tally[0], has<Buff>(first, 3u) ? 1u : 0u);
            seen[3] = uint4(entityCount - rootId, 0u, 0u, 0u);
            seen[4] = uint4(linked, childCount(entityOf(rootId)), 0u, 0u);
        }
        """;

    [Test]
    public void APlaybackThatOverflowsThePoolIsReplayedWithoutLosingItsCommandsOrDoublingEvents()
    {
        const int Frames = 12;
        SpinePlan plan = SpineBackend.Compile([("replay.xs", ReplaySource)]);
        (Row[] rows, SpineWorldGauges? gauges) = RunFrames(plan, Frames);
        Assert.That(rows[1], Is.EqualTo(new Row(4u, 4u, 46u, 0u)), "all four spawned entities exist with Alpha and Marked; the despawned victim is gone");
        Assert.That(rows[2], Is.EqualTo(new Row(4u, 4u, 1u, 1u)), "Added, TagAdded and RelationAdded each fired once per change, and the relation is there");
        Assert.That(rows[0].Y, Is.EqualTo(3u));
        Assert.That(rows[0].Z, Is.EqualTo(25u));
        Assert.That(rows[3].X, Is.EqualTo(6u), "the frame's systems did not run again: six entities exist in all");
        Assert.That(rows[4], Is.EqualTo(new Row(4u, 4u, 0u, 0u)), "the tree kept the four children under the root");
        long poolCap = gauges!.Caps.Single(cap => cap.Name == "pool").Cap;
        Assert.That(poolCap, Is.GreaterThan(plan.World.PoolBytes), "the pool grew past what the stack declared");
    }

    private const string FinishSource = """
        world { pool: 8192 }
        component Alpha { float4 v; }
        tag Marked;
        event Tick { uint frame; }
        outbox uint4 seen[1];
        system early once {
            list uint mask[1];
            mask[0] |= 1u << frameIndex;
            emit Tick(frame: frameIndex);
        }
        system fill after early each i < 4 {
            if (frameIndex != 1u) return;
            let e = spawn;
            add Alpha(v: float4(1.0, 0.0, 0.0, 0.0)) to e;
            add Marked to e;
        }
        system received after fill each event t of Tick {
            list uint mask[1];
            mask[0] |= 1u << t.frame;
        }
        system late after fill, received once {
            list uint mask[1];
            mask[0] |= 1u << frameIndex;
            seen[0] = uint4(early.mask[0], received.mask[0], mask[0], 0u);
        }
        """;

    [Test]
    public void AFrameCutShortByAFullPoolIsFinishedAfterTheGrowth()
    {
        SpinePlan plan = SpineBackend.Compile([("finish.xs", FinishSource)]);
        (Row[] rows, SpineWorldGauges? gauges) = RunFrames(plan, 12);
        long poolCap = gauges!.Caps.Single(cap => cap.Name == "pool").Cap;
        Assert.That(poolCap, Is.GreaterThan(plan.World.PoolBytes), "frame 1's playback overflowed the declared pool");
        Row seen = rows[0];
        Assert.That(seen.X & 2u, Is.EqualTo(2u), "frame 1 started");
        Assert.That(seen.Z, Is.EqualTo(seen.X), "every frame that started ran its steps after the overflowing playback too");
        Assert.That(seen.Y, Is.EqualTo(seen.X), "an event emitted before the overflow was heard after it, in its own frame");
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
        Exception? fault = GpuSpine.Require().Run([tooBig, good], device =>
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

    /// <summary>The limit holds for the whole process: a test that sets it runs with nothing beside it.</summary>
    private const string LimitVariable = "XANADU_SPINE_ALLOC_LIMIT";

    [Test, NonParallelizable]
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
            Exception? fault = GpuSpine.Require().Run(plan, device =>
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

    [Test, NonParallelizable]
    public void AGrowthTheDeviceRefusesStopsLoudlyNamingTheWorldBuffer()
    {
        SpinePlan plan = SpineBackend.Compile([("growfail.xs", GrowSource)]);
        string? before = Environment.GetEnvironmentVariable(LimitVariable);
        try
        {
            Exception? fault = GpuSpine.Require().Run(plan, device =>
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
                        // From here on the world as it is fits exactly; doubling it past its pool cannot.
                        Environment.SetEnvironmentVariable(LimitVariable, plan.World.Bytes.ToString());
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

    private static (Row[] Rows, SpineWorldGauges? Gauges) RunFrames(SpinePlan plan, int frames)
    {
        const string outbox = "seen";
        return GpuSpine.Require().Run(plan, device =>
        {
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            using Texture target = Texture.Create2D(device, "spine:grow-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            var id = new OutboxId<Row>(outbox);
            world.Bridge.ReadOutbox(id);
            long run = 0;
            for (int frame = 0; frame < frames; frame++)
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
    }
}
