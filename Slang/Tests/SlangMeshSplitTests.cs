using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Detection (XS011), algorithmic multi-mesh splitting, and compilation of the XSlang draw systems they split into.</summary>
[TestFixture]
public sealed class SlangMeshSplitTests
{
    private static readonly IReadOnlySet<string> Types = new HashSet<string>(SlangSyntax.BuiltInTypes);
    private static readonly HashSet<string> Names = [.. Types, "colour", "colours", "beams", "flare"];

    private static string ApplyFix(string source, SlangProblem problem)
    {
        List<string> lines = [.. source.ReplaceLineEndings("\n").Split('\n')];
        List<SlangFix> fixes = SlangFixes.For(problem, lines, Names);
        Assert.That(fixes, Is.Not.Empty, "Expected a split-to-meshes quick fix");
        SlangEdit edit = fixes[0].Edits[0];
        int endLine = edit.EndLine >= 0 ? edit.EndLine : edit.Line;
        string prefix = lines[edit.Line][..edit.From];
        string suffix = lines[endLine][edit.To..];
        lines.RemoveRange(edit.Line, endLine - edit.Line + 1);
        lines.InsertRange(edit.Line, (prefix + edit.Text + suffix).Split('\n'));
        return string.Join('\n', lines);
    }

    private static CompiledShader CompileStack(string name, string source) =>
        SlangShaders.CompileEffectBody(name, ShaderStack.Compose(name, [new StackFile("shade.xs", source)]));

