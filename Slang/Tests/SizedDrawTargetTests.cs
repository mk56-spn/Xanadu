using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><c>[Draw]</c> and <c>[MeshDraw]</c> into <c>[Size(w, h)]</c> and <c>[Scale(s)]</c> images.</summary>
[TestFixture]
public sealed class SizedDrawTargetTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("sized", ShaderStack.Compose("sized", [new StackFile("graph.slang", source)]));

    [Test]
    public void DrawIntoFixedSizeImageCompiles()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(512, 512)] Image<float4> shadow;
            Image<float4> shown;

            float4 shadowShade(ItemInput i) => float4(i.uv, 0, 1);

            [Draw(shade: shadowShade)]
            ItemVertex shadowPass(ItemVertex v) => v;

            [Pixels]
            void compose(ItemInput i) { shown[group.pixel] = sampled(shadow, i.uv * 512.0, float2(512, 512)); }

            void graph()
            {
                shadowPass(shadow);
                compose();
                present(shown);
            }
            """);

        CompiledBuild build = compiled.Build!;
        ImageSize size = build.Shape.Images.Single(img => img.Name == "shadow").Size;
        Assert.That(size.Fixed, Is.True);
        Assert.That((size.Width, size.Height), Is.EqualTo((512, 512)));
        Assert.That(GraphPlan.Of(compiled).Nodes.Any(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame), Is.True);
    }

    [Test]
    public void DrawIntoMatchingScaledTargetsCompiles()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Scale(0.5)] Image<float4> albedo;
            [Scale(0.5)] Image<float4> normal;
            Image<float4> shown;

            struct GOut { float4 a; float4 n; };
            GOut gShade(ItemInput i) { return { float4(i.uv, 0, 1), float4(0, 1, 0, 1) }; }

            [Draw(shade: gShade)]
            ItemVertex gPass(ItemVertex v) => v;

            [Pixels]
            void compose(ItemInput i, Canvas canvas)
            {
                float2 halfSize = ceil(canvas.size * 0.5);
                float2 at = (float2(group.pixel) + 0.5) * 0.5;
                shown[group.pixel] = sampled(albedo, at, halfSize) * 0.5 + sampled(normal, at, halfSize) * 0.5;
            }

            void graph()
            {
                gPass(albedo, normal);
                compose();
                present(shown);
            }
            """);

        CompiledBuild build = compiled.Build!;
        Assert.That(build.Shape.Images.Single(img => img.Name == "albedo").Size.Scale, Is.EqualTo(0.5f));
        Assert.That(build.Shape.Images.Single(img => img.Name == "normal").Size.Scale, Is.EqualTo(0.5f));
    }

    [Test]
    public void DrawIntoMismatchedTargetSizesIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Scale(0.5)] Image<float4> half;
            [Size(256, 256)] Image<float4> fixedImg;

            struct GOut { float4 a; float4 b; };
            GOut gShade(ItemInput i) { return { float4(1), float4(1) }; }

            [Draw(shade: gShade)]
            ItemVertex gPass(ItemVertex v) => v;

            void graph() { gPass(half, fixedImg); }
            """));
        Assert.That(problem!.Message, Does.Contain("different sizes"));
    }
}
