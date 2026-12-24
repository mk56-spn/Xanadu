using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Scenes;
using Xanadu.Spine;
using Xanadu.Slang.Spine;
using static Xanadu.Slang.Tests.SpineSceneTestHost;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Scenes, prefabs and saving on the GPU (Docs/xslang/spine.md §9.4i): a scene saved through chunked outbox responses
/// is a <c>.xscene</c> file, loads back by field name even after the component's layout changed, raises gameplay change
/// events, and a prefab instanced under parents gets fresh ids and its own parents. Every malformed file is refused
/// loudly, unknown kinds are skipped, and gameplay can ask for a prefab through the ask outbox.
/// </summary>
[TestFixture]
public sealed class SpineSceneGpuTests
{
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

        (SceneDocument saved, Row[] seen, Row[] events) = GpuSpine.Require().Run([planA, planB], device =>
        {
            using Texture target = Target(device);
            SceneDocument doc;
            using (ISpineWorld worldA = SpineWorlds.Create(device))
            {
                worldA.Load(planA);
                long run = 0;
                for (int f = 0; f < 5; f++) Frame(device, worldA, target, ref run);
                (uint[]? words, SpineScene.Response? error, _) = Save(device, worldA, target, ref run, 1u, 1u);
                Assert.That(error, Is.Null, error is { } e ? SpineScene.Describe(e) : "");
                doc = SceneBinary.Read(SceneBinary.ToBytes(words!));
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
            for (int f = 0; f < 4; f++) Frame(device, worldB, target, ref runB);
            uint[] fileWords = SceneBinary.ToWords(SceneBinary.Write(doc));
            SpineScene.Response loaded = Load(device, worldB, target, ref runB, 2u, SpineScene.OpLoad, 1u, 0u, fileWords, chunkSize: 16);
            Assert.That(loaded.Ok, Is.True, SpineScene.Describe(loaded));
            for (int f = 0; f < 4; f++) Frame(device, worldB, target, ref runB);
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
        Row[] seen = GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            var seenId = new OutboxId<Row>("seen");
            world.Bridge.ReadOutbox(seenId);
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            SpineScene.Response first = Load(device, world, target, ref run, 1u, SpineScene.OpInstance, 2u, 32768u, words);
            SpineScene.Response second = Load(device, world, target, ref run, 2u, SpineScene.OpInstance, 3u, 32769u, words);
            Assert.That(first.Ok, Is.True, SpineScene.Describe(first));
            Assert.That(second.Ok, Is.True, SpineScene.Describe(second));
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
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

    private const string SourcePlain = """
        indexed component SceneId { uint scene; }
        [Saved] component Box { float x; float y = 4.0; }
        outbox uint4 seen[8];
        system report each entity e (in Box b, in SceneId s) {
            uint slot = e.id - 32768u;
            seen[slot] = uint4(e.id, asuint(b.x), asuint(b.y), s.scene);
        }
        """;

    [Test]
    public void EveryFailureIsReportedAndUnknownKindsAreSkipped()
    {
        SpinePlan plan = SpineBackend.Compile([("plain.xs", SourcePlain)]);
        SceneDocument good = new(1u, [new SceneEntity(0u, 0u, [new SceneComponentData("Box", [new SceneFieldData("x", "float", [1u])])], [], [])]);
        uint[] valid = SceneBinary.ToWords(SceneBinary.Write(good));
        GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            long run = 0;
            for (int f = 0; f < 3; f++) Frame(device, world, target, ref run);
            uint capacity = 512;
            world.ReserveSceneScratch((int)capacity);
            uint number = 1;

            SpineScene.Response SendWords(uint[] words, uint total = uint.MaxValue, uint scene = 1u)
            {
                uint count = total == uint.MaxValue ? (uint)words.Length : total;
                uint[] msg = SpineScene.RequestLoad(number, SpineScene.OpLoad, scene, 0u, count, capacity, words);
                return Send(device, world, target, ref run, msg, number++);
            }

            uint[] badVersion = [.. valid];
            badVersion[1] = 99u;
            SpineScene.Response version = SendWords(badVersion);
            Assert.That(version.IsError, Is.True);
            Assert.That(SpineScene.Describe(version), Does.Contain("version 99"));

            uint[] truncated = [.. valid];
            truncated[2] = (uint)valid.Length + 5;
            SpineScene.Response shortFile = SendWords(truncated);
            Assert.That(SpineScene.Describe(shortFile), Does.Contain("truncated"));

            uint[] badId = [.. valid];
            int firstRecord = (int)valid[SpineScene.HeaderWords];
            badId[firstRecord] = 77u;
            SpineScene.Response local = SendWords(badId);
            Assert.That(SpineScene.Describe(local), Does.Contain("local id").And.Contain("entity 1"));

            uint[] badOffsets = [.. valid];
            badOffsets[SpineScene.HeaderWords + 1] = 0u;
            SpineScene.Response offsets = SendWords(badOffsets);
            Assert.That(SpineScene.Describe(offsets), Does.Contain("offset table"));

            SpineScene.Response empty = Send(device, world, target, ref run,
                SpineScene.RequestLoad(number++, SpineScene.OpLoad, 1u, 0u, 0u, capacity, []), number - 1);
            Assert.That(SpineScene.Describe(empty), Does.Contain("empty"));

            SpineScene.Response dead = Send(device, world, target, ref run,
                SpineScene.RequestLoad(number++, SpineScene.OpInstance, 1u, 999u, (uint)valid.Length, capacity, valid), number - 1);
            Assert.That(SpineScene.Describe(dead), Does.Contain("parent entity 999"));

            SpineScene.Response badOffset = Send(device, world, target, ref run,
                SpineScene.RequestSaveSeek(number++, 9999u), number - 1);
            Assert.That(SpineScene.Describe(badOffset), Does.Contain("offset 9999"));

            // A partial load holds the step busy; a save ask meanwhile is refused, and a wrong chunk is refused and clears it.
            uint[] head = SpineScene.RequestLoad(number, SpineScene.OpLoad, 1u, 0u, (uint)valid.Length, capacity, valid.AsSpan(0, 4));
            world.Bridge.ReadOutbox(SceneOut);
            Frame(device, world, target, ref run, head);
            SpineScene.Response busy = Send(device, world, target, ref run, SpineScene.RequestSave(number + 100u, 1u, capacity), number + 100u);
            Assert.That(SpineScene.Describe(busy), Does.Contain("already running"));
            SpineScene.Response wrongChunk = Send(device, world, target, ref run, SpineScene.RequestChunk(number, 9u, valid.AsSpan(4, 2)), number);
            Assert.That(wrongChunk.IsError, Is.True);
            Assert.That(SpineScene.Describe(wrongChunk), Does.Contain("unexpected chunk"));
            number++;

            // Unknown component, unknown field and mismatched field types are skipped, not failed.
            SceneDocument extra = new(1u,
            [
                new SceneEntity(0u, 0u,
                [
                    new SceneComponentData("NotInPlan", [new SceneFieldData("q", "uint", [7u])]),
                    new SceneComponentData("Box", [new SceneFieldData("x", "float", [BitConverter.SingleToUInt32Bits(2.5f)]), new SceneFieldData("y", "int", [9u]), new SceneFieldData("z", "double2", [1u, 2u])]),
                ], ["NotATag"], []),
            ]);
            uint[] extraWords = SceneBinary.ToWords(SceneBinary.Write(extra));
            SpineScene.Response ok = Load(device, world, target, ref run, number++, SpineScene.OpLoad, 4u, 0u, extraWords, chunkSize: 12);
            Assert.That(ok.Ok, Is.True, SpineScene.Describe(ok));
            var seenId = new OutboxId<Row>("seen");
            world.Bridge.ReadOutbox(seenId);
            Frame(device, world, target, ref run);
            Row row = world.Bridge.ReadOutbox(seenId)[0];
            Assert.That(row, Is.EqualTo(new Row(32768u, BitConverter.SingleToUInt32Bits(2.5f), BitConverter.SingleToUInt32Bits(4.0f), 4u)));
            return 0;
        });
    }

    private const string SourceRequest = """
        indexed component SceneId { uint scene; }
        [Saved] component Box { float x; }
        scene Prefab = "test/prefab";
        outbox uint4 seen[16];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let parent = spawn;
            add SceneId(scene: 9u) to parent;
            made[0] = parent.id + 1u;
        }
        system request once {
            list uint requested[1];
            if (requested[0] != 0u) return;
            requested[0] = 1u;
            sceneAsk(3u, Prefab, 5u, entityOf(32768u).id);
            sceneAsk(2u, Prefab, 6u, 0u);
            sceneAsk(1u, Prefab, 1u, 0u);
        }
        system report each entity e (in Box b, in SceneId s) {
            uint slot = e.id - 32769u;
            seen[slot * 2u] = uint4(e.id, asuint(b.x), s.scene, parentOf(e).id);
            seen[slot * 2u + 1u] = uint4(childIndex(e), childCount(parentOf(e)), childCount(e), 0u);
        }
        """;

    [Test]
    public void GameplayRequestsAPrefabThroughTheRequestOutbox()
    {
        SpinePlan plan = SpineBackend.Compile([("request.xs", SourceRequest)]);
        Assert.That(plan.SceneFiles, Is.EqualTo(new[] { "test/prefab" }));
        SceneDocument prefab = new(1u, [new SceneEntity(0u, 0u, [new SceneComponentData("Box", [new SceneFieldData("x", "float", [BitConverter.SingleToUInt32Bits(6.5f)])])], [], [])]);
        uint[] words = SceneBinary.ToWords(SceneBinary.Write(prefab));
        Row[] seen = GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            world.Bridge.ReadOutbox(RequestOut);
            var seenId = new OutboxId<Row>("seen");
            world.Bridge.ReadOutbox(seenId);
            long run = 0;
            List<SpineScene.Request> requests = [];
            for (int f = 0; f < 30 && requests.Count < 3; f++)
            {
                Frame(device, world, target, ref run);
                requests = SpineScene.RequestsOf(world.Bridge.ReadOutbox(RequestOut));
            }
            Assert.That(requests.Count, Is.GreaterThanOrEqualTo(3), "the system's scene asks reached the ask outbox");
            Assert.That(requests.Select(a => (a.Number, a.Op, a.File, a.SceneId, a.Value)), Is.EqualTo(new[]
            {
                (1u, SpineScene.OpInstance, 0u, 5u, 32768u),
                (2u, SpineScene.OpLoad, 0u, 6u, 0u),
                (3u, SpineScene.OpSave, 0u, 1u, 0u),
            }));
            SpineScene.Request requested = requests[0];
            SpineScene.Response loaded = Load(device, world, target, ref run, 7u, requested.Op, requested.SceneId, requested.Value, words);
            Assert.That(loaded.Ok, Is.True, SpineScene.Describe(loaded));
            Frame(device, world, target, ref run);
            return world.Bridge.ReadOutbox(seenId).ToArray();
        });
        Assert.That(seen[0], Is.EqualTo(new Row(32769u, BitConverter.SingleToUInt32Bits(6.5f), 5u, 32768u)));
        Assert.That(seen[1], Is.EqualTo(new Row(0u, 1u, 0u, 0u)));
    }
}
