using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Hardware <c>[Depth]</c> images and depth-only / explicit-depth <c>[Draw]</c> &amp; <c>[MeshDraw]</c> passes.</summary>
[TestFixture]
public sealed class HardwareDepthTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("hwdepth", ShaderStack.Compose("hwdepth", [new StackFile("graph.slang", source)]));

    [Test]
    public void DepthOnlyDrawCompilesAndRecordsGraphEdges()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(1024, 1024)] [Depth] Image<float> shadow;
            Image<float4> shown;

            [Draw]
            ItemVertex castShadow(ItemVertex v)
            {
                v.depth = 50.0;
                return v;
            }

            [Pixels]
            void light(ItemInput i)
            {
                float d = sampled(shadow, i.uv * 1024.0, float2(1024, 1024)).r;
                shown[group.pixel] = float4(d, d, d, 1.0);
            }

            void graph()
            {
                castShadow(shadow);
                light();
                present(shown);
            }
            """);

        CompiledBuild build = compiled.Build!;
        BuildImage shadow = build.Shape.Images.Single(img => img.Name == "shadow");
        Assert.That(shadow.Depth, Is.True);
        Assert.That(shadow.Format, Is.EqualTo("d32f"));
        Assert.That(shadow.Clear, Is.EqualTo(1f));

        GraphNode draw = GraphPlan.Of(compiled).Nodes.First(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame);
        Assert.That(draw.Call.Target(0), Is.EqualTo(StackBuild.Run.None));
        Assert.That(draw.Call.DepthTarget, Is.EqualTo(0u));

        StackGraph graph = StackGraph.Of(compiled);
        int shadowRes = graph.Resources.ToList().FindIndex(r => r.Name == "shadow");
        int castPass = graph.Passes.ToList().FindIndex(p => p.Name == "castShadow");
        int lightPass = graph.Passes.ToList().FindIndex(p => p.Name == "light");
        Assert.That(graph.Edges, Has.Some.EqualTo(new GraphEdge(castPass, shadowRes, GraphAccess.ReadWrite)));
        Assert.That(graph.Edges, Has.Some.EqualTo(new GraphEdge(lightPass, shadowRes, GraphAccess.Read)));
    }

    [Test]
    public void DepthOnlyDrawWithVoidCutoutShadeCompiles()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(512, 512)] [Depth] Image<float> shadow;
            Image<float4> shown;

            void cutout(ItemInput i)
            {
                if (length(i.uv - 0.5) > 0.4)
                    discard;
            }

            [Draw(shade: cutout)]
            ItemVertex castShadow(ItemVertex v) => v;

            [Pixels]
            void compose(ItemInput i)
            {
                float d = sampled(shadow, i.uv * 512.0, float2(512, 512)).r;
                shown[group.pixel] = float4(d, 0, 0, 1);
            }

            void graph()
            {
                castShadow(shadow);
                compose();
                present(shown);
            }
            """);

        GraphNode draw = GraphPlan.Of(compiled).Nodes.First(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame);
        Assert.That(draw.Call.Target(0), Is.EqualTo(StackBuild.Run.None));
        Assert.That(draw.Call.DepthTarget, Is.EqualTo(0u));
    }

    [Test]
    public void ColourDrawWithExplicitDepthTargetCompiles()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Scale(0.5)] Image<float4> albedo;
            [Scale(0.5)] [Depth] Image<float> gDepth;
            Image<float4> shown;

            float4 gShade(ItemInput i) => float4(i.uv, 0, 1);

            [Draw(shade: gShade)]
            ItemVertex gPass(ItemVertex v) => v;

            [Pixels]
            void compose(ItemInput i, Canvas canvas)
            {
                float2 halfSize = ceil(canvas.size * 0.5);
                float2 at = (float2(group.pixel) + 0.5) * 0.5;
                float4 c = sampled(albedo, at, halfSize);
                float d = sampled(gDepth, at, halfSize).r;
                shown[group.pixel] = float4(c.rgb * d, 1.0);
            }

            void graph()
            {
                gPass(albedo, depth: gDepth);
                compose();
                present(shown);
            }
            """);

        GraphNode draw = GraphPlan.Of(compiled).Nodes.First(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame);
        Assert.That(draw.Call.Target(0), Is.EqualTo(0u));
        Assert.That(draw.Call.DepthTarget, Is.EqualTo(1u));
    }

    [Test]
    public void MismatchedDepthTargetSizeIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Scale(0.5)] Image<float4> albedo;
            [Size(256, 256)] [Depth] Image<float> gDepth;

            float4 gShade(ItemInput i) => float4(1);

            [Draw(shade: gShade)]
            ItemVertex gPass(ItemVertex v) => v;

            void graph() { gPass(albedo, depth: gDepth); }
            """));
        Assert.That(problem!.Message, Does.Contain("different sizes"));
    }

    [Test]
    public void DirectStorageReadOfDepthImageIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Depth] Image<float> z;
            Image<float4> shown;

            [Draw]
            ItemVertex cast(ItemVertex v) => v;

            [Pixels]
            void compose(ItemInput i) { shown[group.pixel] = float4(z[group.pixel]); }

            void graph()
            {
                cast(z);
                compose();
                present(shown);
            }
            """));
        Assert.That(problem!.Message, Does.Contain("sampled(z"));
    }

    [Test]
    public void DepthOnNonFloatImageIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Depth] Image<float4> bad;
            void graph() {}
            """));
        Assert.That(problem!.Message, Does.Contain("Image<float>"));
    }

    [Test]
    public void DepthStencilAndStencilDrawsCompile()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [DepthStencil] Image<float> gDepth;
            Image<float4> albedo;
            [Clear(1.0)] Image<float> shadow;
            Image<float4> shown;

            float4 gShade(ItemInput i) => float4(1);
            float mark(ItemInput i) => 0.0;

            [Draw(shade: gShade)]
            ItemVertex gPass(ItemVertex v) => v;

            [StencilClear] [StencilVolume] [Draw]
            ItemVertex volume(ItemVertex v) => v;

            [StencilNotEqual] [Draw(shade: mark)]
            ItemVertex mask(ItemVertex v) => v;

            [Pixels]
            void compose(ItemInput i) => shown[group.pixel] = float4(shadow[group.pixel], 0, 0, 1);

            void graph()
            {
                gPass(albedo, depth: gDepth);
                volume(gDepth);
                mask(shadow, depth: gDepth);
                compose();
                present(shown);
            }
            """);

        CompiledBuild build = compiled.Build!;
        BuildImage ds = build.Shape.Images.Single(img => img.Name == "gDepth");
        Assert.That(ds.Depth, Is.True);
        Assert.That(ds.Stencil, Is.True);
        Assert.That(ds.Format, Is.EqualTo("d24s8"));

        CompiledDraw vol = build.Passes.Single(p => p.Name == "volume").Drawn!;
        Assert.That(vol.Stencil, Is.EqualTo(StencilMode.Volume));
        Assert.That(vol.StencilClear, Is.True);

        CompiledDraw m = build.Passes.Single(p => p.Name == "mask").Drawn!;
        Assert.That(m.Stencil, Is.EqualTo(StencilMode.NotEqual));
        Assert.That(m.StencilClear, Is.False);
    }
}
