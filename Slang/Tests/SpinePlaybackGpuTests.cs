using System;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Playback behaviour on the GPU: relation changes raise RelationAdded / RelationRemoved in deterministic order, and a
/// despawn strips link components aimed at the despawned entity from live entities (Docs/xslang/spine.md §9.4f-h).
/// </summary>
[TestFixture]
public sealed class SpinePlaybackGpuTests
{
    /// <summary>A row of an outbox of four words (<c>outbox uint4</c>).</summary>
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void RelationChangesRaiseEventsInStepEntityKeyOrder()
    {
        const string src = """
            relation Buff[64] by kind { uint kind; float left; }
            outbox uint4 seen[8];
            singleton Made { Entity a; Entity b; }
            void Start() { Setup(); }
            void Setup() { Entity a = cmd.Spawn(); Entity b = cmd.Spawn(); Made.a = a; Made.b = b; }
            void Frame()
            {
                if (frameIndex == 1) Give();
                if (frameIndex == 2) Drop();
                OnAdded();
                OnRemoved();
            }
            [Threads(3)] void Give(uint i)
            {
                if (i == 0) cmd.Add(Made.a, Buff(2, 1.5));
                else if (i == 1) cmd.Add(Made.a, Buff(1, 2.5));
                else cmd.Add(Made.b, Buff(3, 0.5));
            }
            [Threads(2)] void Drop(uint i) { if (i == 0) cmd.Remove(Made.a, Buff(2)); else cmd.Remove(Made.a, Buff(1)); }
            void OnAdded(RelationAdded<Buff> r) { seen[threadIndex] = uint4(r.entity.id, r.key, uint(r.value.left * 10.0), 0); }
            void OnRemoved(RelationRemoved<Buff> r) { seen[4 + threadIndex] = uint4(r.entity.id, r.key, uint(r.old.left * 10.0), 0); }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 12);
        ulong a = rows[0].X, b = rows[2].X;
        Assert.That(a, Is.GreaterThan(0ul));
        Assert.That(b, Is.EqualTo(a + 1ul));
        Assert.That(rows[0], Is.EqualTo(new Row((uint)a, 1u, 25u, 0u)));
        Assert.That(rows[1], Is.EqualTo(new Row((uint)a, 2u, 15u, 0u)));
        Assert.That(rows[2], Is.EqualTo(new Row((uint)b, 3u, 5u, 0u)));
        Assert.That(rows[4], Is.EqualTo(new Row((uint)a, 1u, 25u, 0u)));
        Assert.That(rows[5], Is.EqualTo(new Row((uint)a, 2u, 15u, 0u)));
    }

    [Test]
    public void DespawnStripsLinkComponentsAimedAtItAndRaisesRemoved()
    {
        const string src = """
            link component Owner { Entity target; }
            component Tagged { uint mark; }
            outbox uint4 seen[4];
            singleton Made { Entity a; Entity b; }
            void Start() { Setup(); }
            void Setup() { Entity a = cmd.Spawn(Tagged(7)); Entity b = cmd.Spawn(); cmd.Add(a, Owner(b)); Made.a = a; Made.b = b; }
            void Frame() { if (frameIndex == 1) { Kill(); Check(); } OnRemoved(); }
            void Kill() { cmd.Delete(Made.b); }
            void Check() { Entity a = Made.a; seen[0] = uint4(a.id, has<Owner>(a) ? 1 : 0, has<Tagged>(a) ? 1 : 0, 0); }
            void OnRemoved(Removed<Owner> r) { seen[2] = uint4(r.entity.id, uint(r.old.target.id), 0, 0); }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 12);
        ulong a = rows[2].X, b = rows[2].Y;
        Assert.That(a, Is.GreaterThan(0ul));
        Assert.That(b, Is.EqualTo(a + 1ul));
        Assert.That(rows[0], Is.EqualTo(new Row((uint)a, 0u, 1u, 0u)), "Owner was stripped, Tagged kept");
        Assert.That(rows[2], Is.EqualTo(new Row((uint)a, (uint)b, 0u, 0u)), "Removed<Owner> carries the old link");
    }

    [Test]
    public void AStaleHandleSeesNoRelationsAndWritesNone()
    {
        const string src = """
            relation Buff[64] by kind { uint kind; float left; }
            outbox uint4 seen[2];
            singleton Made { Entity a; }
            void Start() { Setup(); }
            void Setup() { Entity a = cmd.Spawn(); Made.a = a; }
            void Frame() { if (frameIndex == 1) Give(); if (frameIndex == 3) Check(); }
            void Give()
            {
                Entity a = Made.a, stale = { a.id, a.gen + 1 };
                cmd.Add(a, Buff(1, 2.0));
                cmd.Add(stale, Buff(2, 3.0));
            }
            void Check()
            {
                Entity a = Made.a, stale = { a.id, a.gen + 1 };
                seen[0] = uint4(count<Buff>(a), has<Buff>(a, 2u) ? 1u : 0u, 0u, 0u);
                seen[1] = uint4(count<Buff>(stale), has<Buff>(stale, 1u) ? 1u : 0u, uint(get<Buff>(stale, 1u).left), 0u);
            }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 8);
        Assert.That(rows[0], Is.EqualTo(new Row(1u, 0u, 0u, 0u)), "the stale handle's add was dropped");
        Assert.That(rows[1], Is.EqualTo(new Row(0u, 0u, 0u, 0u)), "a stale handle reads no relations");
    }

    [Test]
    public void ADespawnDropsLinkRelationRowsAimedAtItAndRaisesRemoved()
    {
        const string src = """
            relation Aim[16] by target { Entity target; uint mark; }
            outbox uint4 seen[4];
            singleton Made { Entity a; Entity b; }
            void Frame() { if (frameIndex == 0) Setup(); if (frameIndex == 1) { Kill(); Check(); } OnAdded(); OnRemoved(); }
            void Setup() { Entity a = cmd.Spawn(); Entity b = cmd.Spawn(); cmd.Add(a, Aim(b, 9)); Made.a = a; Made.b = b; }
            void Kill() { cmd.Delete(Made.b); }
            void Check() { seen[1] = uint4(Made.a.id, has<Aim>(Made.a) ? 1 : 0, 0, 0); }
            void OnAdded(RelationAdded<Aim> r) { seen[2] = uint4(r.entity.id, uint(r.key.id), r.value.mark, 0); }
            void OnRemoved(RelationRemoved<Aim> r) { seen[0] = uint4(r.entity.id, uint(r.key.id), r.old.mark, 0); }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 12);
        ulong a = rows[1].X, b = rows[0].Y;
        Assert.That(a, Is.GreaterThan(0ul));
        Assert.That(b, Is.EqualTo(a + 1ul));
        Assert.That(rows[2], Is.EqualTo(new Row((uint)a, (uint)b, 9u, 0u)), "RelationAdded<Aim> carries its Entity key");
        Assert.That(rows[1], Is.EqualTo(new Row((uint)a, 0u, 0u, 0u)), "the row aimed at the despawned target went");
        Assert.That(rows[0], Is.EqualTo(new Row((uint)a, (uint)b, 9u, 0u)), "RelationRemoved<Aim> carries the old row");
    }

    /// <summary>Runs the snippet's world on the hidden device and returns its outbox rows (read back after the last frame).</summary>
    private static Row[] RunOutbox(string source, string outbox, int frames)
    {
        SpinePlan plan = SpineBackend.CompileFrames([("gpu.xs", source)]);
        return GpuSpine.Require().Run(plan, device =>
        {
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            using Texture target = Texture.Create2D(device, "spine:gpu-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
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
            return world.Bridge.ReadOutbox(id).ToArray();
        });
    }
}
