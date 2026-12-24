using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang;
using static Xanadu.Slang.Tests.SpineSceneTestHost;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What a scene file keeps of its entities' shape (Docs/xslang/spine.md §9.4i): fields that are arrays, matrices, structs,
/// enums and halves; the scenes nested in it; the tree across entities it leaves out; and the order of siblings however
/// many batches a load takes.
/// </summary>
[TestFixture]
public sealed class SpineSceneShapeGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static string Fields(int slots, string setup) => $$"""
        indexed component SceneId { uint scene; }
        static const uint Slots = {{slots}}u;
        enum Mood { Calm, Cross = 7 }
        struct Slot { uint item; float2 at; };
        struct Stats { int hp = 3; Slot held; };
        [Saved] component Rich {
            float4x4 pose;
            float2x3 skew;
            uint bag[Slots];
            Slot slots[2];
            Stats stats;
            Mood mood;
            half2 soft;
            bool3 flags;
            Entity friends[2];
        }
        outbox uint4 seen[16];
        void Start() { Setup(); }
        void Setup() { {{setup}} }
        void Report(Entity e, in Rich r)
        {
            if (r.mood != Mood.Cross) return;
            seen[0] = uint4(asuint(r.pose[0][1]), asuint(r.pose[3][2]), asuint(r.skew[1][2]), uint(r.mood));
            seen[1] = uint4(r.bag[0], r.bag[2], Slots > 3u ? r.bag[Slots - 1u] : 0u, r.slots[1].item);
            seen[2] = uint4(asuint(r.slots[1].at.y), uint(r.stats.hp), r.stats.held.item, asuint(float(r.soft.y)));
            seen[3] = uint4(r.flags.x ? 1u : 0u, r.flags.y ? 1u : 0u, r.flags.z ? 1u : 0u, e.id);
            seen[4] = uint4(r.friends[0].id, r.friends[1].id, 0u, 0u);
        }
        """;

    private const string RichSetup = """
        cmd.Spawn(SceneId(1), Rich(soft: half2(0.25h, 0.5h)));
            cmd.Spawn(SceneId(1));
        """;

    private const string RichFill = """

        void Frame() { Fill(); Report(); }
        void Fill(ref Rich r)
        {
            if (r.mood == Mood.Cross) return;
            for (uint i = 0u; i < 4u; i++) for (uint j = 0u; j < 4u; j++) r.pose[i][j] = float(i * 4u + j);
            for (uint i = 0u; i < 2u; i++) for (uint j = 0u; j < 3u; j++) r.skew[i][j] = float(i * 3u + j) + 0.5;
            r.bag[0] = 11u; r.bag[1] = 12u; r.bag[2] = 13u;
            r.slots[1].item = 21u; r.slots[1].at = float2(1.0, 2.0);
            r.stats.hp = -4; r.stats.held.item = 31u;
            r.mood = Mood.Cross;
            r.flags = bool3(true, false, true);
            r.friends[0] = entityOf(32769u); r.friends[1] = entityOf(32768u);
        }
        """;

    [Test]
    public void ArraysMatricesStructsEnumsAndHalvesRoundTripAndAnArrayMayGrow()
    {
        SpinePlan from = SpineBackend.CompileFrames([("from.xs", Fields(3, RichSetup) + RichFill)]);
        SpinePlan to = SpineBackend.CompileFrames([("to.xs", Fields(5, "cmd.Spawn(SceneId(9));") + "\nvoid Frame() { Report(); }\n")]);
        Assert.That(from.Saved.Components.Single().Fields.Select(f => (f.Name, f.Type)), Is.EqualTo(new[]
        {
            ("pose", "float4x4"), ("skew", "float2x3"), ("bag", "uint"), ("slots.item", "uint"), ("slots.at", "float2"),
            ("stats.hp", "int"), ("stats.held.item", "uint"), ("stats.held.at", "float2"), ("mood", "uint"), ("soft", "half2"),
            ("flags", "bool3"), ("friends", "Entity"),
        }));
        Row[] seen = GpuSpine.Require().Run([from, to], device =>
        {
            using Texture target = Target(device);
            SceneDocument file = SaveOf(device, target, from, 1u);
            IReadOnlyList<SceneFieldData> fields = file.Entities[0].Components.Single().Fields;
            Assert.That(fields.Single(f => f.Name == "bag").Words, Is.EqualTo(new[] { 11u, 12u, 13u }));
            Assert.That(fields.Single(f => f.Name == "friends").Words, Is.EqualTo(new[] { 2u, 1u }));
            return RowsAfterLoad(device, target, to, file, 1u, SpineScene.OpLoad, 0u, 8);
        });
        static uint F(float v) => BitConverter.SingleToUInt32Bits(v);
        Assert.That(seen[0], Is.EqualTo(new Row(F(1f), F(14f), F(5.5f), 7u)));
        Assert.That(seen[1], Is.EqualTo(new Row(11u, 13u, 0u, 21u)), "a longer array takes the elements the file has");
        Assert.That(seen[2], Is.EqualTo(new Row(F(2f), unchecked((uint)-4), 31u, F(0.5f))));
        Assert.That(seen[3], Is.EqualTo(new Row(1u, 0u, 1u, 32769u)));
        Assert.That(seen[4], Is.EqualTo(new Row(32770u, 32769u, 0u, 0u)), "an array of entities is remapped to the new ids");
    }

    [TestCase("Texture2D t;", "t is Texture2D")]
    [TestCase("uint grid[2][2];", "can't read")]
    [TestCase("Row rows[2];", "array inside an array")]
    public void AFieldASceneCantKeepIsNamed(string field, string problem) =>
        Assert.That(() => SpineBackend.CompileFrames([("bad.xs", $$"""
            indexed component SceneId { uint scene; }
            struct Row { float cells[4]; };
            [Saved] component Bad { {{field}} }
            void Frame() { Run(); }
            void Run(Entity e, in SceneId s) { }
            """)]), Throws.InstanceOf<XsError>().With.Message.Contains(problem));

    private const string Nested = """
        indexed component SceneId { uint scene; }
        [Saved] component Name { uint name; }
        outbox uint4 seen[16];
        void Start() { if (SEED) Setup(); }
        void Setup()
        {
            Entity root = cmd.Spawn(SceneId(1), Name(1));
            Entity loose = cmd.Spawn(Name(99));
            Entity below = cmd.Spawn(SceneId(1), Name(2));
            Entity inner = cmd.Spawn(SceneId(4), Name(3));
            Entity deep = cmd.Spawn(SceneId(4), Name(4));
            Entity apart = cmd.Spawn(SceneId(4), Name(5));
            Entity first = cmd.Spawn(SceneId(1), Name(6));
            cmd.AddChild(root, first, 0);
            cmd.AddChild(root, loose, 1);
            cmd.AddChild(root, inner, 2);
            cmd.AddChild(loose, below);
            cmd.AddChild(inner, deep);
        }
        void Frame() { Report(); }
        void Report(Entity e, in Name n, in SceneId s)
        {
            Entity up = parentOf(e);
            seen[n.name] = uint4(s.scene, up == ENTITY_NONE ? 0 : at<Name>(up)->name, childIndex(e), childCount(e));
        }
        """;

    [Test]
    public void ANestedSceneIsKeptAndTheTreeClosesOverWhatIsLeftOut()
    {
        SpinePlan from = SpineBackend.CompileFrames([("from.xs", Nested.Replace("SEED", "true"))]);
        SpinePlan to = SpineBackend.CompileFrames([("to.xs", Nested.Replace("SEED", "false"))]);
        Row[] seen = GpuSpine.Require().Run([from, to], device =>
        {
            using Texture target = Target(device);
            SceneDocument file = SaveOf(device, target, from, 1u);
            Assert.That(file.Entities, Has.Count.EqualTo(5), "the other scene's entity outside this one's tree is not in the file");
            Assert.That(file.Entities.Select(e => e.SceneId), Is.EqualTo(new[] { 0u, 0u, 4u, 4u, 0u }));
            return RowsAfterLoad(device, target, to, file, 8u, SpineScene.OpLoad, 0u, 7);
        });
        Assert.That(seen[1], Is.EqualTo(new Row(8u, 0u, 0u, 3u)));
        Assert.That(seen[6], Is.EqualTo(new Row(8u, 1u, 0u, 0u)));
        Assert.That(seen[2], Is.EqualTo(new Row(8u, 1u, 1u, 0u)), "it hangs on its nearest kept ancestor, where the branch it was on sat");
        Assert.That(seen[3], Is.EqualTo(new Row(4u, 1u, 2u, 1u)), "a nested scene's entities keep their scene");
        Assert.That(seen[4], Is.EqualTo(new Row(4u, 3u, 0u, 0u)));
        Assert.That(seen[5], Is.EqualTo(default(Row)));
    }

    private const int Siblings = 900;

    private const string Order = """
        world { commands: 512 }
        indexed component SceneId { uint scene; }
        [Saved] component Place { uint place; }
        outbox uint wrong[4];
        singleton Seen { uint bad; uint all; }
        void Start() { Setup(); }
        void Setup() { Entity holder = cmd.Spawn(); cmd.SpawnChild(holder); }
        void Frame() { Clear(); Check(); Dump(); }
        void Clear() { Seen.bad = 0; Seen.all = 0; }
        void Check(Entity e, in Place p) { Seen.all++; if (childIndex(e) != p.place) Seen.bad++; }
        void Dump() { wrong[0] = Seen.bad; wrong[1] = Seen.all; }
        """;

    [TestCase(SpineScene.OpLoad)]
    [TestCase(SpineScene.OpInstance)]
    public void SiblingsKeepTheirOrderOverManyBatches(uint op)
    {
        // Their file order is far from their sibling order, with gaps, so each batch holds some of every part of the run.
        List<SceneEntity> entities = [];
        bool instance = op == SpineScene.OpInstance;
        if (!instance)
            entities.Add(new SceneEntity(0u, 0u, [], [], []));
        for (uint i = 0; i < Siblings; i++)
        {
            uint place = i * 7u % Siblings;
            entities.Add(new SceneEntity(instance ? 0u : 1u, place * 3u + 5u,
                [new SceneComponentData("Place", [new SceneFieldData("place", "uint", [instance ? place + 1u : place])])], [], []));
        }
        SpinePlan plan = SpineBackend.CompileFrames([("order.xs", Order)]);
        uint[] wrong = GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            var id = new OutboxId<uint>("wrong");
            world.Bridge.ReadOutbox(id);
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            SpineScene.Response loaded = Load(device, world, target, ref run, 1u, op, 2u, instance ? 32768u : 0u,
                SceneBinary.ToWords(SceneBinary.Write(new SceneDocument(2u, entities))));
            Assert.That(loaded.Ok, Is.True, SpineScene.Describe(loaded));
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            return world.Bridge.ReadOutbox(id).ToArray();
        });
        Assert.That(wrong[1], Is.EqualTo((uint)Siblings));
        Assert.That(wrong[0], Is.Zero, "children out of their place");
    }

    private static SceneDocument SaveOf(GraphicsDevice device, Texture target, SpinePlan plan, uint scene)
    {
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        long run = 0;
        for (int f = 0; f < 5; f++) Frame(device, world, target, ref run);
        (uint[]? words, SpineScene.Response? error, _) = Save(device, world, target, ref run, 1u, scene);
        Assert.That(error, Is.Null, error is { } e ? SpineScene.Describe(e) : "");
        return SceneBinary.ReadWords(words!);
    }

    private static Row[] RowsAfterLoad(GraphicsDevice device, Texture target, SpinePlan plan, SceneDocument file, uint scene, uint op, uint parent, int rows)
    {
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        var id = new OutboxId<Row>("seen");
        world.Bridge.ReadOutbox(id);
        long run = 0;
        for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
        SpineScene.Response loaded = Load(device, world, target, ref run, 2u, op, scene, parent, SceneBinary.ToWords(SceneBinary.Write(file)));
        Assert.That(loaded.Ok, Is.True, SpineScene.Describe(loaded));
        for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
        return world.Bridge.ReadOutbox(id)[..rows].ToArray();
    }
}