    [Test]
    public void FanAndRibbonSplitAndCompile()
    {
        ShippedLibrary.UseForCompiling();
        const string source = """
            import xanadu;

            [Default(1)] uniform float speed;

            float4 shade(ItemInput i)
            {
                float2 p = i.canvas.centred;
                float3 light = colours.toLinear(colours.cyan.rgb) * beams.fan(p, float2(0, -240), 5, 1.57, 1.0, 0.08, 480, speed);
                light += colours.toLinear(colours.hotPink.rgb) * beams.ribbon(p, float2(-200, 100), float2(200, 100), 10, 22, 3, speed * 3);
                return flare.toColour(light, flare.edgeFade(i.canvas, 0.06)) * i.colour;
            }
            """;

        SlangProblem problem = SlangLint.Check(source, Types).Single(p => p.Rule == SlangRule.SplitToMeshes);
        Assert.That(problem.Message, Does.Contain("6 meshes"));

        string split = ApplyFix(source, problem);
        Assert.That(split, Does.Contain("each _copy < 5"));
        CompiledShader compiled = CompileStack("fan_ribbon_split", split);
        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.Problem, Is.Null);
        Assert.That(plan.Nodes.Count(n => n.Kind == NodeKind.Draw), Is.EqualTo(3));
    }

    [Test]
    public void ScalarAccumulatorSplitsAndCompiles()
    {
        ShippedLibrary.UseForCompiling();
        const string source = """
            import xanadu;

            float4 shade(ItemInput i)
            {
                float2 p = i.canvas.centred;
                float glow = beams.spotlight(p, float2(-240, -200), 0.9, 0.18, 460);
                glow += beams.spotlight(p, float2(240, -200), 2.24, 0.18, 460);
                glow += beams.ribbon(p, float2(-200, 120), float2(200, 120));
                return flare.toColour(colours.toLinear(colours.cyan.rgb) * glow, flare.edgeFade(i.canvas, 0.06)) * i.colour;
            }
            """;

        SlangProblem problem = SlangLint.Check(source, Types).Single(p => p.Rule == SlangRule.SplitToMeshes);
        string split = ApplyFix(source, problem);
        CompiledShader compiled = CompileStack("scalar_beams_split", split);
        Assert.That(GraphPlan.Of(compiled).Problem, Is.Null);
    }

    [Test]
    public void SimpleOrAlreadyGraphedShadersAreNotFlagged()
    {
        const string cheap = """
            import xanadu;
            float4 shade(ItemInput i)
            {
                float2 p = i.canvas.centred;
                float b = beams.laser(p, float2(-100, 0), float2(100, 0));
                return float4(b, b, b, 1);
            }
            """;
        Assert.That(SlangLint.Check(cheap, Types).Where(p => p.Rule == SlangRule.SplitToMeshes), Is.Empty);

        const string alreadyGraph = """
            import xanadu;
            float4 look(ItemInput i) => float4(1);
            system draw once
            {
                ItemVertex corner(uint k) { return item.corner(k); }
                raster 4 corners of corner as strip
                each fragment ItemInput f { merge look(f) into frame; }
            }
            """;
        Assert.That(SlangLint.Check(alreadyGraph, Types).Where(p => p.Rule == SlangRule.SplitToMeshes), Is.Empty);
    }

    [Test]
    public void SdfBadgeSplitsDirectlyOntoFrameAndCompiles()
    {
        ShippedLibrary.UseForCompiling();
        const string source = """
            import xanadu;

            [Default(colours.gold)] uniform colour tint;

            float4 shade(ItemInput i)
            {
                let star = Star(5, 60, 0.5).rotated(time * 0.3);
                let badge = star.melted(Circle(38), 12);
                let dots = Circle(4).repeated(12, 82).rotated(-time * 0.5);
                float pulse = shaping.impulse(frac(beat), 6);

                colour c = colours.midnightBlue;
                c.paint(badge, tint);
                c.paint(badge.outlined(4), colours.white);
                c.paint(Circle(16), colours.midnightBlue);
                c.paint(badge.haloed(40, 2), tint, blend.add);
                c.paint(dots, colours.white);
                c.paint(Circle(82).stroked(2 + 6 * pulse), tint.withAlpha(0.3 + 0.7 * pulse), blend.add);
                return c * i.colour;
            }
            """;

        SlangProblem problem = SlangLint.Check(source, Types).Single(p => p.Rule == SlangRule.SplitToMeshes);
        Assert.That(problem.Message, Does.StartWith("XS011"));
        Assert.That(problem.Message, Does.Contain("6 meshes"));

        string split = ApplyFix(source, problem);
        Assert.That(split, Does.Not.Contain("image float4"));
        Assert.That(split, Does.Contain("shading.canvas = i.rest;"));
        Assert.That(split, Does.Contain("with blend mix"));
        Assert.That(split, Does.Contain("with blend add"));
        Assert.That(split, Does.Contain("raster 4 corners"));
        Assert.That(SlangLint.Check(split, Types).Where(p => p.Rule == SlangRule.SplitToMeshes), Is.Empty);

        CompiledShader compiled = CompileStack("sdf_badge_split", split);
        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.Problem, Is.Null);
        Assert.That(plan.Nodes.Count(n => n.Kind == NodeKind.Draw), Is.EqualTo(7)); // backdrop + 6 shapes
    }

    [Test]
    public void SdfWithMutatingTransformAndPostCompositeSplitsAndCompiles()
    {
        ShippedLibrary.UseForCompiling();
        const string source = """
            import xanadu;

            float4 shade(ItemInput i)
            {
                colour c = colours.black;
                Box card = Box(float2(140, 90), 14);
                card.move(float2(-180, -60));
                c.paint(card, Look(colours.darkSlateBlue, colours.white, 2));
                c.paint(Ellipse(float2(70, 35)).moved(float2(180, -40)).rotated(0.3), colours.cyan);
                c.paint(Heart(50).moved(float2(0, 110)), colours.hotPink);
                c = c.brightened(1.1);
                return c * i.colour;
            }
            """;

        SlangProblem problem = SlangLint.Check(source, Types).Single(p => p.Rule == SlangRule.SplitToMeshes);
        string split = ApplyFix(source, problem);
        Assert.That(split, Does.Contain("image float4 canvasMap;"));
        Assert.That(split, Does.Contain("system compositeDraw after"));

        CompiledShader compiled = CompileStack("sdf_post_split", split);
        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.Problem, Is.Null);
        Assert.That(plan.Nodes.Count(n => n.Kind == NodeKind.Draw), Is.EqualTo(5)); // backdrop + 3 shapes + composite
    }

    [Test]
    public void SdfGuardsSkipStepPanelsAndUnsupportedBlends()
    {
        const string screenBlend = """
            import xanadu;
            float4 shade(ItemInput i)
            {
                colour c = colours.black;
                c.paint(Star(5, 60), colours.gold, blend.screen);
                c.paint(Ellipse(float2(60, 30)), colours.cyan);
                c.paint(Heart(50), colours.hotPink);
                return c;
            }
            """;
        Assert.That(SlangLint.Check(screenBlend, Types).Where(p => p.Rule == SlangRule.SplitToMeshes), Is.Empty);
    }
}
