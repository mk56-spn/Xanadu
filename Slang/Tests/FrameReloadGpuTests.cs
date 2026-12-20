using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What an edit or a snapshot put back leaves of a frame list's singletons, on the GPU (Docs/xslang/frame-lists.md §7):
/// what was there keeps its value, what the edit adds starts at its first value, and a module's <c>Start</c> runs once a world.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameReloadGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Probe = """
        singleton Probe { uint n; uint extra; uint turned; uint order; uint fields; uint shown; uint starts; uint library; uint others; uint memory; uint scratch; }

        """;

    private static SpinePlan Compile(string source, string? library = null) =>
        SpineBackend.CompileFrames([("game.xs", Probe + source), .. library is null ? [] : new[] { ("library.xs", library) }]);

    private const string Before = """
        component Place { uint order; }
        tag Shown;
        singleton Play { uint n = 5u; uint turned = 1u; uint starts; }
        singleton Field { Place(7u); }
        [Scratch] singleton Memory { uint runs = 100u; uint sum; }

        void Start() { Begin(); }
        void Frame() { Step(); Find(); Tell(); }
        void Begin(Play p) { p.starts++; }
        void Step(Play p, Field f, Memory m, Probe probe) { probe.fields = 0u; p.n++; p.turned++; f.order++; m.runs++; m.sum++; }
        void Find(Entity e, Field, Probe probe) { probe.fields += 1u + (has<Shown>(e) ? 10u : 0u); }
        void Tell(Play p, Field f, Memory m, Probe probe)
        {
            probe.n = p.n; probe.turned = p.turned; probe.order = f.order; probe.starts = p.starts;
            probe.memory = m.runs; probe.scratch = m.sum;
        }
        """;

    // Play gains a field before the others and one changes type; Field gains a tag and a component; Other and a library are new.
    private const string After = """
        using library;
        component Place { uint order; }
        component Size { uint across; }
        tag Shown;
        singleton Play { uint extra = 40u; uint n = 6u; float turned = 3.0; uint starts; }
        singleton Field { Place(8u); Size(9u); Shown; }
        singleton Other { Size(11u); }

        void Start() { Begin(); }
        void Frame() { Step(); Find(); Tell(); }
        void Begin(Play p) { p.starts++; }
        void Step(Play p, Field f, Probe probe) { probe.fields = 0u; p.n++; f.order++; f.across++; }
        void Find(Entity e, Field, Probe probe) { probe.fields += 1u + (has<Shown>(e) ? 10u : 0u) + (has<Size>(e) ? 100u : 0u); }
        void Tell(Play p, Field f, Other o, Book b, Probe probe)
        {
            probe.n = p.n; probe.extra = p.extra; probe.turned = uint(p.turned); probe.order = f.order; probe.shown = f.across;
            probe.starts = p.starts; probe.library = b.starts; probe.others = o.across;
        }
        """;

    private const string Library = """
        public singleton Book { uint starts = 20u; }
        void Start() { Open(); }
        void Open(Book b) { b.starts++; }
        """;

    [Test]
    public void AnEditKeepsWhatWasThereAndStartsWhatItAdds()
    {
        SpinePlan before = Compile(Before), after = Compile(After, Library);
        FrameProbe.Play(before, world =>
        {
            Assert.That(world.Run(3)[..7], Is.EqualTo(new uint[] { 8, 0, 4, 10, 1, 0, 1 }));
            world.World.Load(after, keep: true);
            uint[] seen = world.Run(2);
            Assert.That((seen[0], seen[1], seen[2]), Is.EqualTo((10u, 40u, 3u)), "a field goes on, a new one and one of another type start");
            Assert.That((seen[3], seen[4], seen[5]), Is.EqualTo((12u, 111u, 11u)), "the same entity, with the parts the edit gave it");
            Assert.That((seen[6], seen[7], seen[8]), Is.EqualTo((1u, 21u, 11u)), "Start runs for the module that is new, not the one that isn't");
            world.World.Load(after, keep: true);
            Assert.That(world.Run()[..9], Is.EqualTo(new uint[] { 11, 40, 3, 13, 111, 12, 1, 21, 11 }), "an edit that changes nothing starts nothing");
        });
    }

    [Test]
    public void ARemovedTagIsNotGivenBackByAnEditThatDoesNotAddIt()
    {
        static string Source(string field) => $$"""
            tag Shown;
            singleton Play { uint n;{{field}} }
            singleton Field { Shown; }
            void Frame(Play p) { if (p.n == 0u) Hide(); Count(); Find(); }
            void Hide(Field f) { cmd.Remove(f, Shown); }
            void Count(Play p, Probe probe) { p.n++; probe.n = p.n; probe.shown = 0u; }
            void Find(Field, Shown, Probe probe) { probe.shown++; }
            """;
        FrameProbe.Play(Compile(Source("")), world =>
        {
            world.Run(2);
            world.World.Load(Compile(Source(" uint more = 2u;")), keep: true);
            uint[] seen = world.Run();
            Assert.That((seen[0], seen[5]), Is.EqualTo((3u, 0u)));
        });
    }

    [Test]
    public void ASnapshotPutsBackSingletonsButNotWorkingMemory()
    {
        SpinePlan before = Compile(Before), after = Compile(After, Library);
        Assert.That(before.Buffers.Where(b => b.Scratch).Select(b => b.Shown), Does.Contain("Memory").And.Not.Contain("Play"));
        FrameProbe.Play(before, world =>
        {
            world.Run(2);
            world.World.Snapshot(1);
            Assert.That(world.Run(3)[9..11], Is.EqualTo(new uint[] { 105, 5 }), "working memory lasts across frames");
            Assert.That(world.World.Restore(1), Is.True);
            uint[] seen = world.Run();
            Assert.That(seen[..7], Is.EqualTo(new uint[] { 8, 0, 4, 10, 1, 0, 1 }), "two frames' singletons and one more, with no Start");
            Assert.That(seen[9..11], Is.EqualTo(new uint[] { 101, 1 }), "working memory starts again");

            // Into a world that has since gained a singleton, a library and parts, then used them.
            world.World.Load(after, keep: true);
            world.Run(3);
            Assert.That(world.World.Restore(1), Is.True);
            seen = world.Run();
            Assert.That(seen[..9], Is.EqualTo(new uint[] { 8, 40, 3, 10, 111, 10, 1, 21, 11 }), "what the snapshot hasn't starts again");
        });
    }
}
