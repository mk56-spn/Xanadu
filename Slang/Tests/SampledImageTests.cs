using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><c>sampled(image, at, size)</c>: a pixel pass reads a float4 image through the GPU's filter; elsewhere it filters by hand.</summary>
[TestFixture]
public sealed class SampledImageTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("sampled", ShaderStack.Compose("sampled", [new StackFile("graph.slang", source)]));

    /// <summary>A half-size glow, read back over the box through its sampler.</summary>
    private const string Reader = """
        import xanadu;

        [Scale(0.5)] Image<float4> glow;
        Image<float4> shown;

        [Pixels(8, 8, over: glow)]
        void soft(ItemInput i) { glow[group.pixel] = float4(i.uv, 0, 1); }

        [Pixels(8, 8)]
        void look(ItemInput i, Canvas canvas)
        {
            shown[group.pixel] = sampled(glow, (float2(group.pixel) + 0.5) / 2, ceil(canvas.size / 2));
        }

        void graph() { soft(); look(); present(shown); }
        """;

    private static CompiledPass Pass(CompiledShader compiled, string name) => compiled.Build!.Passes.Single(pass => pass.Name == name);

    [Test]
    public void APixelPassReadsTheImageThroughASampler()
    {
        CompiledShader compiled = Compile(Reader);
        int glow = compiled.Build!.Shape.Images.ToList().FindIndex(image => image.Name == "glow");
        CompiledPass look = Pass(compiled, "look");

        Assert.That(look.Sampled, Is.EqualTo(new[] { glow }));
        Assert.That(look.Images, Does.Not.Contain(glow));
        // Its sampler sits after the canvas's two; nothing is read where unplaced ones park.
        Assert.That(SpirvScan.Binds(look.Shader.Spirv, 0, SlangShaders.PixelSamplers), Is.True);
        Assert.That(SpirvScan.Binds(look.Shader.Spirv, 0, StackBuild.UnplacedSampler + glow), Is.False);
    }

    [Test]
    public void APassThatWritesTheImageItSamplesIsRefused()
    {
        string both = Reader.Replace("shown[group.pixel] = sampled(", "glow[group.pixel / 2] = 0;\n    shown[group.pixel] = sampled(");

        Assert.That(() => Compile(both), Throws.Exception.With.Message.Contains("touches it as an image too"));
    }

    [Test]
    public void AHandleGoesThroughAHelperAndKeepsTheSampler()
    {
        string helped = Reader.Replace("[Pixels(8, 8)]\nvoid look", """
            float4 twice(Sampled image, float2 at, float2 size) { return image.at(at, size) * 0.5 + image.at(at + 1, size) * 0.5; }

            [Pixels(8, 8)]
            void look
            """).Replace("sampled(glow, (float2(group.pixel) + 0.5) / 2, ceil(canvas.size / 2))",
            "twice(sampled(glow), (float2(group.pixel) + 0.5) / 2, ceil(canvas.size / 2))");
        CompiledShader compiled = Compile(helped);
        CompiledPass look = Pass(compiled, "look");

        Assert.That(look.Sampled, Has.Length.EqualTo(1));
        Assert.That(SpirvScan.Binds(look.Shader.Spirv, 0, SlangShaders.PixelSamplers), Is.True);
    }

    [Test]
    public void AHandleInADrawPassBindsASampler()
    {
        string drawn = Reader.Replace("void graph() { soft(); look(); present(shown); }", """
            [Draw(1, 1, shade: flatLook)]
            ItemVertex flat(ItemVertex v) { return v; }
            float4 flatLook(ItemInput i) { return sampled(glow).at(i.uv * 4, float2(4)); }

            void graph() { soft(); look(); flat(shown); present(shown); }
            """);

        CompiledPass flat = Pass(Compile(drawn), "flat");
        Assert.That(flat.Drawn!.Sampled, Has.Length.EqualTo(1));
        Assert.That(flat.Drawn.Reads, Is.Empty);
        Assert.That(SpirvScan.Binds(flat.Drawn.Fragment.Spirv, 2, flat.Drawn.SamplerBase), Is.True);
    }

    [Test]
    public void AHandleOutsidePixelsOrDrawIsRefused()
    {
        string compute = Reader.Replace("void graph() { soft(); look(); present(shown); }", """
            [Size(4)] List<float4> outBuf;
            [Pass(4, over: 4)]
            void probe(uint i) { outBuf[i] = sampled(glow).at(float2(i, 0), float2(4)); }

            void graph() { soft(); probe(); look(); present(shown); }
            """);

        Assert.That(() => Compile(compute), Throws.Exception.With.Message.Contains("only in a [Pixels] or [Draw] pass"));
    }

    [Test]
    public void DrawReadsGraphImageThroughSampler()
    {
        string drawn = Reader.Replace("void graph() { soft(); look(); present(shown); }", """
            [Draw(1, 1, shade: flatLook)]
            ItemVertex flat(ItemVertex v) { return v; }
            float4 flatLook(ItemInput i) { return sampled(glow, i.uv * 4, float2(4)); }

            void graph() { soft(); look(); flat(shown); present(shown); }
            """);

        CompiledPass flat = Pass(Compile(drawn), "flat");
        Assert.That(flat.Drawn!.Sampled, Has.Length.EqualTo(1));
        Assert.That(flat.Drawn.Reads, Is.Empty);
        Assert.That(flat.Sampled, Has.Length.EqualTo(1));
    }

    [Test]
    public void DrawReadingScreenAndDepthSetsFlagsAndGraphEdges()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Draw(1, 1, shade: glassShade, blend: mix)]
            ItemVertex glass(ItemVertex v) => v;

            float4 glassShade(ItemInput i)
            {
                float4 bg = sampleScreen(i.screenUv);
                float d = sampleDepth(i.screenUv);
                return float4(bg.rgb * d, 0.8);
            }

            void graph() { glass(frame); }
            """);

        CompiledPass glass = Pass(compiled, "glass");
        Assert.That(glass.ReadsScreen, Is.True);
        Assert.That(glass.ReadsDepth, Is.True);
        Assert.That(glass.Drawn!.ReadsScreen, Is.True);
        Assert.That(glass.Drawn.ReadsDepth, Is.True);

        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.ReadsScreen, Is.True);
        Assert.That(plan.BreaksPass, Is.False); // exit draw onto frame doesn't need mid-frame break

        StackGraph graph = StackGraph.Of(compiled);
        int glassPass = graph.Passes.ToList().FindIndex(p => p.Name == "glass");
        int screenRes = graph.Resources.ToList().FindIndex(r => r.Kind == GraphResourceKind.Screen);
        Assert.That(screenRes, Is.GreaterThanOrEqualTo(0));
        Assert.That(graph.Edges, Has.Some.EqualTo(new GraphEdge(glassPass, screenRes, GraphAccess.Read)));
    }

    [Test]
    public void ImageDrawReadingScreenRunsMidFrame()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            Image<float4> refracted;

            [Draw(1, 1, shade: refractShade)]
            ItemVertex refract(ItemVertex v) => v;

            float4 refractShade(ItemInput i) => sampleScreen(i.screenUv);

            void graph()
            {
                refract(refracted);
                present(refracted);
            }
            """);

        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.ReadsScreen, Is.True);
        Assert.That(plan.BreaksPass, Is.True);
        Assert.That(plan.Nodes.First(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame).Place, Is.EqualTo(NodePlace.MidFrame));
    }

    [Test]
    public void ImageSizeAndFloatOrFloat2AndDepthStencilSamplingCompile()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Scale(0.5)] Image<float> ao;
            [Scale(0.25)] Image<float2> vel;
            [DepthStencil] Image<float> gDepth;
            Image<float4> shown;

            [Draw(1, 1, shade: solidShade)]
            ItemVertex solid(ItemVertex v) => v;
            float4 solidShade(ItemInput i) => float4(1);

            [Pixels]
            void compose(ItemInput i)
            {
                float a = sampled(ao, (float2(group.pixel) + 0.5) * 0.5, ao.size).r;
                float2 v = sampled(vel, (float2(group.pixel) + 0.5) * 0.25, vel.size).rg;
                float d = sampled(gDepth, float2(group.pixel) + 0.5, gDepth.size).r;
                shown[group.pixel] = float4(a, v.x, d, 1);
            }

            void graph()
            {
                solid(shown, depth: gDepth);
                compose();
                present(shown);
            }
            """);

        CompiledPass compose = Pass(compiled, "compose");
        Assert.That(compose.Sampled, Has.Length.EqualTo(3));
        Assert.That(compose.Images, Has.Length.EqualTo(1));
    }
}
