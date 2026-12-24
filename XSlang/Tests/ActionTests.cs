using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>What the compiler says about an <c>actions</c> block (Docs/xslang/frame-lists.md §7.7).</summary>
public sealed class ActionTests
{
    private static readonly (string, string)[] Library =
    [
        ("engine/input.xs", "module engine.input;\npublic const uint KeyA = 4, KeyB = 5;\npublic const uint PadSouth = 0;\npublic const uint PressPad = 1024;\n"),
        ("engine/actions.xs", "module engine.actions;\nusing engine.input;\npublic const uint Ctrl = 256;\n"),
    ];

    private static string[] Problems(string game) =>
        [.. FrameCompiler.CompileFrontEnd([("game.xs", "module game;\n" + game), .. Library], []).Problems.Select(e => $"{e.Line}: {e.Problem}")];

    [TestCase("actions Moves {\n  Jump: KeyQ;\n}", 4, "there is no key KeyQ")]
    [TestCase("actions Moves {\n  Jump: KeyA + PadEast;\n}", 4, "there is no key PadEast")]
    [TestCase("actions Moves in Screen.Playing { Jump: KeyA; }", 3, "'Screen.Playing' is no value of a state")]
    [TestCase("actions Moves in Screen { Jump: KeyA; }", 3, "are for a value of a state")]
    [TestCase("actions Moves {\n  Jump: KeyA;\n  Jump: KeyB;\n}", 5, "has Jump twice")]
    [TestCase("actions Moves { Jump: KeyA, KeyB, Ctrl, PadSouth; }", 3, "has 4 binds")]
    [TestCase("actions Moves { }", 3, "has none")]
    [TestCase("actions Moves { Jump: KeyA; }\nactions Moves { Run: KeyB; }", 4, "there are actions Moves already")]
    public void WhatIsWrongIsSaidOnItsLine(string block, int line, string why)
    {
        string[] problems = Problems("using engine.actions as actions;\n" + block + "\nvoid Frame() { }\n");
        Assert.That(problems, Has.Some.StartsWith($"{line}: ").And.Some.Contains(why), string.Join("\n", problems));
    }

    [Test]
    public void SavedOnAFieldIsAnError() =>
        Assert.That(Problems("[Saved] component Good { float a; }\ncomponent Bad {\n  float a;\n  [Saved] float b;\n}\nvoid Frame() { }\n"), Is.EqualTo(new[] { "5: a save keeps whole components, not single fields: write '[Saved] component Bad'" }));

    [Test]
    public void ActionsNeedTheirLibrary() =>
        Assert.That(FrameCompiler.CompileFrontEnd([("game.xs", "module game;\nactions Moves { Jump: KeyA; }\nvoid Frame() { }\n")], []).Problems.Single().Problem, Does.Contain("using engine.actions as actions;"));
}
