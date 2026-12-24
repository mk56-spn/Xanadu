using System;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Index builds on the GPU (Docs/xslang/spine.md §9.4h): lookups over thousands of entities spanning several build
/// workgroups, rebuilds after in-place, pointer, add/remove, despawn and relation changes, and numeric ordering.
/// </summary>
[TestFixture]
public sealed class SpineIndexGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void LookupsSpanWorkgroupsAndRebuildOnEveryKindOfChange()
    {
        const string src = """
            indexed component Team { uint team; }
            outbox uint4 seen[16];
            singleton Seeded { uint ids[4]; }
            void Start() { Seed(); }
            void Seed()
            {
                for (uint i = 0; i < 5000; i++) {
                    Entity e = cmd.Spawn(Team((i * 7) % 13));
                    if (i < 4) Seeded.ids[i] = e.id;
                }
            }
            void Frame() { Report(); }
            void Report()
            {
                if (frameIndex == 2u) {
                    uint total = 0u;
                    for (uint v = 0u; v < 13u; v++) total += indexCount<Team>(v);
                    seen[0] = uint4(total, uint(indexValueCount<Team>()), indexRangeCount<Team>(3u, 6u), indexCount<Team>(5u));
                    seen[1] = uint4(indexEntity<Team>(5u, 0u).id, indexEntity<Team>(5u, 1u).id, indexEntity<Team>(5u, 999u).id, indexValue<Team>(0u));
                    seen[2] = uint4(indexValue<Team>(4u), indexValue<Team>(12u), indexValue<Team>(13u), indexCount<Team>(99u));
                }
                if (frameIndex == 4u) {
                    Entity e0 = entityOf(Seeded.ids[0]);
                    Entity e1 = entityOf(Seeded.ids[1]);
                    Entity e2 = entityOf(Seeded.ids[2]);
                    Entity e3 = entityOf(Seeded.ids[3]);
                    cmd.Add(e0, Team(100));
                    at<Team>(e1)->team = 200u;
                    cmd.Remove(e2, Team);
                    cmd.Delete(e3);
                    cmd.Spawn(Team(5));
                }
                if (frameIndex == 6u) {
                    seen[4] = uint4(indexCount<Team>(0u), indexCount<Team>(1u), indexCount<Team>(8u), indexCount<Team>(5u));
                    seen[5] = uint4(indexCount<Team>(100u), indexCount<Team>(200u), uint(indexValueCount<Team>()), indexValue<Team>(13u));
                    seen[6] = uint4(indexValue<Team>(14u), indexEntity<Team>(0u, 0u).id, indexEntity<Team>(100u, 0u).id, indexEntity<Team>(200u, 0u).id);
                    seen[7] = uint4(indexRangeCount<Team>(100u, 200u), indexRangeCount<Team>(0u, 12u), 0u, 0u);
                    seen[8] = uint4(Seeded.ids[0], Seeded.ids[1], Seeded.ids[2], Seeded.ids[3]);
                }
            }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 16);
        int[] counts = new int[13];
        uint[] firstTwo = new uint[13];
        int[] seenCount = new int[13];
        for (int i = 0; i < 5000; i++)
            counts[(i * 7) % 13]++;
        for (int i = 0; i < 5000; i++)
        {
            int v = (i * 7) % 13;
            if (seenCount[v] < 2) firstTwo[v] = (uint)(32768 + i + seenCount[v]++ * 0);
        }
        // First and second ascending ids of value 5.
        uint[] fives = [.. Enumerable.Range(0, 5000).Where(i => (i * 7) % 13 == 5).Take(2).Select(i => (uint)(32768 + i))];
        uint range36 = (uint)(counts[3] + counts[4] + counts[5] + counts[6]);
        Assert.That(rows[0], Is.EqualTo(new Row(5000u, 13u, range36, (uint)counts[5])));
        Assert.That(rows[1], Is.EqualTo(new Row(fives[0], fives[1], 0xFFFFFFFFu, 0u)));
        Assert.That(rows[2], Is.EqualTo(new Row(4u, 12u, 0u, 0u)));

        uint id0 = rows[8].X;
        Assert.That(rows[8].Y, Is.EqualTo(id0 + 1u));
        Assert.That(rows[4], Is.EqualTo(new Row((uint)counts[0] - 1u, (uint)counts[1] - 1u, (uint)counts[8] - 1u, (uint)counts[5] + 1u)));
        Assert.That(rows[5], Is.EqualTo(new Row(1u, 1u, 15u, 100u)));
        Assert.That(rows[6], Is.EqualTo(new Row(200u, id0 + 13u, id0, id0 + 1u)));
        Assert.That(rows[7], Is.EqualTo(new Row(2u, 4997u, 0u, 0u)));
    }

    [Test]
    public void LinkAndRelationIndexesRebuildOnChange()
    {
        const string src = """
            link component Owner { Entity target; }
            relation Aim[64] by target { Entity target; uint mark; }
            outbox uint4 seen[12];
            singleton Made { Entity a; Entity b; Entity c; }
            void Start() { Setup(); }
            void Setup()
            {
                Entity a = cmd.Spawn(); Entity b = cmd.Spawn(); Entity c = cmd.Spawn();
                cmd.Add(a, Owner(b), Aim(b, 1));
                cmd.Add(c, Owner(b));
                Made.a = a; Made.b = b; Made.c = c;
            }
            void Frame() { Report(); }
            void Report()
            {
                Entity a = Made.a, b = Made.b, c = Made.c;
                if (frameIndex == 2u) {
                    seen[0] = uint4(incomingCount<Owner>(b), incomingCount<Owner>(c), incomingCount<Aim>(b), incomingCount<Aim>(c));
                    seen[1] = uint4(uint(indexValueCount<Owner>()), indexValue<Owner>(0u).id, uint(indexValueCount<Aim>()), indexValue<Aim>(0u).id);
                    seen[2] = uint4(a.id, b.id, c.id, 0u);
                }
                if (frameIndex == 4u) {
                    at<Owner>(a)->target = c;
                    cmd.Remove(c, Owner);
                    cmd.Add(a, Aim(c, 2));
                    cmd.Remove(a, Aim(b));
                }
                if (frameIndex == 6u) {
                    seen[4] = uint4(incomingCount<Owner>(b), incomingCount<Owner>(c), incomingCount<Aim>(b), incomingCount<Aim>(c));
                    seen[5] = uint4(incomingEntity<Owner>(c, 0u).id, uint(indexValueCount<Owner>()), uint(indexValue<Owner>(0u).id), incomingEntity<Aim>(c, 0u).id);
                    seen[6] = uint4(uint(indexValueCount<Aim>()), indexValue<Aim>(0u).id, uint(incomingEntity<Aim>(c, 1u).id), 0u);
                }
            }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 16);
        uint a = rows[2].X, b = rows[2].Y, c = rows[2].Z;
        Assert.That(b, Is.EqualTo(a + 1u));
        Assert.That(c, Is.EqualTo(a + 2u));
        Assert.That(rows[0], Is.EqualTo(new Row(2u, 0u, 1u, 0u)));
        Assert.That(rows[1], Is.EqualTo(new Row(1u, b, 1u, b)));
        Assert.That(rows[4], Is.EqualTo(new Row(0u, 1u, 0u, 1u)));
        Assert.That(rows[5], Is.EqualTo(new Row(a, 1u, c, a)));
        Assert.That(rows[6], Is.EqualTo(new Row(1u, c, 0xFFFFFFFFu, 0u)));
    }

    [Test]
    public void IntAndFloatKeysOrderNumerically()
    {
        const string src = """
            indexed component Score { int score; }
            indexed component Weight { float weight; }
            outbox uint4 seen[8];
            void Start() { Setup(); }
            void Setup()
            {
                cmd.Spawn(Score(-5)); cmd.Spawn(Score(3)); cmd.Spawn(Score(-1)); cmd.Spawn(Score(0)); cmd.Spawn(Score(7));
                cmd.Spawn(Weight(-2.5)); cmd.Spawn(Weight(0.0)); cmd.Spawn(Weight(1.5)); cmd.Spawn(Weight(-10.0));
            }
            void Frame() { if (frameIndex == 2) Report(); }
            void Report()
            {
                seen[0] = uint4(asuint(indexValue<Score>(0u)), asuint(indexValue<Score>(1u)), asuint(indexValue<Score>(2u)), asuint(indexValue<Score>(3u)));
                seen[1] = uint4(asuint(indexValue<Score>(4u)), uint(indexRangeCount<Score>(-2, 3)), uint(indexCount<Score>(-1)), uint(indexCount<Score>(5)));
                seen[2] = uint4(asuint(indexValue<Weight>(0u)), asuint(indexValue<Weight>(1u)), asuint(indexValue<Weight>(2u)), asuint(indexValue<Weight>(3u)));
                seen[3] = uint4(uint(indexRangeCount<Weight>(-2.5, 0.0)), uint(indexCount<Weight>(-10.0)), 0u, 0u);
            }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 12);
        Assert.That(rows[0], Is.EqualTo(new Row(unchecked((uint)-5), unchecked((uint)-1), 0u, 3u)));
        Assert.That(rows[1], Is.EqualTo(new Row(7u, 3u, 1u, 0u)));
        Assert.That(rows[2], Is.EqualTo(new Row(BitConverter.SingleToUInt32Bits(-10f), BitConverter.SingleToUInt32Bits(-2.5f), BitConverter.SingleToUInt32Bits(0f), BitConverter.SingleToUInt32Bits(1.5f))));
        Assert.That(rows[3], Is.EqualTo(new Row(2u, 1u, 0u, 0u)));
    }

    [Test]
    public void RefColumnWriteBackRebuildsOnlyWhenChanged()
    {
        const string src = """
            indexed component Team { uint team; }
            outbox uint4 seen[4];
            void Start() { Setup(); }
            void Setup() { cmd.Spawn(Team(1)); cmd.Spawn(Team(1)); cmd.Spawn(Team(2)); }
            void Frame() { Bump(); Report(); }
            void Bump(ref Team t) { if (frameIndex == 2 && t.team == 2) t.team = 9; }
            void Report()
            {
                if (frameIndex == 1u) seen[0] = uint4(indexCount<Team>(1u), indexCount<Team>(2u), uint(indexValueCount<Team>()), 0u);
                if (frameIndex == 3u) seen[1] = uint4(indexCount<Team>(1u), indexCount<Team>(2u), indexCount<Team>(9u), uint(indexValueCount<Team>()));
            }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 12);
        Assert.That(rows[0], Is.EqualTo(new Row(2u, 1u, 2u, 0u)));
        Assert.That(rows[1], Is.EqualTo(new Row(2u, 0u, 1u, 2u)));
    }

    [Test]
    public void BuildsSkipRadixPassesWhoseDigitNeverChanges()
    {
        // Same: every key equal (no pass). Third: keys differing only in their third byte (one pass, not the first),
        // spanning blocks, entered in descending key order so a skipped or misplaced pass would leave them unsorted.
        const string src = """
            indexed component Same { uint v; }
            indexed component Third { uint v; }
            outbox uint4 seen[4];
            singleton Made { uint first; }
            void Start() { Setup(); }
            void Setup()
            {
                for (uint i = 0; i < 700; i++) {
                    Entity e = cmd.Spawn(Same(42), Third(((2 - i % 3) << 16) | 5));
                    if (i == 0) Made.first = e.id;
                }
            }
            void Frame() { if (frameIndex == 2) Report(); }
            void Report()
            {
                seen[0] = uint4(indexCount<Same>(42u), uint(indexValueCount<Same>()), indexValue<Same>(0u), indexEntity<Same>(42u, 699u).id - Made.first);
                seen[1] = uint4(uint(indexValueCount<Third>()), indexValue<Third>(0u), indexValue<Third>(1u), indexValue<Third>(2u));
                seen[2] = uint4(indexCount<Third>(5u), indexEntity<Third>(5u, 0u).id - Made.first, indexEntity<Third>(65541u, 1u).id - Made.first,
                    indexEntity<Third>(131077u, 233u).id - Made.first);
            }
            """;
        Row[] rows = RunOutbox(src, "seen", frames: 8);
        Assert.That(rows[0], Is.EqualTo(new Row(700u, 1u, 42u, 699u)), "equal keys: every entry, one value, ascending ids");
        Assert.That(rows[1], Is.EqualTo(new Row(3u, 5u, 65541u, 131077u)), "third-byte keys sort by the one pass they need");
        Assert.That(rows[2], Is.EqualTo(new Row(233u, 2u, 4u, 699u)), "within a key, ids stay ascending");
    }

    private static Row[] RunOutbox(string source, string outbox, int frames)
    {
        SpinePlan plan = SpineBackend.CompileFrames([("gpu.xs", source)]);
        return GpuSpine.Require().Run(plan, device =>
        {
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            using Texture target = Texture.Create2D(device, "spine:index-gpu-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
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
