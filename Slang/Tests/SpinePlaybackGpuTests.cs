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
[TestFixture, NonParallelizable]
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
            system setup once {
                list uint made[2];
                if (made[0] != 0u) return;
                let a = spawn;
                let b = spawn;
                made[0] = a.id + 1u;
                made[1] = b.id + 1u;
            }
            system give after setup each i < 3 {
                if (frameIndex != 1u) return;
                Entity a = { setup.made[0] - 1u, 1u };
                Entity b = { setup.made[1] - 1u, 1u };
                if (i == 0u) add Buff(kind: 2u, left: 1.5) to a;
                else if (i == 1u) add Buff(kind: 1u, left: 2.5) to a;
                else add Buff(kind: 3u, left: 0.5) to b;
            }
            system drop after give each i < 2 {
                if (frameIndex != 2u) return;
                Entity a = { setup.made[0] - 1u, 1u };
                if (i == 0u) remove Buff[2u] from a;
                else remove Buff[1u] from a;
            }
            system on_added each event r of RelationAdded<Buff> {
                seen[_tid.x] = uint4(r.entity.id, r.key, uint(r.value.left * 10.0), 0u);
            }
            system on_removed each event r of RelationRemoved<Buff> {
                seen[4u + _tid.x] = uint4(r.entity.id, r.key, uint(r.old.left * 10.0), 0u);
            }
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
            system setup once {
                list uint made[2];
                if (made[0] != 0u) return;
                let a = spawn;
                let b = spawn;
                add Tagged(mark: 7u) to a;
                add Owner(target: b) to a;
                made[0] = a.id + 1u;
                made[1] = b.id + 1u;
            }
            system kill after setup each i < 1 {
                if (frameIndex != 1u) return;
                Entity b = { setup.made[1] - 1u, 1u };
                despawn b;
            }
            system check after kill each i < 1 {
                if (frameIndex != 1u) return;
                Entity a = { setup.made[0] - 1u, 1u };
                seen[0] = uint4(a.id, has<Owner>(a) ? 1u : 0u, has<Tagged>(a) ? 1u : 0u, 0u);
            }
            system on_removed each event r of Removed<Owner> {
                seen[2] = uint4(r.entity.id, uint(r.old.target.id), 0u, 0u);
            }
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
            system setup once {
                list uint made[1];
                if (made[0] != 0u) return;
                let a = spawn;
                made[0] = a.id + 1u;
            }
            system give after setup each i < 1 {
                if (frameIndex != 1u) return;
                Entity a = entityOf(setup.made[0] - 1u);
                add Buff(kind: 1u, left: 2.0) to a;
                Entity stale = { a.id, a.gen + 1u };
                add Buff(kind: 2u, left: 3.0) to stale;
            }
            system check after give each i < 1 {
                if (frameIndex != 3u) return;
                Entity a = entityOf(setup.made[0] - 1u);
                Entity stale = { a.id, a.gen + 1u };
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
            system setup once {
                list uint made[2];
                if (made[0] != 0u) return;
                let a = spawn;
                let b = spawn;
                add Aim(target: b, mark: 9u) to a;
                made[0] = a.id + 1u;
                made[1] = b.id + 1u;
            }
            system kill after setup each i < 1 {
                if (frameIndex != 1u) return;
                Entity b = { setup.made[1] - 1u, 1u };
                despawn b;
            }
            system check after kill each i < 1 {
                if (frameIndex != 1u) return;
                Entity a = { setup.made[0] - 1u, 1u };
                seen[1] = uint4(a.id, has<Aim>(a) ? 1u : 0u, 0u, 0u);
            }
            system on_added each event r of RelationAdded<Aim> {
                seen[2] = uint4(r.entity.id, uint(r.key.id), r.value.mark, 0u);
            }
            system on_removed each event r of RelationRemoved<Aim> {
                seen[0] = uint4(r.entity.id, uint(r.key.id), r.old.mark, 0u);
            }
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
        SpinePlan plan = SpineBackend.Compile([("gpu.xs", source)]);
        return GpuSpine.Require().Run(device =>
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
