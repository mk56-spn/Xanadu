using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The collision system on the Spine (Assets/Shaders/Spine/engine/collide.xs): candidate pairs and narrow phase
/// against a CPU brute force over a few thousand random shapes, started/stayed/ended sequences, despawn ending
/// contacts, layer masks and deterministic event order.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineCollisionGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    private static readonly string SpineDir = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Spine");

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static SpinePlan Compile(string src) => SpineModules.CompileWithImports([("app.xs", src)], SpineDir);

    private static Texture Target(GraphicsDevice device) => Texture.Create2D(device, "spine:collide-test-target", 64, 64,
        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);

    private static void Frame(GraphicsDevice device, ISpineWorld world, Texture target, ref long run)
    {
        CommandBuffer commands = device.AcquireCommandBuffer();
        world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run * 0.016f, 0.016f, 0f));
        Fence fence = device.SubmitAndAcquireFence(commands);
        device.WaitForFence(fence);
        run++;
        world.Listen(run - 1);
    }

    [Test]
    public void TheModuleCompiles()
    {
        const string src = """
            use engine.collide;
            system setup once {
                let e = spawn;
                add Position(at: float3(0.0)) to e;
                add Circle(radius: 1.0) to e;
            }
            system on_start each event c of CollisionStarted { float d = c.depth; }
            """;
        SpinePlan plan = Compile(src);
        Assert.That(plan.Doll1Steps.Select(s => s.Name), Has.Some.Contains("collide"));
    }

    [Test]
    public void StartedStayedEndedAndDespawn()
    {
        const string src = """
            use engine.collide;
            outbox uint4 logStarted[64];
            outbox uint4 logStayed[64];
            outbox uint4 logEnded[64];
            outbox uint4 logNormal[64];

            system setup once {
                list uint made[4];
                if (made[0] != 0u) return;
                let a = spawn;
                add Position(at: float3(0.0, 0.0, 0.0)) to a;
                add Circle(radius: 1.0) to a;
                let b = spawn;
                add Position(at: float3(1.5, 0.0, 0.0)) to b;
                add Circle(radius: 1.0) to b;
                let c = spawn;
                add Position(at: float3(10.0, 0.0, 0.0)) to c;
                add Circle(radius: 1.0) to c;
                let d = spawn;
                add Position(at: float3(11.0, 0.0, 0.0)) to d;
                add Circle(radius: 1.0) to d;
                made[0] = a.id;
                made[1] = b.id;
                made[2] = c.id;
                made[3] = d.id;
            }

            system drive once {
                if (frameIndex == 4u) {
                    Entity b = entityOf(setup.made[1]);
                    at<Position>(b)->at = float3(6.0, 0.0, 0.0);
                    Entity c = entityOf(setup.made[2]);
                    despawn c;
                }
                if (frameIndex == 6u) {
                    Entity b = entityOf(setup.made[1]);
                    at<Position>(b)->at = float3(1.5, 0.0, 0.0);
                }
            }

            system on_start each event c of CollisionStarted {
                logStarted[_tid.x] = uint4(frameIndex + 1u, c.a.id, c.b.id, asuint(c.depth));
                logNormal[_tid.x] = uint4(frameIndex + 1u, asuint(c.normal.x), asuint(c.normal.y), asuint(c.normal.z));
            }
            system on_stay each event c of CollisionStayed {
                logStayed[_tid.x] = uint4(frameIndex + 1u, c.a.id, c.b.id, 0u);
            }
            system on_end each event c of CollisionEnded {
                logEnded[_tid.x] = uint4(frameIndex + 1u, c.a.id, c.b.id, 0u);
            }
            """;
        SpinePlan plan = Compile(src);
        var started = new OutboxId<Row>("logStarted");
        var stayed = new OutboxId<Row>("logStayed");
        var ended = new OutboxId<Row>("logEnded");
        var normal = new OutboxId<Row>("logNormal");
        var perFrame = new Dictionary<uint, (List<Row> S, List<Row> St, List<Row> E, List<Row> N)>();
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            world.Bridge.ReadOutbox(started);
            world.Bridge.ReadOutbox(stayed);
            world.Bridge.ReadOutbox(ended);
            world.Bridge.ReadOutbox(normal);
            long run = 0;
            for (int f = 0; f <= 9; f++)
            {
                Frame(device, world, target, ref run);
                Row[] s = world.Bridge.ReadOutbox(started).ToArray();
                Row[] st = world.Bridge.ReadOutbox(stayed).ToArray();
                Row[] en = world.Bridge.ReadOutbox(ended).ToArray();
                Row[] nr = world.Bridge.ReadOutbox(normal).ToArray();
                uint tag = (uint)f + 1u;
                perFrame[tag] = (
                    s.Where(r => r.X == tag).ToList(),
                    st.Where(r => r.X == tag).ToList(),
                    en.Where(r => r.X == tag).ToList(),
                    nr.Where(r => r.X == tag).ToList());
            }
            return 0;
        });
        // Entities: a 32768, b 32769, c 32770, d 32771.
        List<Row> Start(uint tag) => perFrame[tag].S;
        List<Row> Stay(uint tag) => perFrame[tag].St;
        List<Row> End(uint tag) => perFrame[tag].E;

        Assert.That(Start(2).Select(r => (r.Y, r.Z)), Is.EqualTo(new[] { (32768u, 32769u), (32770u, 32771u) }));
        Assert.That(Start(1), Is.Empty);
        // First contact normal and depth: circles at x=0 and x=1.5, r=1 -> normal +x, depth 0.5.
        Row n0 = perFrame[2].N[0];
        Assert.That(BitConverter.UInt32BitsToSingle(n0.Y), Is.EqualTo(1f).Within(1e-5f));
        Assert.That(BitConverter.UInt32BitsToSingle(n0.Z), Is.EqualTo(0f).Within(1e-5f));
        Assert.That(BitConverter.UInt32BitsToSingle(Start(2)[0].W), Is.EqualTo(0.5f).Within(1e-5f));

        Assert.That(Stay(1), Is.Empty);
        Assert.That(Stay(3).Select(r => (r.Y, r.Z)), Is.EqualTo(new[] { (32768u, 32769u), (32770u, 32771u) }));
        Assert.That(Stay(5).Select(r => (r.Y, r.Z)), Is.EqualTo(new[] { (32768u, 32769u), (32770u, 32771u) }));
        // B moved away and C despawned at frame 4: frame 5 ends both contacts.
        Assert.That(End(6).Select(r => (r.Y, r.Z)), Is.EqualTo(new[] { (32768u, 32769u), (32770u, 32771u) }));
        Assert.That(Start(5), Is.Empty);
        // B returned at frame 6: frame 7 starts the contact again.
        Assert.That(Start(8).Select(r => (r.Y, r.Z)), Is.EqualTo(new[] { (32768u, 32769u) }));
        Assert.That(Stay(9).Select(r => (r.Y, r.Z)), Is.EqualTo(new[] { (32768u, 32769u) }));
        Assert.That(End(7), Is.Empty);
    }

    [Test]
    public void LayerAndMaskBitsFilterPairs()
    {
        const string src = """
            use engine.collide;
            outbox uint2 pairs[32];

            system setup once {
                list uint made[1];
                if (made[0] != 0u) return;
                // A/B accept each other: (1 & 1) and (2 & 2).
                let a = spawn;
                add Position(at: float3(0.0, 0.0, 0.0)) to a;
                add Circle(radius: 2.0) to a;
                add CollisionLayer(layer: 1u, mask: 2u) to a;
                let b = spawn;
                add Position(at: float3(0.5, 0.0, 0.0)) to b;
                add Circle(radius: 2.0) to b;
                add CollisionLayer(layer: 2u, mask: 1u) to b;
                // C overlaps both but its layer bit is in neither mask.
                let c = spawn;
                add Position(at: float3(0.25, 0.0, 0.0)) to c;
                add Circle(radius: 2.0) to c;
                add CollisionLayer(layer: 4u, mask: 0xFu) to c;
                // D/E overlap by position, but E's mask lacks D's layer.
                let d = spawn;
                add Position(at: float3(20.0, 0.0, 0.0)) to d;
                add Circle(radius: 2.0) to d;
                add CollisionLayer(layer: 1u, mask: 1u) to d;
                let e = spawn;
                add Position(at: float3(20.5, 0.0, 0.0)) to e;
                add Circle(radius: 2.0) to e;
                add CollisionLayer(layer: 2u, mask: 2u) to e;
                made[0] = 1u;
            }

            system on_start each event c of CollisionStarted {
                pairs[_tid.x] = uint2(c.a.id, c.b.id);
            }
            """;
        SpinePlan plan = Compile(src);
        var pairsId = new OutboxId<Row>("pairs");
        Row[] rows = GpuSpine.Require().Run(device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            world.Bridge.ReadOutbox(pairsId);
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            return world.Bridge.ReadOutbox(pairsId).ToArray();
        });
        var found = rows.Where(r => r.X != 0u).Select(r => (r.X, r.Y)).ToList();
        Assert.That(found, Is.EqualTo(new[] { (32768u, 32769u) }));
    }

    [Test]
    public void RandomShapesMatchBruteForce()
    {
        const int Count = 3000;
        var shapes = SpineCollisionShapes.Random(Count, seed: 12345u);
        Row[] inboxRows = Pack(shapes);
        string src = ShapeSource();
        SpinePlan plan = Compile(src);
        var startedId = new OutboxId<Row>("started");
        Row[] rows = GpuSpine.Require().Run(device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            world.Bridge.ReadOutbox(startedId);
            inboxRows.AsSpan().CopyTo(world.Bridge.WriteInbox(new InboxId<Row>("shapeIn"), inboxRows.Length));
            long run = 0;
            for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
            return world.Bridge.ReadOutbox(startedId).ToArray();
        });
        List<(uint, uint)> gpu = rows.Where(r => r.X != 0u).Select(r => (r.X, r.Y)).ToList();
        var expected = SpineCollisionShapes.BruteForce(shapes);
        Assert.That(expected, Has.Count.GreaterThan(100), "the random set has contacts to find");
        Assert.That(gpu.Count, Is.EqualTo(expected.Count), "contact pair count");
        Assert.That(gpu, Is.EqualTo(expected), "contacts sorted by (a.id, b.id)");
        // Order is ascending entity id pair.
        for (int i = 1; i < gpu.Count; i++)
            Assert.That(gpu[i].Item1 > gpu[i - 1].Item1 || (gpu[i].Item1 == gpu[i - 1].Item1 && gpu[i].Item2 > gpu[i - 1].Item2), Is.True);
    }

    [Test]
    public void EventOrderIsDeterministicAcrossRuns()
    {
        const int Count = 800;
        var shapes = SpineCollisionShapes.Random(Count, seed: 777u);
        Row[] inboxRows = Pack(shapes);
        SpinePlan plan = Compile(ShapeSource());
        Row[][] RunTwice()
        {
            var startedId = new OutboxId<Row>("started");
            return [GpuSpine.Require().Run(device => RunOnce(device, plan, inboxRows, startedId)),
                GpuSpine.Require().Run(device => RunOnce(device, plan, inboxRows, startedId))];
        }
        Row[][] runs = RunTwice();
        Assert.That(runs[0].Any(r => r.X != 0u), Is.True);
        Assert.That(runs[1], Is.EqualTo(runs[0]));
    }

    private static Row[] RunOnce(GraphicsDevice device, SpinePlan plan, Row[] inboxRows, OutboxId<Row> startedId)
    {
        using Texture target = Target(device);
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        world.Bridge.ReadOutbox(startedId);
        inboxRows.AsSpan().CopyTo(world.Bridge.WriteInbox(new InboxId<Row>("shapeIn"), inboxRows.Length));
        long run = 0;
        for (int f = 0; f < 4; f++) Frame(device, world, target, ref run);
        return world.Bridge.ReadOutbox(startedId).ToArray();
    }

    private static Row[] Pack(SpineCollisionShapes.Shape[] shapes) =>
        [.. SpineCollisionShapes.Pack(shapes).Select(r => new Row(r.X, r.Y, r.Z, r.W))];

    private static string ShapeSource() => """
        use engine.collide;
        inbox uint4 shapeIn[16384];
        outbox uint4 started[16384];

        system setup once {
            list uint built[1];
            if (built[0] != 0u) return;
            built[0] = 1u;
            uint n = shapeIn.count / 3u;
            for (uint i = 0u; i < n; i++) {
                uint4 r0 = shapeIn[i * 3u];
                uint4 r1 = shapeIn[i * 3u + 1u];
                uint4 r2 = shapeIn[i * 3u + 2u];
                float3 at = float3(asfloat(r0.x), asfloat(r0.y), asfloat(r0.z));
                uint kind = r0.w;
                let e = spawn;
                add Position(at: at) to e;
                if (kind == 0u) add Circle(radius: asfloat(r1.x)) to e;
                else if (kind == 1u) add Box2D(half: float2(asfloat(r1.x), asfloat(r1.y))) to e;
                else if (kind == 2u) add Sphere(radius: asfloat(r1.x)) to e;
                else add Box3D(half: float3(asfloat(r1.x), asfloat(r1.y), asfloat(r1.z))) to e;
                add CollisionLayer(layer: r2.x, mask: r2.y) to e;
            }
        }

        system on_start each event c of CollisionStarted {
            if (_tid.x < 16384u) started[_tid.x] = uint4(c.a.id, c.b.id, asuint(c.depth), 0u);
        }
        """;


    [Test]
    public void ThreeDimensionalShapesAndNormals()
    {
        const string src = """
            use engine.collide;
            outbox uint4 info[8];
            system setup once {
                list uint made[1];
                if (made[0] != 0u) return;
                made[0] = 1u;
                let a = spawn;
                add Position(at: float3(0.0, 0.0, 0.0)) to a;
                add Sphere(radius: 1.0) to a;
                let b = spawn;
                add Position(at: float3(1.5, 0.0, 0.0)) to b;
                add Box3D(half: float3(1.0, 1.0, 1.0)) to b;
                let c = spawn;
                add Position(at: float3(10.0, 0.0, 0.0)) to c;
                add Box3D(half: float3(1.0, 1.0, 1.0)) to c;
                let d = spawn;
                add Position(at: float3(10.0, 1.5, 0.0)) to d;
                add Sphere(radius: 1.0) to d;
                let e = spawn;
                add Position(at: float3(20.0, 0.0, 0.0)) to e;
                add Sphere(radius: 1.0) to e;
                let f = spawn;
                add Position(at: float3(20.0, 0.0, 1.5)) to f;
                add Sphere(radius: 1.0) to f;
            }
            system on_start each event c of CollisionStarted {
                info[_tid.x] = uint4(asuint(c.normal.x), asuint(c.normal.y), asuint(c.normal.z), asuint(c.depth));
            }
            """;
        SpinePlan plan = Compile(src);
        var infoId = new OutboxId<Row>("info");
        Row[] rows = GpuSpine.Require().Run(device =>
        {
            using Texture target = Target(device);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            world.Bridge.ReadOutbox(infoId);
            long run = 0;
            for (int f = 0; f < 3; f++) Frame(device, world, target, ref run);
            return world.Bridge.ReadOutbox(infoId).ToArray()[..3];
        });
        static void Check(Row row, float nx, float ny, float nz, float depth)
        {
            static float F(uint u) => BitConverter.UInt32BitsToSingle(u);
            Assert.That(F(row.X), Is.EqualTo(nx).Within(1e-4f));
            Assert.That(F(row.Y), Is.EqualTo(ny).Within(1e-4f));
            Assert.That(F(row.Z), Is.EqualTo(nz).Within(1e-4f));
            Assert.That(F(row.W), Is.EqualTo(depth).Within(1e-4f));
        }
        Check(rows[0], 1f, 0f, 0f, 0.5f);
        Check(rows[1], 0f, 1f, 0f, 0.5f);
        Check(rows[2], 0f, 0f, 1f, 0.5f);
    }
}
