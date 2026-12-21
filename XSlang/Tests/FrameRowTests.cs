using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>
/// <c>Frame</c> and <c>Start</c> flattened into rows of calls and tests (Docs/xslang/frame-lists.md §8), and what needs
/// the whole row or a whole body to check: loops of lists, event order, singleton writes from many, conditions' names.
/// </summary>
public sealed class FrameRowTests
{
    private const string World = """
        component Health { int hp; }
        event Hit { Entity target; int damage; }
        singleton Game { uint n; }
        singleton Play { float time; uint combo; uint best; uint next; uint counts[4]; }
        uniform uint level;
        static const uint Most = 8u;
        """;

    private static FrameProgram Read(string source) => FrameProgramTests.Read(World + "\n" + source);

    private static string[] Problems(string source) => [.. Read(source).Problems.Select(p => p.Problem)];

    private static void Refuses(string source, string words) =>
        Assert.That(Problems(source), Has.Some.Contains(words), $"no problem says '{words}'");

    private static void Takes(string source) => Assert.That(Problems(source), Is.Empty);

    [Test]
    public void ListsAreWrittenOutWhereTheyAreCalledAndLoopsRoundByRound()
    {
        FrameProgram program = Read("""
            void Frame()
            {
                Heal();
                Rounds();
                if (Done()) Twice(); else { Heal(); }
            }
            void Rounds() { for (uint d = 0; d < 3; d++) Scan(d); }
            void Twice() { Heal(); Heal(); }
            void Heal(ref Health h) { h.hp++; }
            [Threads(Most)] void Scan(uint i, uint digit) { }
            bool Done() { return Game.n++ > 2u; }
            """);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        FlatStep[] steps = [.. program.FrameRow!.Steps];
        Assert.That(steps.Select(s => s.Path), Is.EqualTo(new[]
        {
            "Frame/Heal", "Frame/Rounds/Scan[d=0]", "Frame/Rounds/Scan[d=1]", "Frame/Rounds/Scan[d=2]",
            "Frame/Done", "Frame/if@11", "Frame/Twice/Heal", "Frame/Twice/Heal", "Frame/Heal",
        }));
        Assert.That(program.FrameRow.Calls.Where(c => c.System.Name == "Scan").Select(c => c.Arguments.Single()), Is.EqualTo(new[] { "0", "1", "2" }));
        var test = (FlatTest)steps[5];
        Assert.That(test.Result, Is.SameAs(steps[4]));
        Assert.That((steps[6].Gate!.Test, steps[6].Gate!.Labels.Single(), steps[6].Gate!.Outer), Is.EqualTo((test, "true", (Gate?)null)));
        Assert.That(steps[8].Gate!.Labels, Is.EqualTo(new[] { "false" }));
        Assert.That(steps[0].Gate, Is.Null);
    }

    [Test]
    public void ASwitchGatesEachCaseByItsLabels()
    {
        FrameProgram program = Read("""
            enum Screen { A, B, C };
            singleton Shown { Screen screen; }
            void Frame() { switch (Shown.screen) { case Screen.A: case Screen.B: if (Shown.screen == Screen.A) Heal(); break; default: Heal(); } }
            void Heal(ref Health h) { h.hp++; }
            """);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        FlatCall[] calls = [.. program.FrameRow!.Calls];
        Assert.That(calls[0].Gate!.Depth, Is.EqualTo(2));
        Assert.That(calls[0].Gate!.Outer!.Labels, Is.EqualTo(new[] { "Screen.A", "Screen.B" }));
        Assert.That(calls[1].Gate!.Default, Is.True);
    }

    [Test]
    public void AListThatReachesItselfNamesTheLoop() => Refuses("""
        void Frame() { A(); }
        void A() { B(); }
        void B() { A(); Heal(); }
        void Heal(ref Health h) { h.hp++; }
        """, "list A reaches itself: A → B → A");

    [Test]
    public void EverySenderRunsBeforeTheFirstReader()
    {
        const string systems = """
            void Strike(Entity e, ref Health h) { cmd.Emit(Hit(e, 1)); }
            void Feel(Hit hit) { Play.combo++; }
            """;
        Takes("void Frame() { Strike(); Feel(); }\n" + systems);
        Refuses("void Frame() { Feel(); Strike(); }\n" + systems, "Hit: Frame/Feel reads it before Frame/Strike sends it");
        Refuses("void Frame() { for (uint r = 0; r < 2; r++) { Strike(); Feel(); } }\n" + systems, "Frame/Feel[r=0] reads it before Frame/Strike[r=1] sends it");
    }

