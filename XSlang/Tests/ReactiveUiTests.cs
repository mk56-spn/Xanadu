using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>How reactions are read, what is refused and where (Docs/xslang/reactive-ui.md §6), and the table of rich text's effects.</summary>
public sealed class ReactiveUiTests
{
    [Test]
    public void SceneShapeIgnoresReactions()
    {
        const string plain = "module m; scene Menu { Btn Play { Pose; } }";
        const string reactive = "module m; scene Menu { Btn Play { Pose; when (h) { Pose.scale = 2; } } }";
        uint s1 = FrameParser.ParseFile("m.xs", plain).Items.OfType<SceneBlockItem>().Single().Shape;
        uint s2 = FrameParser.ParseFile("m.xs", reactive).Items.OfType<SceneBlockItem>().Single().Shape;
        Assert.That(s2, Is.EqualTo(s1));
    }

    [Test]
    public void AGamesOwnEffectIsNoneOfTheEnginesCode()
    {
        const string plain = "module game;\nvoid Frame() { Tick(); }\nvoid Tick() { }\n";
        const string effects = """
            module game;
            using engine.rich.glyphs as g;
            public void bob(inout g.Letter l, float amount, float height = 5.0) { l.move.y += amount * height; }
            void Frame() { Tick(); }
            void Tick() { }

            """;
        List<(string Label, string Text)> Written(string game)
        {
            (string Label, string Text)[] files =
            [
                ("engine/rich/dispatch.xs", "module engine.rich.dispatch; using engine.rich.glyphs;"),
                ("engine/rich/glyphs.xs", "module engine.rich.glyphs; public struct Letter { float2 move; } public struct Ink { float4 colour; } public struct Under { float4 grow; }"),
                ("engine/rich/effects.xs", "module engine.rich.effects; using engine.rich.glyphs; public void wave(inout Letter l, float amount) { l.move.y = amount; }"),
                ("game.xs", game),
            ];
            (List<(string Label, string Text)>? updated, List<XsError> problems) = RichEffects.Added(FrameProgram.Of(files), files);
            Assert.That(problems, Is.Empty);
            return updated!;
        }

        List<(string Label, string Text)> without = Written(plain), with = Written(effects);
        string Of(List<(string Label, string Text)> files, string label) => files.Single(f => f.Label == label).Text;
        Assert.That(Of(without, "engine/rich/dispatch.xs"), Does.Contain("wave(l, amount)"));
        Assert.That(Of(with, "engine/rich/dispatch.xs"), Is.EqualTo(Of(without, "engine/rich/dispatch.xs")));
        Assert.That(without, Has.Count.EqualTo(4), "a game without any gets no steps for them");
        Assert.That(Of(with, "game_effects.xs"), Does.Contain("_rfx0.bob(").And.Contain($"0x{RichEffects.NameHash("bob"):X8}u"));
        string frame = Of(with, "game.xs");
        Assert.That(frame.Split('\n'), Has.Length.EqualTo(effects.Split('\n').Length), "its lines stay where they are");
        Assert.That(frame.IndexOf("DescribeOwnEffects()"), Is.LessThan(frame.IndexOf("Tick();")));
        Assert.That(frame.IndexOf("PoseOwnLetters()"), Is.GreaterThan(frame.IndexOf("Tick();")));
    }

    [Test]
    public void RejectsDuplicateEffectAcrossModules()
    {
        var files = new (string Label, string Text)[]
        {
            ("dispatch.xs", "module engine.rich.dispatch; using engine.rich.glyphs;"),
            ("glyphs.xs", "module engine.rich.glyphs; public struct Letter { float2 move; }"),
            ("a.xs", "module mod.a; using engine.rich.glyphs as g; public void pop2(inout g.Letter l, float amount) {}"),
            ("b.xs", "module mod.b; using engine.rich.glyphs as g; public void pop2(inout g.Letter l, float amount) {}"),
        };
        FrameProgram program = FrameProgram.Of(files);
        (_, List<XsError> problems) = RichEffects.Added(program, files);
        Assert.That(problems.Count, Is.EqualTo(1));
        Assert.That(problems[0].Problem, Does.Contain("mod.a"));
        Assert.That(problems[0].Problem, Does.Contain("mod.b"));
    }
}
