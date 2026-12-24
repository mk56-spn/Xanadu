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
        singleton Made { Entity marker; uint ran; uint ids[16]; }

        void Start() { Setup(); }
        void Setup() { Entity e = cmd.Spawn(Alpha(float4(1.0, 0.0, 0.0, 0.0))); Made.marker = e; }

        void Frame()
        {
            Note();
            Bump();
            if (frameIndex >= 1 && frameIndex <= 63) Fill();
            Check();
        }
        void Note() { Made.ran++; }
        void Bump(ref Alpha a) { a.v.x += 1.0; }
        [Threads(16)] void Fill(uint i)
        {
            Entity e = cmd.SpawnChild(Made.marker, Alpha(float4(10.0, 0.0, 0.0, 0.0)), Beta(float4(0.0, 0.0, 0.0, 0.0)));
            Made.ids[i] = e.id + 1;
        }
        void Check()
        {
            Entity m = Made.marker;
            uint ok = 0;
            for (uint k = 0; k < 16; k++) {
                if (Made.ids[k] == 0) continue;
                Entity f = entityOf(Made.ids[k] - 1);
                if (has<Alpha>(f) && has<Beta>(f) && parentOf(f).id == m.id) ok++;
            }
            seen[0] = uint4(m.id, has<Alpha>(m) ? 1 : 0, uint(get<Alpha>(m).v.x), ok);
            seen[1] = uint4(childCount(m), Made.ran, 0, 0);
        }
        """;

    [Test]
    public void APoolThatRunsFullGrowsAndTheWorldKeepsRunning()
    {
        const int Frames = 72;
        SpinePlan plan = SpineBackend.CompileFrames([("grow.xs", GrowSource)]);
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
        singleton Made { Entity root; Entity victim; uint ids[4]; }
        singleton Tally { uint added; uint tagged; uint related; }

        void Start() { Setup(); }
        void Setup() { Entity r = cmd.Spawn(Victim); Entity v = cmd.Spawn(Victim); Made.root = r; Made.victim = v; }

        void Frame()
        {
            if (frameIndex == 1) Fill();
            OnAdded();
            OnTagAdded();
            OnRelAdded();
            if (frameIndex >= 2) Check();
        }
        [Threads(4)] void Fill(uint i)
        {
            Entity e = cmd.SpawnChild(Made.root, Alpha(float4(10.0 + float(i), 0.0, 0.0, 0.0)), Marked);
            Made.ids[i] = e.id + 1;
            if (i == 0) cmd.Add(e, Buff(3, 2.5));
            if (i == 3) cmd.Delete(Made.victim);
        }
        void OnAdded(Added<Alpha> a) { Tally.added++; }
        void OnTagAdded(TagAdded<Marked> t) { Tally.tagged++; }
        void OnRelAdded(RelationAdded<Buff> r) { Tally.related++; seen[0] = uint4(r.entity.id, r.key, uint(r.value.left * 10.0), 0); }
        void Check()
        {
            uint alive = 0, tags = 0, vals = 0, linked = 0;
            uint rootId = Made.root.id;
            for (uint k = 0; k < 4; k++) {
                Entity e = entityOf(Made.ids[k] - 1);
                if (has<Alpha>(e)) { alive++; vals += uint(get<Alpha>(e).v.x); }
                if (has<Marked>(e)) tags++;
                if (parentOf(e).id == rootId) linked++;
            }
            Entity first = entityOf(Made.ids[0] - 1);
            seen[1] = uint4(alive, tags, vals, has<Victim>(Made.victim) ? 1 : 0);
            seen[2] = uint4(Tally.added, Tally.tagged, Tally.related, has<Buff>(first, 3) ? 1 : 0);
            seen[3] = uint4(entityCount - rootId, 0, 0, 0);
            seen[4] = uint4(linked, childCount(entityOf(rootId)), 0, 0);
        }
        """;

    [Test]
    public void APlaybackThatOverflowsThePoolIsReplayedWithoutLosingItsCommandsOrDoublingEvents()
    {
        const int Frames = 12;
        SpinePlan plan = SpineBackend.CompileFrames([("replay.xs", ReplaySource)]);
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
        singleton Masks { uint early; uint received; uint late; }

        void Frame() { Early(); if (frameIndex == 1) Fill(); Receive(); Late(); }
        void Early() { Masks.early |= 1u << frameIndex; cmd.Emit(Tick(frameIndex)); }
        [Threads(4)] void Fill(uint i) { cmd.Spawn(Alpha(float4(1.0, 0.0, 0.0, 0.0)), Marked); }
        void Receive(Tick t) { Masks.received |= 1u << t.frame; }
        void Late() { Masks.late |= 1u << frameIndex; seen[0] = uint4(Masks.early, Masks.received, Masks.late, 0); }
        """;

    [Test]
    public void AFrameCutShortByAFullPoolIsFinishedAfterTheGrowth()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("finish.xs", FinishSource)]);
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
        SpinePlan tooBig = SpineBackend.CompileFrames([("toobig.xs", """
            world { pool: 4294967296 }
            component Box { float x; }
            void Frame() { Make(); }
            void Make() { cmd.Spawn(Box(1.0)); }
            """)]);
        SpinePlan good = SpineBackend.CompileFrames([("good.xs", """
            component Box { float x; }
            void Frame() { Make(); }
            void Make() { cmd.Spawn(Box(1.0)); }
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
        SpinePlan plan = SpineBackend.CompileFrames([("load.xs", """
            component Box { float x; }
            void Frame() { Make(); }
            void Make() { cmd.Spawn(Box(1.0)); }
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
        SpinePlan plan = SpineBackend.CompileFrames([("growfail.xs", GrowSource)]);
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
