using System;
using System.IO;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Reactions on the GPU (Docs/xslang/reactive-ui.md §6): what each block does to the field it drives, frame by frame.</summary>
[TestFixture]
public sealed class ReactionGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static readonly string State = File.ReadAllText(Path.Combine(ShippedLibrary.Path, "..", "Spine", "engine", "react.xs"));

    private const string Head = """
        module menu;
        using engine.react as react;
        component Glow { float value; float2 at; uint count; }
        event Hit { Entity lamp; }
        singleton Game { uint on; uint frame; }
        singleton Probe { float a; float b; uint c; float d; }
        public bool held(Entity e) { return Game.on != 0; }
        void Count() { Game.frame++; }
        void Watch(in Glow g, First) { Probe.a = g.value; Probe.c = g.count; Probe.d = g.at.y; }
        void WatchSecond(in Glow g, Second) { Probe.b = g.value; }
        prefab Lamp { Glow; }
        void Start() { Menu(); }

        """;

    /// <summary>The probe after some frames of 1/240 s; <paramref name="step"/> runs before the reactions, once an entity.</summary>
    private static (float A, float B, uint C, float D) After(string scene, int frames, string step = "")
    {
        string source = $"{Head}{scene}\nvoid Step(Entity e, First) {{ {step} }}\nvoid Frame() {{ Count(); Step(); React(); Watch(); WatchSecond(); }}\n";
        uint[] p = FrameProbe.Run(SpineBackend.CompileFrames([("react.xs", State), ("menu.xs", source)]), frames);
        return (BitConverter.UInt32BitsToSingle(p[0]), BitConverter.UInt32BitsToSingle(p[1]), p[2], BitConverter.UInt32BitsToSingle(p[3]));
    }

    [Test]
    public void AWholeNumberIsTheFieldsOwnKind()
    {
        var p = After("scene Menu { Lamp First { always { Glow.value = 1; Glow.count = 7; Glow.at.y = 3; } } Lamp Second { } }", 3);
        Assert.That((p.A, p.C, p.D), Is.EqualTo((1f, 7u, 3f)));
    }

    [Test]
    public void AWhenLetsGoBackToTheBase()
    {
        const string scene = "scene Menu { Lamp First { Glow(2); when (held) { Glow.value = 5 : ease(0.05); } } Lamp Second { } }";
        Assert.That(After(scene, 100, "Game.on = 1;").A, Is.EqualTo(5f));
        Assert.That(After(scene, 200, "Game.on = Game.frame < 100 ? 1 : 0;").A, Is.EqualTo(2f));
    }

    [Test]
    public void TheLastWhenThatHoldsWins() =>
        Assert.That(After("scene Menu { Lamp First { when (true) { Glow.value = 1; } when (held) { Glow.value = 2; } when (Game.on == 2) { Glow.value = 3; } } Lamp Second { } }", 3, "Game.on = 1;").A, Is.EqualTo(2f));

    [Test]
    public void AnOnAloneMovesTheField()
    {
        const string scene = "scene Menu { Lamp First { Glow(1); on Hit { Glow.value += 2 : ease(0.05); Glow.count += 3; } } Lamp Second { } }";
        const string hit = "if (Game.frame == 3 || Game.frame == 5) cmd.Emit(Hit(e));";
        Assert.That((After(scene, 200, hit).A, After(scene, 200, hit).C), Is.EqualTo((5f, 6u)));
        Assert.That(After(scene, 6, hit).A, Is.GreaterThan(1f).And.LessThan(5f));
    }

    [Test]
    public void AFlashJumpsAndSettles()
    {
        const string scene = "scene Menu { Lamp First { on Hit { flash Glow.value = 4 : ease(0.1); } } Lamp Second { } }";
        Assert.That(After(scene, 4, "if (Game.frame == 3) cmd.Emit(Hit(e));").A, Is.GreaterThan(2.5f).And.LessThan(4f));
        Assert.That(After(scene, 200, "if (Game.frame == 3) cmd.Emit(Hit(e));").A, Is.EqualTo(0f));
    }

    [Test]
    public void EachOfAPrefabHasItsOwnState()
    {
        const string scene = """
            component Aim { float to; }
            prefab Moves : Lamp { Aim; when (true) { Glow.value = get<Aim>(self).to : spring(0.05); } }
            scene Menu { Moves First { Aim(3); } Moves Second { Aim(8); } }
            """;
        var p = After(scene, 200);
        Assert.That((p.A, p.B), Is.EqualTo((3f, 8f)));
    }

    [Test]
    public void ASceneMayDriveWhatItsPrefabDoesnt()
    {
        const string scene = """
            prefab Moves : Lamp { always { Glow.value = 6; } }
            scene Menu { Moves First { always { Glow.at.y = 9; } } Lamp Second { always { Glow.value = 1; Glow.count = 1; Glow.at.x = 1; Glow.at.y = 1; Glow.at = 2; } } }
            """;
        var p = After(scene, 3);
        Assert.That((p.A, p.D, p.B), Is.EqualTo((6f, 9f, 1f)));
    }

    [Test]
    public void AStatementRunsAsWrittenAndEventsChain()
    {
        const string scene = """
            event Next { Entity lamp; }
            scene Menu {
                Lamp First { on Hit { Glow* g = at<Glow>(self); if (g->count == 0) { g->at.y = 1; } else g->at.y = 9; cmd.Emit(Next(self)); } on Next { Glow.value = 1.5; } }
                Lamp Second { }
            }
            """;
        var p = After(scene, 5, "if (Game.frame == 3) cmd.Emit(Hit(e));");
        Assert.That((p.A, p.D), Is.EqualTo((1.5f, 1f)));
    }

    /// <summary>An event whose first field is no entity is about nobody, so everyone hears it.</summary>
    [Test]
    public void EveryoneHearsAnEventAboutNobody()
    {
        const string scene = """
            event Launched { float power; }
            scene Menu {
                Lamp First { on Hit { cmd.Emit(Launched(2.5)); } on Launched { Glow.count += events.count; } }
                Lamp Second { on Launched { Glow.value += event.power; } }
            }
            """;
        var p = After(scene, 9, "if (Game.frame == 3) cmd.Emit(Hit(e));");
        Assert.That((p.C, p.B), Is.EqualTo((1u, 2.5f)));
    }

    [Test]
    public void SlangsProblemIsOnTheReactionsLine()
    {
        Exception? e = Assert.Catch(() => After("scene Menu { Lamp First {\n always {\n  Glow.value = nowhere; } } Lamp Second { } }", 1));
        Assert.That(e!.Message, Does.Contain("menu.xs:15:"));
    }
}