    [Test]
    public void AHelpersSendsAreItsSystems() => Refuses("""
        void Frame() { Feel(); Strike(); }
        void Strike(Entity e, ref Health h) { hurt(e); }
        void hurt(Entity e) { cmd.Emit(Hit(e, 1)); }
        void Feel(Hit hit) { Play.combo++; }
        """, "Frame/Feel reads it before Frame/Strike sends it");

    [Test]
    public void BuiltInStreamsCountEveryCallThatCanRaiseThem() => Refuses("""
        void Frame() { Born(); Make(); }
        void Make() { cmd.Spawn(Health(1)); }
        void Born(Spawned s) { Play.combo++; }
        """, "Spawned: Frame/Born reads it before Frame/Make sends it");

    [Test]
    public void SendTakesAnEvent() =>
        Refuses("void Frame() { A(); } void A() { cmd.Emit(Health(1)); }", "cmd.Emit takes an event");

    [Test]
    public void ManyThreadsWriteASingletonByAssignmentOrAtomics()
    {
        string Over(string body) => $"void Frame() {{ A(); }} void A(Entity e, in Health h) {{ {body} }}";
        Takes(Over("Play.combo++; Play.counts[h.hp]++; Play.best = max(Play.best, 3u); uint slot = Play.next++;"));
        Takes(Over("Play.combo = 0u; Play.counts[h.hp] |= 4u; Play.best &= 7u; Play.next ^= 1u;"));
        Takes("void Frame() { A(); } void A() { Play.combo = Play.combo * 2u; Play.time = 1.0; }");
        Refuses(Over("Play.combo *= 2u;"), "can't update Play.combo that way");
        Refuses(Over("Play.combo = Play.combo + 1u;"), "writes Play.combo from many threads, so it doesn't also read it");
        Refuses(Over("Play.time += 1.0;"), "Play.time is a float: only whole-number fields");
        Refuses(Over("Play.combo++; if (Play.combo > 3u) { }"), "it updates Play.combo from many threads, so it doesn't otherwise read it");
    }

    [Test]
    public void AConditionReadsOnlyWhatASystemCould()
    {
        const string heal = "void Heal(ref Health h) { h.hp++; }";
        Takes($"void Frame() {{ if (Game.n > Most && level > 0u && Count<Health>() > 0u) Heal(); }} {heal}");
        Refuses($"void Frame() {{ if (stray > 1u) Heal(); }} {heal}", "reads stray");
        Refuses($"void Frame() {{ if (Count<Game>() > 0u) Heal(); }} {heal}", "Count<Game>() counts entities with a component, tag or prefab");
    }

    [Test]
    public void LibrariesStartFirst()
    {
        FrameProgram program = FrameProgramTests.Read("""
            module game;
            using lib as lib;
            component Score { uint n; }
            void Start() { Zero(); }
            void Frame() { lib.Tick(); }
            void Zero(ref Score s) { s.n = 0u; }
            """, """
            module lib;
            component Clock { float t; }
            void Start() { Reset(); }
            public void Tick() { Advance(); }
            void Reset(ref Clock c) { c.t = 0.0; }
            void Advance(ref Clock c) { c.t += 1.0; }
            """);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(program.StartRows.Select(r => r.Root.Path), Is.EqualTo(new[] { "lib.Start", "game.Start" }));
        Assert.That(program.FrameRow!.Calls.Single().Path, Is.EqualTo("Frame/lib.Tick/Advance"));
    }

    [Test]
    public void StartAndBeforeFrameMayBeDirectCode()
    {
        FrameProgram program = FrameProgramTests.Read("""
            module engine.clock;
            public singleton Clock { uint n; }
            void Start() { Clock.n = 2u; }
            void BeforeFrame() { Clock.n++; }
            """, """
            module game;
            using engine.clock;
            void Frame() { Read(); }
            void Read() { uint v = Clock.n; }
            """);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(program.StartRows.Select(r => r.Calls.Single().Path), Is.EqualTo(new[] { "Start" }));
        Assert.That(program.FrameRow!.Steps.Select(s => s.Path), Is.EqualTo(new[] { "engine.clock.BeforeFrame", "Frame/Read" }));
        Refuses("void Frame() { Play.combo++; }", "Frame is a list");
    }
}
