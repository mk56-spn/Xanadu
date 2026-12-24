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
/// Scenes across held frames, structural change and snapshot restores (Docs/xslang/spine.md §9.4i): a held load commits
/// its applying frames so a multi-batch load finishes; a save captures one frame's file before streaming so structural
/// changes mid-stream cannot corrupt it; and a restore part-way through a load is cancelled by the host's reset so the
/// scene step stays consistent. Inline snippets run on the real device.
/// </summary>
[TestFixture]
public sealed class SpineSceneHoldGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    private const int HeldEntities = 150, SavedEntities = 400;

    private const string HeldLoadSource = """
        world { commands: 512 }
        indexed component SceneId { uint scene; }
        [Saved] component Small { uint v; }
        outbox uint4 heldseen[152];
        outbox uint4 heldmeta[1];
        void Start() { Setup(); }
        void Setup() { cmd.Spawn(SceneId(9)); }
        void Frame() { Report(); ReportTotal(); }
        void Report(Entity e, in Small s, in SceneId sc) { heldseen[e.id - 32768] = uint4(e.id, s.v, sc.scene, 0); }
        void ReportTotal() { heldmeta[0] = uint4(entityCount, has<SceneId>(entityOf(32768)) ? 1 : 0, 0, 0); }
        """;

    private const string SaveChangeSource = """
        world { commands: 2048 }
        indexed component SceneId { uint scene; }
        [Saved] component Health { int hp; float2 pos; }
        [Saved] tag Marked;
        void Start() { Fill(); }
        [Threads(400)] void Fill(uint i) { cmd.Spawn(SceneId(1), Health(int(i), float2(float(i), 0.5))); }
        void Frame() { if (frameIndex >= 2) Change(); }
        void Change()
        {
            for (uint j = 0; j < 400; j++) {
                Entity e = entityOf(32768 + j);
                if ((frameIndex & 1) == 0) cmd.Add(e, Marked);
                else cmd.Remove(e, Marked);
            }
        }
        """;

    private const string RestoreSource = """
        world { commands: 512 }
        indexed component SceneId { uint scene; }
        [Saved] component Small { uint v; }
        outbox uint totals[4];
        singleton Sums { uint count; uint total; }
        void Start() { Setup(); }
        void Setup() { cmd.Spawn(SceneId(9)); cmd.Spawn(SceneId(9)); }
        void Frame() { Reset(); Sum(); Dump(); }
        void Reset() { Sums.count = 0; Sums.total = 0; }
        void Sum(in Small s, SceneId) { Sums.count++; Sums.total += s.v; }
        void Dump()
        {
            totals[0] = Sums.count;
            totals[1] = Sums.total;
            totals[2] = entityCount;
            totals[3] = 0;
        }
        """;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void AHeldMultiBatchLoadCompletes()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("held.xs", HeldLoadSource)]);
        uint[] words = SceneBinary.ToWords(SceneBinary.Write(SmallScene(HeldEntities)));
        (SpineScene.Response Response, int Streams, int Commits, Row Meta, Row[] Seen) = GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            var seenId = new OutboxId<Row>("heldseen");
            var metaId = new OutboxId<Row>("heldmeta");
            world.Bridge.ReadOutbox(seenId);
            world.Bridge.ReadOutbox(metaId);
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            (SpineScene.Response r, int streams, int commits) = HeldLoad(device, world, target, ref run, 42u, 5u, words, holdSlot: 7);
            Frame(device, world, target, ref run);
            return (r, streams, commits, world.Bridge.ReadOutbox(metaId)[0], world.Bridge.ReadOutbox(seenId).ToArray());
        });
        Assert.That(Response.Ok, Is.True, SpineScene.Describe(Response));
        Assert.That(Response.A, Is.EqualTo((uint)HeldEntities));
        Assert.That(Streams, Is.GreaterThan(1), "the file arrived over several held frames");
        Assert.That(Commits, Is.GreaterThan(1), "the entities applied over several committed frames");
        Assert.That(Meta.X, Is.EqualTo(32768u + (uint)HeldEntities + 1u), "the base and loaded entities took the next 151 ids");
        Assert.That(Meta.Y, Is.EqualTo(1u), "the base entity is still alive");
        for (uint s = 1; s <= HeldEntities; s++)
            Assert.That(Seen[s], Is.EqualTo(new Row(32768u + s, s - 1u, 5u, 0u)), $"loaded entity {s}");
    }

    [Test]
    public void ASaveDuringStructuralChangeIsOneValidFrame()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("change.xs", SaveChangeSource)]);
        (uint[] Words, int Chunks, int SaveFrames) = GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            long run = 0;
            for (int f = 0; f < 2; f++) Frame(device, world, target, ref run);
            (uint[]? words, SpineScene.Response? error, int chunks) = Save(device, world, target, ref run, 1u, 1u);
            Assert.That(error, Is.Null, error is { } e ? SpineScene.Describe(e) : "");
            Assert.That(words, Is.Not.Null);
            SceneDocument saved = SceneBinary.ReadWords(words!);
            Assert.That(saved.Entities, Has.Count.EqualTo(SavedEntities));
            bool marked = saved.Entities[0].Tags.Contains("Marked");
            foreach (SceneEntity entity in saved.Entities)
            {
                Assert.That(entity.Tags.Contains("Marked"), Is.EqualTo(marked), "every record is from the same frame");
                Assert.That(entity.Components.Select(c => c.Name), Is.EqualTo(new[] { "Health" }));
            }
            for (int i = 0; i < saved.Entities.Count; i++)
            {
                SceneFieldData hp = saved.Entities[i].Components[0].Fields.Single(f => f.Name == "hp");
                Assert.That(unchecked((int)hp.Words[0]), Is.EqualTo(i), $"entity {i}'s Health.hp");
            }
            using ISpineWorld loaded = SpineWorlds.Create(device);
            loaded.Load(plan);
            long run2 = 0;
            for (int f = 0; f < 2; f++) Frame(device, loaded, target, ref run2);
            SpineScene.Response ok = Load(device, loaded, target, ref run2, 2u, SpineScene.OpLoad, 1u, 0u, words!, chunkSize: 1024);
            Assert.That(ok.Ok, Is.True, SpineScene.Describe(ok));
            Assert.That(ok.A, Is.EqualTo((uint)SavedEntities));
            return (words!, chunks, (int)run);
        });
        Assert.That(Chunks, Is.GreaterThan(1), "the captured file streams in several chunks");
        Assert.That(Words.Length, Is.GreaterThan(SpineScene.OutboxWords));
        Assert.That(SaveFrames, Is.GreaterThan(2));
    }

    [Test]
    public void ARestoreMidLoadIsCancelledAndLeavesAConsistentScene()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("restore.xs", RestoreSource)]);
        uint[] words = SceneBinary.ToWords(SceneBinary.Write(SmallScene(HeldEntities)));
        uint[] counts = GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            var totalsId = new OutboxId<uint>("totals");
            world.Bridge.ReadOutbox(totalsId);
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            world.Snapshot(6);
            Frame(device, world, target, ref run);
            // Stream the file, then let one more frame spawn every entity and apply the first batch only.
            uint capacity = (uint)Math.Max(64L, SpineScene.LoadScratchWords(words.Length));
            world.ReserveSceneScratch((int)capacity);
            world.Bridge.ReadOutbox(SceneOut);
            world.Bridge.ReadOutbox(RequestOut);
            const int Chunk = 512;
            int sent = 0;
            while (sent < words.Length)
            {
                int n = Math.Min(Chunk, words.Length - sent);
                uint[] message = sent == 0
                    ? SpineScene.RequestLoad(70u, SpineScene.OpLoad, 1u, 0u, (uint)words.Length, capacity, words.AsSpan(0, n))
                    : SpineScene.RequestChunk(70u, (uint)sent, words.AsSpan(sent, n));
                sent += n;
                Frame(device, world, target, ref run, message);
            }
            Frame(device, world, target, ref run);
            Assert.That(Response(world) is { Number: 70u }, Is.False, "the load is still applying its later batches");
            // Restore the two-entity world and let the host's reset clear the mid-load state.
            world.Restore(6);
            Frame(device, world, target, ref run, SpineScene.RequestReset());
            for (int f = 0; f < 2; f++) Frame(device, world, target, ref run);
            uint[] afterRestore = world.Bridge.ReadOutbox(totalsId).ToArray();
            // A fresh load starts clean and finishes with every entity and value.
            SpineScene.Response loaded = Load(device, world, target, ref run, 71u, SpineScene.OpLoad, 1u, 0u, words, chunkSize: Chunk);
            Assert.That(loaded.Ok, Is.True, SpineScene.Describe(loaded));
            Assert.That(loaded.A, Is.EqualTo((uint)HeldEntities));
            Frame(device, world, target, ref run);
            uint[] afterLoad = world.Bridge.ReadOutbox(totalsId).ToArray();
            uint[] result = [.. afterRestore.Take(3), .. afterLoad.Take(3)];
            return result;
        });
        Assert.That(counts[0], Is.EqualTo(0u), "the cancelled load left no Small entity behind");
        Assert.That(counts[1], Is.EqualTo(0u));
        Assert.That(counts[2], Is.EqualTo(32770u), "the restored world's next id is its snapshot's (two entities spawned)");
        Assert.That(counts[3], Is.EqualTo((uint)HeldEntities), "a fresh load after the restore completes");
        Assert.That(counts[4], Is.EqualTo((uint)(HeldEntities * (HeldEntities - 1) / 2)));
        Assert.That(counts[5], Is.EqualTo(32770u + (uint)HeldEntities));
    }

    private static SceneDocument SmallScene(int count)
    {
        List<SceneEntity> entities = [];
        for (int i = 0; i < count; i++)
            entities.Add(new SceneEntity(0u, 0u,
                [new SceneComponentData("Small", [new SceneFieldData("v", "uint", [(uint)i])])], [], []));
        return new SceneDocument(1u, entities);
    }

    /// <summary>
    /// Loads <paramref name="words"/> as a held world does: frames that stream chunks restore the held snapshot and run
    /// the held frame again; frames that apply batches commit (snapshot forward) so they accumulate.
    /// </summary>
    private static (SpineScene.Response Response, int Streams, int Commits) HeldLoad(GraphicsDevice device, ISpineWorld world,
        Texture target, ref long run, uint number, uint sceneId, uint[] words, int holdSlot, int chunkSize = 256)
    {
        uint capacity = (uint)Math.Max(64L, SpineScene.LoadScratchWords(words.Length));
        world.ReserveSceneScratch((int)capacity);
        world.Snapshot(holdSlot);
        Frame(device, world, target, ref run);
        world.Bridge.ReadOutbox(SceneOut);
        world.Bridge.ReadOutbox(RequestOut);
        int sent = 0, streams = 0, commits = 0;
        bool applying = false;
        for (int guard = 0; guard < 10000; guard++)
        {
            uint[]? message = null;
            if (sent == 0)
            {
                int n = Math.Min(chunkSize, words.Length);
                message = SpineScene.RequestLoad(number, SpineScene.OpLoad, sceneId, 0u, (uint)words.Length, capacity, words.AsSpan(0, n));
                sent = n;
            }
            else if (sent < words.Length)
            {
                int n = Math.Min(chunkSize, words.Length - sent);
                message = SpineScene.RequestChunk(number, (uint)sent, words.AsSpan(sent, n));
                sent += n;
            }
            bool nextApplying = sent >= words.Length;
            if (!applying)
            {
                world.Restore(holdSlot);
                streams++;
            }
            else
                world.Snapshot(holdSlot);
            Frame(device, world, target, ref run, message);
            if (nextApplying)
                commits++;
            applying = nextApplying;
            if (Response(world) is { } r && r.Number == number && (r.Ok || r.IsError))
                return (r, streams, commits);
        }
        throw new InvalidOperationException("held load didn't finish");
    }
}
