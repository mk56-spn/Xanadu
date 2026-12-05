using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>A draw with more outputs than a render pass has targets: its narrow ones share textures' channels.</summary>
[TestFixture]
public sealed class ImagePackingTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("packing", ShaderStack.Compose("packing", [new StackFile("graph.xs", source)]));

    private const string Six = """
        import xanadu;

        image float a;
        [Clear(1)] image float b;
        image float c;
        image float d;
        image float2 e;
        image uint f;
        image float4 shown;

        system flat once writes a, b, c, d, e, f
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster grid(4, 4) of corner

            each fragment ItemInput i
            {
                merge 0.1 into a;
                merge 0.2 into b;
                merge 0.3 into c;
                merge 0.4 into d;
                merge i.uv into e;
                merge 7u into f;
            }
        }

        system sum after flat each pixel px in shown reads a, b, c, d, e, f
        {
            px.value = float4(a[px.at] + b[px.at] + c[px.at] + d[px.at], e[px.at], float(f[px.at]));
        }

        present(shown);
        """;

    [Test]
    public void SixOutputsTakeThreeTargets()
    {
        DrawLayout layout = DrawLayout.Of([
            new("a", "float"), new("b", "float"), new("c", "float"), new("d", "float"), new("e", "float2"), new("f", "uint"),
        ]);

        Assert.That(layout.Targets, Is.EqualTo(new[] { "float4", "float2", "uint" }));
        Assert.That(layout.Slots.Select(s => (s.Target, s.Channel)), Is.EqualTo(new[] { (0, 0), (0, 1), (0, 2), (0, 3), (1, 0), (2, 0) }));
    }

    [Test]
    public void FourOutputsKeepATargetEach()
    {
        DrawLayout layout = DrawLayout.Of([new("a", "float"), new("b", "float"), new("c", "uint"), new("d", "float2")]);

        Assert.That(layout.Packs, Is.False);
        Assert.That(layout.Targets, Is.EqualTo(new[] { "float", "float", "uint", "float2" }));
    }

    [Test]
    public void TheFourFloatsBecomeOneTextureClearedChannelByChannel()
    {
        CompiledShader compiled = Compile(Six);
        StackBuild build = compiled.Build!.Shape;

        Assert.That(build.Packs, Has.Count.EqualTo(1));
        BuildImage texture = build.Images[build.Packs[0].Texture];
        Assert.That(texture.Name, Is.EqualTo("a+b+c+d"));
        Assert.That(texture.Format, Is.EqualTo("rgba32f"));
        Assert.That(texture.ClearTexel, Is.EqualTo(new System.Numerics.Vector4(0, 1, 0, 0)));
        Assert.That(build.Images.Select(i => i.Name), Is.EqualTo(new[] { "a+b+c+d", "e", "f", "shown" }));
    }

    [Test]
    public void ThePackedDrawNamesThreeTargets()
    {
        CompiledShader compiled = Compile(Six);
        GraphNode draw = GraphPlan.Of(compiled).Nodes.First(n => n.Kind == NodeKind.Draw && n.Place != NodePlace.Exit);

        Assert.That(Enumerable.Range(0, 4).Select(k => draw.Call.Target(k)), Is.EqualTo(new uint[] { 0, 1, 2, StackBuild.Run.None }));
    }

    [Test]
    public void APackedImagePassedOnWholeIsAProblem()
    {
        string passedOn = Six.Replace("system sum", "float first(RWTexture2D<float> t) { return t[uint2(0)]; }\n\nsystem sum")
            .Replace("px.value = float4(", "px.value = first(a) + float4(");

        Assert.That(() => Compile(passedOn), Throws.Exception.With.Message.Contains("can't be passed on whole"));
    }
}
