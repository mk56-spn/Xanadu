using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Tests for Phase C reaction lowering (<c>SceneReactions</c>) and <c>RichEffects</c> table generation.</summary>
public sealed class ReactiveUiTests
{
    [Test]
    public void LowersWhenAlwaysAndOnInScene()
    {
        const string source = """
            module menu;
            component Pose { float scale = 1; float turn; }
            component Glow { float value; }
            event Clicked { Entity widget; }
            tag Hot;
            bool hovered(Entity e) { return true; }
            scene Menu {
                Hot Play {
                    Pose; Glow;
                    when (hovered) { Pose.scale = 1.1 : spring(0.25); Glow.value = 1 : ease(0.1); }
                    always { Glow.value = 0.5; }
                    on Clicked { Pose.turn += 6.28 : spring(0.6); flash Glow.value = 3 : ease(0.5); }
                }
            }
            """;

        (string text, List<XsError> problems) = SceneReactions.LowerFile("menu.xs", source);
        Assert.That(problems, Is.Empty);
        Assert.That(text, Does.Contain("using engine.react as _react;"));
        Assert.That(text, Does.Contain("void _react_Menu("));
        Assert.That(text, Does.Contain("void _on_Menu_Clicked("));
        Assert.That(text, Does.Contain("public void React()"));
        Assert.That(text, Does.Contain("hovered(self)"));
        Assert.That(text, Does.Contain("_react.spring(_d, 0.25)"));
        Assert.That(text, Does.Contain("_react.ease(_d, 0.1)"));
        Assert.That(text, Does.Contain("base += _react.wide(6.28)"));
    }

    [Test]
    public void LowersPrefabReactionsWithPrefabMotions()
    {
        const string source = """
            module cards;
            component Pose { float scale = 1; }
            bool active(Entity e) { return true; }
            prefab Card {
                Pose;
                when (active) { Pose.scale = 1.2 : spring(0.2); }
            }
            """;

        (string text, List<XsError> problems) = SceneReactions.LowerFile("cards.xs", source);
        Assert.That(problems, Is.Empty);
        Assert.That(text, Does.Contain("void _react_Card(Entity self, Card)"));
        Assert.That(text, Does.Contain("_react.PrefabMotions4"));
        Assert.That(text, Does.Contain("public void React()"));
    }

    [Test]
    public void RejectsMoreThan16DrivenFields()
    {
        string assigns = string.Join(" ", Enumerable.Range(0, 17).Select(i => $"C.f{i} = 1;"));
        string source = $$"""
            module big;
            component C { float f0; }
            scene S { C Item { always { {{assigns}} } } }
            """;

        (_, List<XsError> problems) = SceneReactions.LowerFile("big.xs", source);
        Assert.That(problems.Count, Is.EqualTo(1));
        Assert.That(problems[0].Problem, Does.Contain("16"));
    }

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
    public void DiscoversUserEffectAndGeneratesDispatchTable()
    {
        var files = new (string Label, string Text)[]
        {
            ("dispatch.xs", "module engine.rich.dispatch; using engine.rich.glyphs;"),
            ("glyphs.xs", "module engine.rich.glyphs; public struct Letter { float2 move; } public struct Ink { float4 colour; } public struct Under { float grow; }"),
            ("user.xs", """
                module user.fx;
                using engine.rich.glyphs as g;
                public void bob(inout g.Letter l, float amount, float height = 5.0) { l.move.y += amount * height; }
                void Start() { string s = "[bob height=8]hi[/bob]"; }
                """),
        };
        FrameProgram program = FrameProgram.Of(files);
        (List<(string Label, string Text)>? updated, List<XsError> problems) = RichEffects.Added(program, files);
        Assert.That(problems, Is.Empty);
        Assert.That(updated, Is.Not.Null);
        string generated = updated!.First(f => f.Label == "dispatch.xs").Text;
        Assert.That(generated, Does.Contain("bob("));
        Assert.That(generated, Does.Contain("using user.fx as _rfx0;"));
        Assert.That(generated, Does.Contain($"0x{RichEffects.NameHash("bob"):X8}u"));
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
