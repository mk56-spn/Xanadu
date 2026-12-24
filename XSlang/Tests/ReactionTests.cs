using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>What a reaction refuses, on the line it is written on, and the order its systems run in (Docs/xslang/reactive-ui.md §6).</summary>
public sealed class ReactionTests
{
    private const string State = "module engine.react; public struct Lane { float4 base; float4 speed; }; public component Motions4 { uint hash; Lane lanes[4]; } "
        + "public component Motions16 { uint hash; Lane lanes[16]; } public component PrefabMotions4 { uint hash; Lane lanes[4]; }";

    private const string Head = """
        module menu;
        using engine.react as react;
        component Glow { float value; uint count; }
        component Other { float value; }
        singleton Game { uint score; }
        event Clicked { Entity widget; }
        event Sent { Entity widget; }
        prefab Lamp { Glow; }
        void Start() { Menu(); }

        """;

    // What follows Head starts on this line.
    private const int First = 10;

    private static IReadOnlyList<XsError> Problems(string source, bool called = true) => FrameCompiler.CompileFrontEnd(
        [("react.xs", State), ("menu.xs", $"{Head}{source}\nvoid Frame() {{ {(called ? "React();" : "")} }}\n")], []).Problems;

    [TestCase("scene Menu { Lamp A { when (true) {\n Glow.count = 1 : spring(0.2); } } }", 1, "Glow.count is uint")]
    [TestCase("scene Menu { Lamp A {\n\n always { Other.value = 1; } } }", 2, "A has no Other to drive")]
    [TestCase("scene Menu { Lamp A { always {\n Glow.nope = 1; } } }", 1, "Glow has no field nope")]
    [TestCase("scene Menu { Lamp A { when (true) {\n flash Glow.value = 1; } } }", 1, "flash belongs in an 'on'")]
    [TestCase("scene Menu { Lamp A { when (true) {\n Glow.value += 1; } } }", 1, "'+=' belongs in an 'on'")]
    [TestCase("scene Menu { Lamp A { when (true) {\n Glow.value = 1 : spring(seconds: 0.2); } } }", 1, "go in order")]
    [TestCase("scene Menu { Lamp A { when (true) {\n Game.score = 1; } } }", 1, "a singleton's")]
    [TestCase("prefab Low : Lamp { always { Glow.value = 1; } }\nprefab High : Low {\n always { Glow.value = 2; } }\nscene Menu { High A { } }", 2, "reacts already (line 10)")]
    [TestCase("prefab Low : Lamp { always { Glow.value = 1; } }\nscene Menu { Low A {\n when (true) { Glow.value = 2; } } }", 2, "prefab Low drives Glow.value already (line 10)")]
    public void WhatCantBeIsSaidOnItsLine(string source, int after, string said)
    {
        XsError problem = Problems(source).First();
        Assert.That(problem.Problem, Does.Contain(said));
        Assert.That(problem.Line, Is.EqualTo(First + after));
    }

    [Test]
    public void ForgettingToRunThemIsSaid() =>
        Assert.That(Problems("scene Menu { Lamp A { always { Glow.value = 1; } } }", called: false).First().Problem, Does.Contain("nothing calls React()"));

    [Test]
    public void AWrongCallInAnOnIsSaidWhereItIsWritten()
    {
        XsError problem = Problems("scene Menu { Lamp A {\n on Clicked {\n  Game.score += 1;\n  cmd.Emit(Nope(self)); } } }").First();
        Assert.That(problem.Line, Is.EqualTo(First + 3), problem.Message);
    }

    [Test]
    public void AnEventsSenderRunsBeforeWhatHearsIt()
    {
        const string source = "scene Menu { Lamp A { on Sent { Glow.value = 1; } } Lamp B { on Clicked { cmd.Emit(Sent(self)); } } }";
        Assert.That(Problems(source), Is.Empty);
    }

    [Test]
    public void TooManyFieldsAreRefused()
    {
        string source = $"scene Menu {{ Lamp A {{ always {{ {string.Concat(Enumerable.Range(0, 17).Select(i => $"Glow.f{i} = 1; "))}}} }} }}";
        Assert.That(Problems(source).Single().Problem, Does.Contain("16 at most"));
    }
}
