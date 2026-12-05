using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><c>sampled(image, at, size)</c>: a pixel system or a draw reads a float4 image through the GPU's filter.</summary>
[TestFixture]
public sealed class SampledImageTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("sampled", ShaderStack.Compose("sampled", [new StackFile("graph.xs", source)]));

    /// <summary>A half-size glow, read back over the box through its sampler.</summary>
    private const string Reader = """
        import xanadu;

        [Scale(0.5)] image float4 glow;
        image float4 shown;

        system soft each pixel px in glow { px.value = float4(px.uv, 0, 1); }

        system look each pixel px in shown reads glow
        {
            px.value = sampled(glow, (float2(px.at) + 0.5) / 2, ceil(px.canvas.size / 2));
        }

        present(shown);
        """;

    /// <summary>A draw over the box, after the pixel system, merging into <c>shown</c> what <paramref name="look"/> says.</summary>
    private static string Drawn(string look) => Reader + $$"""

        system flat after look once reads glow writes shown
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                merge {{look}} into shown;
            }
        }
        """;

    private static CompiledPass Pass(CompiledShader compiled, string name) => compiled.Build!.Passes.Single(pass => pass.Name == name);

    [Test]
    public void APixelSystemReadsTheImageThroughASampler()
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
    public void ASystemThatWritesTheImageItSamplesIsRefused()
    {
        string both = Reader.Replace("system look each pixel px in shown reads glow", "system look after soft each pixel px in shown writes glow")
            .Replace("px.value = sampled(", "glow[px.at / 2] = 0;\n    px.value = sampled(");

        Assert.That(() => Compile(both), Throws.Exception.With.Message.Contains("touches it as an image too"));
    }

    [Test]
    public void AHandleGoesThroughAHelperAndKeepsTheSampler()
    {
        string helped = Reader.Replace("system look", """
            float4 twice(Sampled image, float2 at, float2 size) { return image.at(at, size) * 0.5 + image.at(at + 1, size) * 0.5; }

            system look
            """).Replace("sampled(glow, (float2(px.at) + 0.5) / 2, ceil(px.canvas.size / 2))",
            "twice(sampled(glow), (float2(px.at) + 0.5) / 2, ceil(px.canvas.size / 2))");
        CompiledPass look = Pass(Compile(helped), "look");

        Assert.That(look.Sampled, Has.Length.EqualTo(1));
        Assert.That(SpirvScan.Binds(look.Shader.Spirv, 0, SlangShaders.PixelSamplers), Is.True);
    }

    [Test]
    public void AHandleInADrawBindsASampler()
    {
        CompiledPass flat = Pass(Compile(Drawn("sampled(glow).at(f.uv * 4, float2(4))")), "flat");

        Assert.That(flat.Drawn!.Sampled, Has.Length.EqualTo(1));
        Assert.That(flat.Drawn.Reads, Is.Empty);
        Assert.That(SpirvScan.Binds(flat.Drawn.Fragment.Spirv, 2, flat.Drawn.SamplerBase), Is.True);
    }

    [Test]
    public void ADrawReadsAnImageThroughASampler()
    {
        CompiledPass flat = Pass(Compile(Drawn("sampled(glow, f.uv * 4, float2(4))")), "flat");

        Assert.That(flat.Drawn!.Sampled, Has.Length.EqualTo(1));
        Assert.That(flat.Drawn.Reads, Is.Empty);
        Assert.That(flat.Sampled, Has.Length.EqualTo(1));
    }

    [Test]
    public void AHandleOutsidePixelsOrDrawIsRefused()
    {
        string compute = Reader + """

            list float4 outBuf[4];
            system probe after soft each i < 4 reads glow writes outBuf { outBuf[i] = sampled(glow).at(float2(i, 0), float2(4)); }
            """;

        Assert.That(() => Compile(compute), Throws.Exception.With.Message.Contains("only in a pixel system or a draw"));
    }

    [Test]
    public void ADrawReadingScreenAndDepthSetsFlagsAndGraphEdges()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            system glass once
            {
                ItemVertex corner(uint k) { return item.corner(k); }
                raster 4 corners of corner as strip

                each fragment ItemInput f
                {
                    float4 bg = sampleScreen(f.screenUv);
                    float d = sampleDepth(f.screenUv);
                    merge float4(bg.rgb * d, 0.8) into frame with blend mix;
                }
            }
            """);

        CompiledPass glass = Pass(compiled, "glass");
        Assert.That(glass.ReadsScreen, Is.True);
        Assert.That(glass.ReadsDepth, Is.True);
        Assert.That(glass.Drawn!.ReadsScreen, Is.True);
        Assert.That(glass.Drawn.ReadsDepth, Is.True);

        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.ReadsScreen, Is.True);
        Assert.That(plan.BreaksPass, Is.False); // a draw onto the frame needs no break mid-frame

        StackGraph graph = StackGraph.Of(compiled);
        int glassPass = graph.Passes.ToList().FindIndex(p => p.Name == "glass");
        int screenRes = graph.Resources.ToList().FindIndex(r => r.Kind == GraphResourceKind.Screen);
        Assert.That(screenRes, Is.GreaterThanOrEqualTo(0));
        Assert.That(graph.Edges, Has.Some.EqualTo(new GraphEdge(glassPass, screenRes, GraphAccess.Read)));
    }

    [Test]
    public void AnImageDrawReadingTheScreenRunsMidFrame()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            image float4 refracted;

            system refract once writes refracted
            {
                ItemVertex corner(uint k) { return item.corner(k); }
                raster 4 corners of corner as strip

                each fragment ItemInput f
                {
                    merge sampleScreen(f.screenUv) into refracted;
                }
            }

            present(refracted);
            """);

        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.ReadsScreen, Is.True);
        Assert.That(plan.BreaksPass, Is.True);
        Assert.That(plan.Nodes.First(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame).Place, Is.EqualTo(NodePlace.MidFrame));
    }

    [Test]
    public void FloatAndFloat2ImagesSampleWithTheirSizes()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Scale(0.5)] image float ao;
            [Scale(0.25)] image float2 vel;
            image float4 shown;

            system compose each pixel px in shown reads ao, vel
            {
                float a = sampled(ao, (float2(px.at) + 0.5) * 0.5, ao.size).r;
                float2 v = sampled(vel, (float2(px.at) + 0.5) * 0.25, vel.size).rg;
                px.value = float4(a, v.x, 0, 1);
            }

            present(shown);
            """);

        CompiledPass compose = Pass(compiled, "compose");
        Assert.That(compose.Sampled, Has.Length.EqualTo(2));
        Assert.That(compose.Images, Has.Length.EqualTo(1));
    }
}
