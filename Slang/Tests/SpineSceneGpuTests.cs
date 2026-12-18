using System;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Scenes;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Scenes, prefabs and saving on the GPU (Docs/xslang/spine.md §9.4i): a scene saved through the outbox is a
/// <c>.xscene</c> file, loads back by field name even after the component's layout changed, raises gameplay change
/// events, and a prefab instanced twice gets fresh ids and its own parents.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineSceneGpuTests
{
    private static readonly InboxId<uint> SceneIn = new(SpineScene.Inbox);
    private static readonly OutboxId<uint> SceneOut = new(SpineScene.Outbox);
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string SourceA = """
        indexed component SceneId { uint scene; }
        [Saved] component Health { int hp; float2 pos; }
        [Saved] tag Marked;
        [Saved] relation Aim[64] by target { Entity target; uint mark; }
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let root = spawn;
            let a = spawn;
            let b = spawn;
            add SceneId(scene: 1u) to root;
            add SceneId(scene: 1u) to a;
            add SceneId(scene: 1u) to b;
            add Health(hp: 42, pos: float2(3.0, 4.0)) to a;
            add Health(hp: 7, pos: float2(-1.0, 2.5)) to b;
            add Marked to a;
            add Aim(target: b, mark: 9u) to a;
            add child a to root;
            add child b to root;
            made[0] = root.id + 1u;
        }
        """;

    private const string SourceB = """
        indexed component SceneId { uint scene; }
        [Saved] component Health { float2 pos; int hp; int armour = 5; }
        [Saved] tag Marked;
        [Saved] relation Aim[64] by target { Entity target; uint mark; }
        outbox uint4 seen[32];
        outbox uint4 evt[32];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let dummy = spawn;
            add SceneId(scene: 9u) to dummy;
            made[0] = dummy.id + 1u;
        }
        system report each entity e (in Health h, in SceneId s) {
            uint slot = e.id - 32768u;
            seen[slot * 4u] = uint4(e.id, uint(h.hp), asuint(h.pos.x), asuint(h.pos.y));
            let aims = relations<Aim>(e);
            uint count = aims.count, target = 0u, mark = 0u;
            if (count > 0u) { target = aims[0].target.id; mark = aims[0].mark; }
            seen[slot * 4u + 1u] = uint4(uint(h.armour), s.scene, has<Marked>(e) ? 1u : 0u, parentOf(e).id);
            seen[slot * 4u + 2u] = uint4(count, target, mark, childIndex(e));
        }
        system on_spawn each event s of Spawned { evt[s.entity.id - 32768u] = uint4(s.entity.id, 1u, 0u, 0u); }
        system on_health each event a of Added<Health> { evt[a.entity.id - 32768u + 8u] = uint4(a.entity.id, 2u, 0u, 0u); }
        system on_aim each event r of RelationAdded<Aim> { evt[r.entity.id - 32768u + 16u] = uint4(r.entity.id, 3u, r.key.id, r.value.mark); }
        """;

    [Test]
    public void SaveLoadRoundTripCarriesFieldsByNameTagsTreeAndRemappedRelations()
    {
        SpinePlan planA = SpineBackend.Compile([("a.xs", SourceA)]);
        SpinePlan planB = SpineBackend.Compile([("b.xs", SourceB)]);
        Assert.That(planA.Saved.SceneId, Is.Not.Null);
        SpineSavedKind health = planA.Saved.Components.Single(c => c.Name == "Health");
        Assert.That(health.Fields.Select(f => (f.Name, f.Type)), Is.EqualTo(new[] { ("hp", "int"), ("pos", "float2") }));
        Assert.That(planA.Saved.Tags.Select(t => t.Name), Is.EqualTo(new[] { "Marked" }));
        Assert.That(planA.Saved.Relations.Single().Fields.Select(f => (f.Name, f.Type)),
            Is.EqualTo(new[] { ("target", "Entity"), ("mark", "uint") }));

        (SceneDocument saved, Row[] seen, Row[] events) = GpuSpine.Require().Run(device =>
        {
            using Texture target = Target(device);
            SceneDocument doc;
            using (ISpineWorld worldA = SpineWorlds.Create(device))
            {
                worldA.Load(planA);
                long run = 0;
                for (int f = 0; f < 5; f++) Frame(device, worldA, target, ref run, f);
                Subscribe(worldA, SceneOut);
                uint[] request = SpineScene.Request(1u, SpineScene.OpSave, 1u, 0u, []);
                request.AsSpan().CopyTo(worldA.Bridge.WriteInbox(SceneIn, request.Length));
                for (int f = 5; f < 12; f++) Frame(device, worldA, target, ref run, f);
                worldA.Listen(run - 1);
                SpineScene.SaveFile? file = SpineScene.SaveFileOf(worldA.Bridge.ReadOutbox(SceneOut));
                Assert.That(file, Is.Not.Null);
                Assert.That(file!.Value.Ok, Is.True);
                doc = SceneBinary.Read(SceneBinary.ToBytes(file.Value.Words));
                Assert.That(doc.SceneId, Is.EqualTo(1u));
                Assert.That(doc.Entities, Has.Count.EqualTo(3));
                Assert.That(doc.Entities[1].ParentLocal, Is.EqualTo(1u));
                Assert.That(doc.Entities[1].Components.Single(c => c.Name == "Health").Fields
                    .Select(f => f.Name), Is.EqualTo(new[] { "hp", "pos" }));
                Assert.That(doc.Entities[2].ParentLocal, Is.EqualTo(1u));
            }
            using ISpineWorld worldB = SpineWorlds.Create(device);
            worldB.Load(planB);
            var seenId = new OutboxId<Row>("seen");
            var evtId = new OutboxId<Row>("evt");
            worldB.Bridge.ReadOutbox(seenId);
            worldB.Bridge.ReadOutbox(evtId);
            long runB = 0;
            for (int f = 0; f < 4; f++) Frame(device, worldB, target, ref runB, f);
            uint[] words = SceneBinary.ToWords(SceneBinary.Write(doc));
            uint[] load = SpineScene.Request(2u, SpineScene.OpLoad, 1u, 0u, words);
            load.AsSpan().CopyTo(worldB.Bridge.WriteInbox(SceneIn, load.Length));
            for (int f = 4; f < 12; f++) Frame(device, worldB, target, ref runB, f);
            worldB.Listen(runB - 1);
            return (doc, worldB.Bridge.ReadOutbox(seenId).ToArray(), worldB.Bridge.ReadOutbox(evtId).ToArray());
        });

        // Source world: root 32768, a 32769, b 32770. Destination: dummy 32768, root 32769, a 32770, b 32771.
        Assert.That(seen[8], Is.EqualTo(new Row(32770u, 42u, BitConverter.SingleToUInt32Bits(3.0f), BitConverter.SingleToUInt32Bits(4.0f))));
        Assert.That(seen[9], Is.EqualTo(new Row(5u, 1u, 1u, 32769u)));
        Assert.That(seen[10], Is.EqualTo(new Row(1u, 32771u, 9u, 0u)));
        Assert.That(seen[12], Is.EqualTo(new Row(32771u, 7u, BitConverter.SingleToUInt32Bits(-1.0f), BitConverter.SingleToUInt32Bits(2.5f))));
        Assert.That(seen[13], Is.EqualTo(new Row(5u, 1u, 0u, 32769u)));
        Assert.That(seen[14], Is.EqualTo(new Row(0u, 0u, 0u, 1u)));
        Assert.That(events.Any(r => r.Y == 1u && r.X == 32770u), Is.True, "Spawned fired for a loaded entity");
        Assert.That(events.Any(r => r.Y == 2u && r.X == 32771u), Is.True, "Added<Health> fired for a loaded entity");
        Assert.That(events.Any(r => r.Y == 3u && r.X == 32770u && r.Z == 32771u && r.W == 9u), Is.True, "RelationAdded carries the remapped link");
    }

    private const string SourceC = """
        indexed component SceneId { uint scene; }
        [Saved] component Box { float x; }
        [Saved] tag Marked;
        outbox uint4 seen[16];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let pa = spawn;
            let pb = spawn;
            add SceneId(scene: 9u) to pa;
            add SceneId(scene: 9u) to pb;
            made[0] = pa.id + 1u;
        }
        system report each entity e (in Box b, in SceneId s) {
            uint slot = e.id - 32770u;
            seen[slot * 2u] = uint4(e.id, asuint(b.x), s.scene, parentOf(e).id);
            seen[slot * 2u + 1u] = uint4(childCount(e), has<Marked>(e) ? 1u : 0u, childIndex(e), 0u);
        }
        """;

    [Test]
    public void APrefabInstancedTwiceGetsItsOwnIdsAndParents()
    {
        SpinePlan plan = SpineBackend.Compile([("c.xs", SourceC)]);
        SceneDocument prefab = new(1u,
        [
            new SceneEntity(0u, 0u, [new SceneComponentData("Box", [new SceneFieldData("x", "float", [BitConverter.SingleToUInt32Bits(1.5f)])])], ["Marked"], []),
            new SceneEntity(1u, 0u, [new SceneComponentData("Box", [new SceneFieldData("x", "float", [BitConverter.SingleToUInt32Bits(2.5f)])])], [], []),
        ]);
        uint[] words = SceneBinary.ToWords(SceneBinary.Write(prefab));
        Row[] seen = GpuSpine.Require().Run(device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            var seenId = new OutboxId<Row>("seen");
            world.Bridge.ReadOutbox(seenId);
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run, f);
            uint[] first = SpineScene.Request(1u, SpineScene.OpInstance, 2u, 32768u, words);
            uint[] second = SpineScene.Request(2u, SpineScene.OpInstance, 3u, 32769u, words);
            first.AsSpan().CopyTo(world.Bridge.WriteInbox(SceneIn, first.Length));
            Frame(device, world, target, ref run, 4);
            second.AsSpan().CopyTo(world.Bridge.WriteInbox(SceneIn, second.Length));
            for (int f = 5; f < 12; f++) Frame(device, world, target, ref run, f);
            world.Listen(run - 1);
            return world.Bridge.ReadOutbox(seenId).ToArray();
        });
        Assert.That(seen[0], Is.EqualTo(new Row(32770u, BitConverter.SingleToUInt32Bits(1.5f), 2u, 32768u)));
        Assert.That(seen[1], Is.EqualTo(new Row(1u, 1u, 0u, 0u)));
        Assert.That(seen[2], Is.EqualTo(new Row(32771u, BitConverter.SingleToUInt32Bits(2.5f), 2u, 32770u)));
        Assert.That(seen[3], Is.EqualTo(new Row(0u, 0u, 0u, 0u)));
        Assert.That(seen[4], Is.EqualTo(new Row(32772u, BitConverter.SingleToUInt32Bits(1.5f), 3u, 32769u)));
        Assert.That(seen[5], Is.EqualTo(new Row(1u, 1u, 0u, 0u)));
        Assert.That(seen[6], Is.EqualTo(new Row(32773u, BitConverter.SingleToUInt32Bits(2.5f), 3u, 32772u)));
        Assert.That(seen[7], Is.EqualTo(new Row(0u, 0u, 0u, 0u)));
    }

    private static Texture Target(GraphicsDevice device) => Texture.Create2D(device, "spine:scene-test-target", 64, 64,
        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);

    private static void Subscribe(ISpineWorld world, OutboxId<uint> id) => world.Bridge.ReadOutbox(id);

    private static void Frame(GraphicsDevice device, ISpineWorld world, Texture target, ref long run, int frame)
    {
        CommandBuffer commands = device.AcquireCommandBuffer();
        world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)frame, frame * 0.016f, 0.016f, 0f));
        Fence fence = device.SubmitAndAcquireFence(commands);
        device.WaitForFence(fence);
        run++;
    }
}
