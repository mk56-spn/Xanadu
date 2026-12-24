using System;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>A game's states: what runs as one is entered and left, and what goes with it (Docs/xslang/frame-lists.md §7.2).</summary>
[TestFixture]
public sealed class FrameStatesGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>What happened is written down as digits, the newest last.</summary>
    private const string Game = """
        state Screen { Menu, Playing, Results }
        state Pause in Screen.Playing { Running, Paused }
        singleton Probe { uint log; uint frame; uint things; uint inMenu; uint steps; uint wrong; }
        component Thing { uint n; }
        prefab Note { Thing; During(Screen.Playing); }

        [Enter(Screen.Menu)] void OpenMenu() { Say1(); }
        [Leave(Screen.Menu)] void CloseMenu() { Say2(); }
        [Enter(Screen.Playing)] void StartPlaying() { Say3(); SpawnNotes(); }
        [Leave(Screen.Playing)] void StopPlaying() { Say4(); }
        [Enter(Pause.Running)] void Say5() { Say(5); }
        [Leave(Pause.Running)] void Say6() { Say(6); }
        [Enter(Pause.Paused)] void Say7() { Say(7); }
        [Leave(Pause.Paused)] void Say8() { Say(8); }
        void Say(uint what) { Probe.log = Probe.log * 10 + what; }
        void Say1() { Say(1); }
        void Say2() { Say(2); }
        void Say3() { Say(3); }
        void Say4() { Say(4); }
        [Threads(5)] void SpawnNotes(uint i) { cmd.Spawn(Note, Thing(i)); }

        void Frame() { Drive(); if (Screen.now == Screen.Menu) CountMenu(); Look(); Probed(); }
        void CountMenu() { Probe.inMenu++; }
        void Look() { Probe.things = Count<Thing>(); }
        void Probed() { Probe.frame++; }
        """;

    private static uint[] Play(string drive, int frames)
    {
        uint[] seen = [];
        FrameProbe.Play(SpineBackend.CompileFrames([("states.xs", Game + "\nvoid Drive() { uint f = Probe.frame; " + drive + " }\n")]), world => seen = world.Run(frames));
        return seen;
    }

    [Test]
    public void ItStartsInItsFirstValueAndRunsWhatItEnters()
    {
        uint[] seen = Play("", 4);
        Assert.That(seen[0], Is.EqualTo(1u));
        Assert.That(seen[3], Is.EqualTo(4u), "in the menu from the first frame on");
    }

    [Test]
    public void AStateWithinAnotherComesAndGoesWithIt()
    {
        Assert.That(Play("if (f == 1) Screen.next = Screen.Playing;", 3)[..3], Is.EqualTo(new uint[] { 1235, 3, 5 }), "outer first on the way in");
        Assert.That(Play("if (f == 1) Screen.next = Screen.Playing; if (f == 3) Pause.next = Pause.Paused; if (f == 5) Screen.next = Screen.Results;", 7)[..3],
            Is.EqualTo(new uint[] { 12356784, 7, 0 }), "inner first on the way out, and the notes went with the state");
    }

    [Test]
    public void ItGoesToTheLastValueAskedForInAFrameAndToTheSameOneAgain()
    {
        Assert.That(Play("if (f == 1) { Screen.next = Screen.Playing; Screen.next = Screen.Results; }", 3)[0], Is.EqualTo(12u));
        Assert.That(Play("if (f == 1 || f == 3) Screen.next = Screen.Playing;", 5)[..3], Is.EqualTo(new uint[] { 12356435, 5, 5 }), "left and entered again, with new notes");
    }

    [Test]
    public void OneAskedForWhileEnteringComesAFrameLater() =>
        Assert.That(Play("if (f == 1) Screen.next = Screen.Playing; if (Screen.now == Screen.Playing && Screen.last == Screen.Menu) Screen.next = Screen.Menu;", 4)[0], Is.EqualTo(1235641u));

    private const string Stepped = """
        state Screen { Menu, Playing }
        singleton Probe { uint steps; uint enteredAt; uint wrong; uint entered; }
        [Enter(Screen.Playing)] void Begin() { Mark(); }
        void Mark() { Probe.enteredAt = Probe.steps; Probe.entered++; }
        void FixedStep() { Turn(); }
        void Turn() { Probe.steps++; if (Probe.steps == 10) Screen.next = Screen.Playing; if ((Probe.steps > 10) != (Screen.now == Screen.Playing)) Probe.wrong++; }
        void Frame() { }
        """;

    [TestCase(30), TestCase(60), TestCase(144), TestCase(240)]
    public void OneAStepAsksForComesBeforeTheNextStepAtAnyFrameRate(double fps)
    {
        uint[] seen = [];
        FrameProbe.Play(SpineBackend.CompileFrames([("stepped.xs", Stepped)]), world => seen = world.Run(WorldRuns.Even(fps, 0.5)));
        Assert.That(seen[0], Is.GreaterThan(100u), "the steps it put off were made up for");
        Assert.That(seen[1..], Is.EqualTo(new uint[] { 10, 0, 1 }));
    }

    [Test]
    public void AWorldPutBackIsInTheStateItWasIn() => FrameProbe.Play(SpineBackend.CompileFrames([("states.xs", Game + "\nvoid Drive() { if (Probe.frame == 3) Screen.next = Screen.Playing; }\n")]), world =>
    {
        world.Run(2);
        world.World.Snapshot(0);
        uint[] after = world.Run(4);
        Assert.That(after[0], Is.EqualTo(1235u));
        Assert.That(world.World.Restore(0));
        Assert.That(world.Run(1)[..4], Is.EqualTo(new uint[] { 1, 3, 0, 3 }), "back in the menu");
        Assert.That(world.Run(3)[..3], Is.EqualTo(after[..3]).Or.EqualTo(new uint[] { 1235, 6, 5 }), "and on to playing as before");
    });

    [TestCase("state A { X }\nstate A { Y }\nvoid Frame() { }", "state A already")]
    [TestCase("state A in B.X { Y }\nvoid Frame() { }", "no value of a state")]
    [TestCase("state A { X }\n[Enter(A.Z)] void F() { G(); }\nvoid G() { }\nvoid Frame() { }", "state A has no Z")]
    [TestCase("state A in A.X { X }\nvoid Frame() { }", "within itself")]
    [TestCase("state A { X }", "no 'void Frame()'")]
    public void AMistakeIsNamed(string source, string says) =>
        Assert.That(FrameCompiler.CompileFrontEnd([("wrong.xs", source)], []).Problems.Select(e => e.Problem), Has.Some.Contains(says));
}
