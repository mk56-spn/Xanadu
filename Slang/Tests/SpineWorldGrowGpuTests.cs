using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A world's tables start small and grow (Docs/xslang/spine.md §10.6): a playback of more than there is room for waits for
/// it and loses nothing, whichever table was short, and the ids, commands and values grow before they are full.
/// </summary>
[TestFixture]
public sealed class SpineWorldGrowGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>A program's plan, its world with room for only so much at first.</summary>
    private static SpinePlan Compile(string source, int ids = 1 << 16, int archetypes = 64, int commands = 1 << 16)
    {
        SpinePlan plan = SpineBackend.CompileFrames([("grow.xs", source)]);
        SpineWorldLayout w = plan.World;
        return plan with { World = new(ids, w.CpuIds, w.Components, w.Kinds - w.Components, w.Queries, archetypes, commands, 1 << 20) };
    }

    private static string Kinds(int count) => string.Concat(Enumerable.Range(0, count).Select(k => $"tag Kind{k};\n"));

    [Test]
    public void APlaybackOfMoreArchetypesThanThereIsRoomForWaitsForIt() => FrameProbe.Play(Compile($$"""
        {{Kinds(9)}}
        component Number { uint value; }
        singleton Probe { uint count; uint sum; uint events; }

        void Start() { SpawnOne(); }
        [Threads(512)] void SpawnOne(uint i)
        {
            Entity e = cmd.Spawn(Number(i));
            {{string.Concat(Enumerable.Range(0, 9).Select(k => $"if ((i & {1 << k}) != 0) cmd.Add(e, Kind{k});\n"))}}
        }
        void Frame() { Reset(); Add(); Note(); }
        void Reset() { Probe.count = 0; Probe.sum = 0; }
        void Add(in Number n) { InterlockedAdd(Probe.count, 1); InterlockedAdd(Probe.sum, n.value); }
        void Note(Added<Number> a) { InterlockedAdd(Probe.events, 1); }
        """, archetypes: 16), world => Assert.That(world.Run(20)[..3], Is.EqualTo(new[] { 512u, 512u * 511u / 2u, 512u })));

    // Far more new kinds at once than one round of making them tells apart, so it takes several, each world anew.
    [Test]
    public void AThousandNewKindsAtOnceAreEachMadeOnce() => FrameProbe.Play(Compile($$"""
        {{Kinds(10)}}
        component Number { uint value; }
        singleton Probe { uint count; uint sum; }

        void Frame() { Clear(); SpawnOne(); Reset(); Add(); }
        void Clear(Entity e, Number) { cmd.Delete(e); }
        [Threads(4096)] void SpawnOne(uint i)
        {
            Entity e = cmd.Spawn(Number(i));
            {{string.Concat(Enumerable.Range(0, 10).Select(k => $"if ((i & {1 << k}) != 0) cmd.Add(e, Kind{k});\n"))}}
        }
        void Reset() { Probe.count = 0; Probe.sum = 0; }
        void Add(in Number n) { InterlockedAdd(Probe.count, 1); InterlockedAdd(Probe.sum, n.value); }
        """, archetypes: 4096, commands: 1 << 18), world =>
    {
        Assert.That(world.Run(3)[..2], Is.EqualTo(new[] { 4096u, 4096u * 4095u / 2u }));
        Assert.That(world.World.Gauges!.Caps.Single(c => c.Name == "archetypes").Used, Is.InRange(1024L, 1036L), "one of each");
    });

    [Test]
    public void APlaybackOfMoreCommandsThanItsFoldHoldsWaitsForIt()
    {
        SpinePlan plan = Compile("""
            component Number { uint value; }
            component Twice { uint value; }
            component Thrice { uint value; }
            singleton Probe { uint count; uint wrong; uint frames; }

            void Start() { SpawnOne(); }
            [Threads(50000)] void SpawnOne(uint i) { cmd.Spawn(Number(i), Twice(2 * i), Thrice(3 * i)); }
            void Frame() { Reset(); Check(); }
            void Reset() { Probe.count = 0; Probe.frames++; }
            void Check(in Number n, in Twice two, in Thrice three)
            {
                InterlockedAdd(Probe.count, 1);
                if (two.value != 2 * n.value || three.value != 3 * n.value) InterlockedAdd(Probe.wrong, 1);
            }
            """, commands: 1 << 18);
        plan = plan with { World = new(1 << 17, plan.World.CpuIds, plan.World.Components, plan.World.Kinds - plan.World.Components, plan.World.Queries, 64, 1 << 18, 4 << 20) };
        FrameProbe.Play(plan, world =>
        {
            uint[] probe = world.Run(8);
            Assert.That(probe[..2], Is.EqualTo(new[] { 50000u, 0u }));
            Assert.That(probe[2], Is.GreaterThan(3u), "the frames after it ran");
        });
    }

    [Test]
    public void ADespawnThatStripsMoreLinksThanThereAreRecordsForWaitsForThem() => FrameProbe.Play(Compile("""
        link component Aim { Entity target; }
        component Number { uint value; }
        singleton Probe { uint aimed; uint alive; uint round; Entity target; }

        void Start() { SpawnTarget(); }
        void SpawnTarget() { Entity e = cmd.Spawn(); Probe.target = e; }
        void Frame() { Reset(); if (Probe.round < 8) SpawnOne(); if (Probe.round == 9) DeleteTarget(); CountAimed(); CountAlive(); }
        void Reset() { Probe.aimed = 0; Probe.alive = 0; Probe.round++; }
        [Threads(10)] void SpawnOne(uint i) { cmd.Spawn(Number(i), Aim(Probe.target)); }
        void DeleteTarget() { cmd.Delete(Probe.target); }
        void CountAimed(in Aim a) { InterlockedAdd(Probe.aimed, 1); }
        void CountAlive(in Number n) { InterlockedAdd(Probe.alive, 1); }
        """, commands: 64), world =>
    {
        Assert.That(world.Run(7)[0], Is.GreaterThan(32u), "more aim at it than a playback has records for");
        Assert.That(world.Run(16)[..2], Is.EqualTo(new[] { 0u, 70u }));
    });

    [Test]
    public void IdsGrowBeforeTheyRunOut() => FrameProbe.Play(Compile("""
        component Number { uint value; }
        singleton Probe { uint count; uint wrong; uint round; }

        void Frame() { Reset(); if (Probe.round <= 20) SpawnOne(); Check(); }
        void Reset() { Probe.count = 0; Probe.round++; }
        [Threads(200)] void SpawnOne(uint i) { cmd.Spawn(Number(Probe.round * 200 + i)); }
        void Check(Entity e, in Number n) { InterlockedAdd(Probe.count, 1); if (n.value < 200 || parentOf(e).id != 0xFFFFFFFF) InterlockedAdd(Probe.wrong, 1); }
        """, ids: 44000), world =>
    {
        // The CPU's own ids come first.
        Assert.That(world.Run(26)[..2], Is.EqualTo(new[] { 4000u, 0u }));
        Assert.That(world.World.Gauges!.Caps.Single(cap => cap.Name == "ids").Cap, Is.GreaterThan(44000));
    });

    [Test]
    public void ARelationTypeGrowsToWhatIsAddedAndKeepsItsRows() => FrameProbe.Play(SpineBackend.CompileFrames([("rel.xs", """
        relation Buff[16] by kind { uint kind; uint left; }
        singleton Probe { uint count; uint sum; uint round; uint last; Entity holder; }

        void Start() { SpawnHolder(); }
        void SpawnHolder() { Entity e = cmd.Spawn(); Probe.holder = e; }
        void Frame() { Reset(); if (Probe.round <= 40) Give(); Count(); Find(); }
        void Reset() { Probe.count = 0; Probe.sum = 0; Probe.round++; }
        [Threads(100)] void Give(uint i) { uint kind = (Probe.round - 1) * 50 + i; cmd.Add(Probe.holder, Buff(kind, kind + 1)); }
        void Count(in Buff b) { InterlockedAdd(Probe.count, 1); InterlockedAdd(Probe.sum, b.left - b.kind); }
        void Find() { Probe.last = get<Buff>(Probe.holder, 2049).left; }
        """)]), world =>
    {
        uint[] probe = world.Run(70);
        Assert.That(probe[..2], Is.EqualTo(new[] { 2050u, 2050u }), "each kind once, though half were added twice");
        Assert.That(probe[3], Is.EqualTo(2050u));
    });

    private static string Kept(string fields) => $$"""
        {{Kinds(6)}}
        component Number { uint value;{{fields}} }
        relation Buff[16] by kind { uint kind; uint left; }
        singleton Probe { uint count; uint sum; uint buffs; uint round; }

        void Start() { SpawnOne(); }
        [Threads(20000)] void SpawnOne(uint i)
        {
            Entity e = cmd.Spawn(Number(value: i));
            if (i < 100) cmd.Add(e, Buff(i, 2));
            {{string.Concat(Enumerable.Range(0, 6).Select(k => $"if ((i & {1 << k}) != 0) cmd.Add(e, Kind{k});\n"))}}
        }
        void Frame() { Reset(); Add(); AddBuff(); }
        void Reset() { Probe.count = 0; Probe.sum = 0; Probe.buffs = 0; Probe.round++; }
        void Add(in Number n) { InterlockedAdd(Probe.count, 1); InterlockedAdd(Probe.sum, n.value); }
        void AddBuff(in Buff b) { InterlockedAdd(Probe.buffs, b.left); }
        """;

    [TestCase("", 200u, TestName = "AGrownWorldIsKeptWholeByAPlanLikeIt")]
    [TestCase(" uint more;", 0u, TestName = "AGrownWorldIsCarriedByNameIntoAPlanWithAnotherField")]
    public void AGrownWorldIsKept(string fields, uint buffs)
    {
        SpinePlan next = Compile(Kept(fields), ids: 56000, archetypes: 16, commands: 1 << 18);
        FrameProbe.Play(Compile(Kept(""), ids: 56000, archetypes: 16, commands: 1 << 18), world =>
        {
            uint[] whole = [20000u, 20000u * 19999u / 2u, 200u];
            Assert.That(world.Run(16)[..3], Is.EqualTo(whole));
            world.World.Load(next, keep: true);
            Assert.That(world.Run(16)[..3], Is.EqualTo(new[] { whole[0], whole[1], buffs }));
        }, next);
    }

    [Test]
    public void AGrownWorldGoesBackIntoOneThatHasNot()
    {
        SpinePlan plan = Compile(Kept(""), ids: 56000, archetypes: 16, commands: 1 << 18);
        FrameProbe.Play(plan, world =>
        {
            uint[] before = world.Run(16);
            world.World.Snapshot(1);
            world.Run(2);
            world.World.Load(plan);
            world.Run(1);
            world.World.Restore(1);
            Assert.That(world.Run(6)[..3], Is.EqualTo(before[..3]));
        });
    }
}
