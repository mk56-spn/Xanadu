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
        inbox uint sizes[4];
        public component Size { uint of; }
        component Weight { uint of; }
        event Told { uint what; }
        public singleton Tally { uint steps; uint told; uint size; uint weight; uint rows; }
        uint total() { uint n = 0u; for (uint i = 0u; i < sizes.count; i++) n += sizes[i]; return n; }
        Size sized(uint of) { Size s; s.of = of; return s; }
        public void Advance(Tally t) { Step(); if (t.steps == 1u) Make(); Hear(); }
        void Step(Tally t) { t.steps++; t.rows = total(); }
        void Make(Tally t)
        {
            Size small = sized(1u), large = sized(20u);
            Weight light = {}, heavy = { 300u };
            cmd.Spawn(small, light);
            cmd.Spawn(large, heavy);
            cmd.Emit(Told(t.steps == 1u ? 5u : 6u));
        }
        void Hear() { Listen(); Weigh(); }
        void Listen(Told h, Tally t) { t.told += h.what; }
        void Weigh(in Size s, in Weight w, Tally t) { t.size += s.of; t.weight += w.of; }
        """;

    private const string World = """
        module world.main;
        using lib.play as play;
        enum Screen { Wait, Play, Done };
        singleton Game { Screen screen; uint frames; play.Size last[2]; }
        singleton Probe { uint steps; uint told; uint size; uint weight; uint rows; uint others; }
        void Frame(Game g)
        {
            switch (g.screen) {
                case Screen.Play: if (g.frames < 4u) play.Advance(); break;
                case Screen.Done: Other(); break;
                default: Other(); break;
            }
            Next();
            Copy();
        }
        void Other(Probe p) { p.others++; }
        void Next(Game g) { g.frames++; g.screen = g.frames < 2u ? Screen.Wait : g.frames < 5u ? Screen.Play : Screen.Done; }
        void Copy(Probe p, play.Tally t, Game g) { p.steps = t.steps; p.told = t.told; g.last[1].of = t.size; p.size = g.last[1].of; p.weight = t.weight; p.rows = t.rows; }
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
        public void Advance(Tally t) { if (t.runs == 0u) Make(); Tell(); Hear(); Sum(); }
        void Make() { cmd.Spawn(Thing); cmd.Spawn(Thing, Size(7u)); }
        void Tell(Entity e, in Size s, Thing) { cmd.Emit(Told(e, s.of)); }
        void Hear(Told[] told, Size, Tally t) { for (uint i = 0u; i < told.count; i++) t.told += scaled(told[i].what); }
        void Sum(Tally t, Hold h) { t.runs++; t.things = Count_(); t.held = h.of; }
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
        void Hear(Told told, Tally t) { t.told += scaled(told.what); }
        void Things(Probe p) { p.things++; }
        void Copy(Probe p, Tally t, play.Tally u, Hold h) { p.theirs = u.told; p.held = u.held; p.ours = t.told; p.ourHeld = scaled(h.of); p.runs = u.runs; }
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
}
