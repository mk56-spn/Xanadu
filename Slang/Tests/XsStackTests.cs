using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang stacks through the compile (Docs/xslang/migration.md §8): the plan made from the typed program.</summary>
[TestFixture]
public sealed class XsStackTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    [Test]
    public void AUniformStartsAtItsValue()
    {
        CompiledShader compiled = Compile("import xanadu;\n[Default(3, 4)] uniform float2 size;\n[Fit] [Default(0.5)] uniform float scale;\n[Default(colours.white)] uniform colour tint;\n"
            + "float4 shade(ItemInput i) { return tint * scale * size.x; }\n");
        Assert.That(compiled.Build, Is.Null);
        Assert.That(compiled.Params.Single(param => param.Name == "size").Default, Is.EqualTo(new System.Numerics.Vector4(3, 4, 0, 0)));
        Assert.That(compiled.Params.Single(param => param.Name == "scale").Default.X, Is.EqualTo(0.5f));
        Assert.That(compiled.Params.Single(param => param.Name == "tint").Default, Is.EqualTo(System.Numerics.Vector4.One));
    }

    [Test]
    public void AUniformWithAValueAfterItIsRefused() =>
        Assert.That(() => Compile("import xanadu;\nuniform float k = 2;\nfloat4 shade(ItemInput i) { return k; }\n"),
            Throws.InvalidOperationException.With.Message.Contains("[Default(…)] uniform float k;"));

    [Test]
    public void ALoneShadeHasNoPlan() =>
        Assert.That(Compile("import xanadu;\nconst float K = 2;\nfloat4 shade(ItemInput i) { return K; }\n").Build, Is.Null);

    /// <summary>light is written first and reads far, so measure runs first; present comes last.</summary>
    private const string Cached = """
        import xanadu;

        [Cached] image float4 far;
        image float4 shown;
        [History(shown)] image float4 before;

        system light each pixel px in shown
            reads far, before
        {
            px.value = far[px.at] * 0.5 + before[px.at] * 0.5;
        }

        system measure each pixel px in far
        {
            px.value = float4(length(px.centred), 0, 0, 1);
        }

        present(shown);
        """;

    [Test]
    public void PixelSystemsRunInTheOrderTheirDataSays()
    {
        StackBuild plan = Compile(Cached).Build!.Shape;
        string[] run = [.. plan.Schedule.Select(step => step switch
        {
            BuildCall call => plan.Passes[call.Pass].Name,
            BuildDraw draw => plan.Passes[draw.Pass].Name,
            _ => "?",
        })];
        Assert.That(run, Is.EqualTo(new[] { "measure", "light", "present_shown" }));
    }

    [Test]
    public void ImagesKeepTheirLives()
    {
        StackBuild plan = Compile(Cached).Build!.Shape;
        Assert.That(plan.Images.Select(image => (image.Name, image.Life)), Is.EqualTo(new[]
        {
            ("far", ImageLife.Cached), ("shown", ImageLife.Frame), ("before", ImageLife.History),
        }));
        Assert.That(plan.Images[2].Source, Is.EqualTo(1));
    }

    [Test]
    public void AnUndeclaredReadIsRefusedAtItsLine()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Cached.Replace("reads far, before", "reads before")));
        Assert.That(problem!.Message, Does.StartWith("xs/graph.xs(7): error: light uses far"));
    }

    [Test]
    public void WhatIsntBuiltYetSaysSo() =>
        Assert.That(() => Compile("import xanadu;\nimage float4 shown;\nblur(shown);\n"), Throws.InvalidOperationException.With.Message.Contains("doesn't build the use blur"));

    /// <summary>record is written first and reads what move writes; both before look, which reads them.</summary>
    private const string Kept = """
        import xanadu;

        struct Ball { float2 at; float2 velocity; };
        resource Ball ball;
        const uint MOST = 16;
        list float trail[MOST];
        image float4 shown;

        system record each i < MOST
            reads ball
            writes trail
        {
            trail[i] = ball.at.x + i;
        }

        system move once
            writes ball
        {
            ball.at += ball.velocity * dt;
        }

        system look each pixel px in shown
            reads ball, trail
        {
            px.value = float4(trail[0], ball.at, 1);
        }

        present(shown);
        """;

    [Test]
    public void ListsAndResourcesAreBuffersAndOrderTheSystems()
    {
        StackBuild plan = Compile(Kept).Build!.Shape;
        Assert.That(plan.Buffers.Select(buffer => (buffer.Name, buffer.Count, buffer.Stored)), Is.EqualTo(new[] { ("ball", 1L, true), ("trail", 16L, false) }));
        Assert.That(plan.Schedule.OfType<BuildCall>().Select(call => plan.Passes[call.Pass].Name), Is.EqualTo(new[] { "move", "record", "look" }));
        Assert.That(plan.Passes.Single(pass => pass.Name == "move").Threads, Is.EqualTo(1));
    }

    /// <summary>speck is written first and draws the dots move writes, so move runs first; speck blends what it merges.</summary>
    private const string Drawn = """
        import xanadu;

        struct Dot { float2 at; };
        const uint COUNT = 40;
        list Dot dots[COUNT];

        system speck each row k (in Dot d) in dots
        {
            ItemVertex corner(uint c)
            {
                ItemVertex v = item.corner(c);
                v.position = v.rest.position + d.at + (v.uv - 0.5) * 4;
                return v;
            }
            raster 4 corners of corner as strip
            each fragment ItemInput f
            {
                merge f.colour into frame with blend add;
            }
        }

        system move each row k (inout Dot d) in dots
        {
            d.at += float2(k, 1) * dt;
        }
        """;

    [Test]
    public void ADrawIsCopiedOverItsRowsAfterTheirWriter()
    {
        StackBuild plan = Compile(Drawn).Build!.Shape;
        Assert.That(plan.Schedule.Select(step => step.GetType().Name), Is.EqualTo(new[] { nameof(BuildCall), nameof(BuildDraw) }));
        BuildPass speck = plan.Passes.Single(pass => pass.Name == "speck");
        Assert.That((speck.CopiesName, speck.Blend), Is.EqualTo(("COUNT", (Xanadu.Core.Rendering.BlendMode?)Xanadu.Core.Rendering.BlendMode.Add)));
    }

    [Test]
    public void ADrawWritesNoRows() =>
        Assert.That(() => Compile(Drawn.Replace("speck each row k (in Dot d)", "speck each row k (inout Dot d)")),
            Throws.InvalidOperationException.With.Message.Contains("a draw reads its rows"));

    [Test]
    public void XSlangsWordsAreKeywordsInAnXsFileOnly()
    {
        const string line = "system move each i < n reads once";
        HashSet<string> none = [];
        TokenKind KindOf(string word, bool xslang) =>
            SlangSyntax.Tokens(line, none, none, xslang: xslang).First(token => line[token.Start..token.End] == word).Kind;

        Assert.That(new[] { "each", "reads", "once" }.Select(word => KindOf(word, true)), Is.All.EqualTo(TokenKind.Keyword));
        Assert.That(new[] { "each", "reads", "once" }.Select(word => KindOf(word, false)), Is.All.EqualTo(TokenKind.Plain));
        Assert.That(SlangSyntax.Tokens("max(a, b)", none, none, xslang: true)[0].Kind, Is.EqualTo(TokenKind.Function));
    }
}
