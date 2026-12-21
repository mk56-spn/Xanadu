using System.Linq;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A module's list called by another folder's world: each folder compiles alone, and neither sees the other's names unless it uses it.</summary>
[TestFixture, NonParallelizable]
public sealed class FrameLibraryGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Library = """
        module lib.play;
        public const uint First = 1, Many = 2;
        inbox uint sizes[4];
        public component Size { uint of; }
        component Weight { uint of; }
        event Told { uint what; }
        public singleton Tally { uint steps; uint told; uint size; uint weight; uint rows; }
        uint total() { uint n = 0u; for (uint i = 0u; i < sizes.count; i++) n += sizes[i]; return n; }
        Size sized(uint of) { Size s; s.of = of; return s; }
        public void Advance() { Step(); if (Tally.steps == 1u) Make(); Hear(); }
        void Step() { Tally.steps++; Tally.rows = total(); }
        void Make()
        {
            Size small = sized(1u), large = sized(20u);
            Weight light = {}, heavy = { 300u };
            cmd.Spawn(small, light);
            cmd.Spawn(large, heavy);
            cmd.Emit(Told(Tally.steps == 1u ? 5u : 6u));
        }
        void Hear() { Listen(); Weigh(); }
        void Listen(Told h) { Tally.told += h.what; }
        void Weigh(in Size s, in Weight w) { Tally.size += s.of; Tally.weight += w.of; }
        """;

    private const string World = """
        module world.main;
        using lib.play as play;
        enum Screen { Wait, Play, Done };
        singleton Game { Screen screen; uint frames; play.Size last[play.Many]; }
        singleton Probe { uint steps; uint told; uint size; uint weight; uint rows; uint others; }
        void Frame()
        {
            switch (Game.screen) {
                case Screen.Play: if (Game.frames < 4u) play.Advance(); break;
                case Screen.Done: Other(); break;
                default: Other(); break;
            }
            Next();
            Copy();
        }
        void Other() { Probe.others++; }
        void Next() { Game.frames++; Game.screen = Game.frames < 2u ? Screen.Wait : Game.frames < 5u ? Screen.Play : Screen.Done; }
        void Copy() { Probe.steps = play.Tally.steps; Probe.told = play.Tally.told; Game.last[1].of = play.Tally.size; Probe.size = Game.last[1].of; Probe.weight = play.Tally.weight; Probe.rows = play.Tally.rows; }
        """;

    // Frames 0 and 1 wait, 2 and 3 advance, 4 is Play with its inner test shut, 5 is Done.
    [Test]
    public void AnotherFoldersListRunsUnderTheWorldsSwitch() =>
        FrameProbe.Play(SpineBackend.CompileFrames([("world/main.xs", World), ("lib/play.xs", Library)]), world =>
        {
            Assert.That(world.Run(2), Is.EqualTo(new uint[] { 0, 0, 0, 0, 0, 2 }));
            world.World.Bridge.WriteInbox(new InboxId<uint>("sizes"), 3).Fill(7u);
            Assert.That(world.Run(1), Is.EqualTo(new uint[] { 1, 5, 21, 300, 21, 2 }));
            Assert.That(world.Run(3), Is.EqualTo(new uint[] { 2, 5, 42, 600, 0, 3 }));
        });

    // Two folders with the same names for different things: every one is its own module's.
    private const string Theirs = """
        module lib.play;
        const uint Step = 100u;
        component Size { uint of; }
        tag Made;
        prefab Thing { Size(Step); Made; DrawRect(float4(0, 0, 4, 4)); }
        event Told { Entity thing; uint what; }
        singleton Hold : Thing { }
        public singleton Tally { uint runs; uint told; uint things; uint held; }
        uint scaled(uint n) { return n * Step; }
        public void Advance() { if (Tally.runs == 0u) Make(); Tell(); Hear(); Sum(); }
        void Make() { cmd.Spawn(Thing); cmd.Spawn(Thing, Size(7u)); }
        void Tell(Entity e, in Size s, Thing) { cmd.Emit(Told(e, s.of)); }
        void Hear(Told[] told, Size) { for (uint i = 0u; i < told.count; i++) Tally.told += scaled(told[i].what); }
        void Sum() { Tally.runs++; Tally.things = Count_(); Tally.held = Hold.of; }
        uint Count_() { return Step; }
        colour Look(in Size s, Thing, Pixel px) { return float4(float(s.of), 0.0, 0.0, 1.0); }
        """;

    private const string Ours = """
        module world.main;
        using lib.play as play;
        const uint Step = 1u;
        component Size { float of; }
        tag Made;
        prefab Thing { Size(0.5); Made; DrawRect(float4(0, 0, 4, 4)); }
        event Told { float what; }
        singleton Hold : Thing { }
        singleton Tally { uint told; uint held; }
        singleton Probe { uint theirs; uint held; uint ours; uint ourHeld; uint things; uint runs; }
        uint scaled(float n) { return uint(n * 10.0) + Step; }
        void Start() { Make(); }
        void Make() { cmd.Spawn(Thing); }
        void Frame() { play.Advance(); Tell(); Hear(); if (Count<Thing>() == 2u) Things(); Copy(); }
        void Tell(in Size s, Thing) { cmd.Emit(Told(s.of)); }
        void Hear(Told told) { Tally.told += scaled(told.what); }
        void Things() { Probe.things++; }
        void Copy() { Probe.theirs = play.Tally.told; Probe.held = play.Tally.held; Probe.ours = Tally.told; Probe.ourHeld = scaled(Hold.of); Probe.runs = play.Tally.runs; }
        colour Look(in Size s, Thing, Pixel px) { return float4(s.of, 0.0, 0.0, 1.0); }
        """;

    // A frame: theirs tells 100 twice (a spawned Thing and the Hold) and 7, scaled by 100; ours 0.5 twice, scaled to 6 each.
    [Test]
    public void TwoModulesSameNamesAreEachTheirOwn()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("world/main.xs", Ours), ("lib/play.xs", Theirs)]);
        Assert.That(plan.Components.Select(c => c.Name), Is.SupersetOf(new[] { "world.main.Size", "lib.play.Size" }));
        Assert.That(plan.Components.Select(c => c.Name), Has.None.Contains("_xsp_"));
        FrameProbe.Play(plan, world =>
        {
            Assert.That(world.Run(1)[..6], Is.EqualTo(new uint[] { 20700, 100, 12, 6, 1, 1 }));
            Assert.That(world.Run(1)[..6], Is.EqualTo(new uint[] { 41400, 100, 24, 6, 2, 2 }));
        });
    }

    [Test]
    public void AnAliasMayShareANameWithVariablesParametersAndFields()
    {
        const string lib = """
            module lib.field;
            public const uint Base = 10u;
            public component Value { uint field; }
            public singleton Tally { uint sum; }
            """;
        const string world = """
            module world.main;
            using lib.field as field;
            singleton Probe { uint a; uint b; uint c; }
            uint bump(inout field.Value field, uint add) { field.field += add; return field.field; }
            void Start() { cmd.Spawn(field.Value(field.Base)); }
            void Frame() { Run(); Check(); }
            void Run(ref field.Value v) { field.Tally.sum = field.Base; uint field = bump(v, 5u); Probe.a = field; Probe.b = v.field; }
            void Check(in field.Value v) { Probe.c = field.Tally.sum + v.field; }
            """;

        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("world/main.xs", world), ("lib/field.xs", lib)]), frames: 1);
        Assert.That(probe[..3], Is.EqualTo(new uint[] { 15u, 15u, 25u }));
    }

    [Test]
    public void AnInboxOutboxOrPoolRowMayBeAnotherModulesTypeThroughItsAlias()
    {
        const string lib = """
            module lib.rows;
            public struct Row { uint key; uint size; };
            """;
        const string world = """
            module world.main;
            using lib.rows as rows;
            inbox rows.Row asked[4];
            outbox rows.Row told[4];
            pool Buffer kept { type: rows.Row, rows: 4 };
            singleton Probe { uint count; uint key; uint size; }
            void Frame() { Copy(); }
            void Copy()
            {
                rows.Row r = { 7u, 9u };
                kept[1] = r;
                told[0] = kept[1];
                Probe.count = asked.count;
                Probe.key = kept[1].key;
                Probe.size = kept[1].size;
            }
            """;

        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("world/main.xs", world), ("lib/rows.xs", lib)]), frames: 1);
        Assert.That(probe[..3], Is.EqualTo(new uint[] { 0u, 7u, 9u }));
    }
}
