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
        component Size { uint of; }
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
        use lib.play as play;
        enum Screen { Wait, Play, Done };
        singleton Game { Screen screen; uint frames; }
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
        void Copy(Probe p, play.Tally t) { p.steps = t.steps; p.told = t.told; p.size = t.size; p.weight = t.weight; p.rows = t.rows; }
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
}
