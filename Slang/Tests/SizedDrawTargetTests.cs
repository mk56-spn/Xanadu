using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Draws into fixed-size (<c>image T name[w, h]</c>) and scaled (<c>[Scale(s)]</c>) images.</summary>
[TestFixture]
public sealed class SizedDrawTargetTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("sized", ShaderStack.Compose("sized", [new StackFile("graph.xs", source)]));

    /// <summary>A draw over the box merging <paramref name="merges"/>.</summary>
    private static string Draw(string name, string writes, string merges) => $$"""
        system {{name}} once writes {{writes}}
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                {{merges}}
            }
        }
        """;

    [Test]
    public void ADrawIntoAFixedSizeImageCompiles()
    {
        CompiledShader compiled = Compile($$"""
            import xanadu;

            image float4 shadow[512, 512];
            image float4 shown;

            {{Draw("shadowPass", "shadow", "merge float4(f.uv, 0, 1) into shadow;")}}

            system compose each pixel px in shown reads shadow { px.value = sampled(shadow, px.uv * 512.0, float2(512, 512)); }

            present(shown);
            """);

        ImageSize size = compiled.Build!.Shape.Images.Single(img => img.Name == "shadow").Size;
        Assert.That(size.Fixed, Is.True);
        Assert.That((size.Width, size.Height), Is.EqualTo((512, 512)));
        Assert.That(GraphPlan.Of(compiled).Nodes.Any(n => n.Kind == NodeKind.Draw && !n.Call.OntoFrame), Is.True);
    }

    [Test]
    public void ADrawIntoMatchingScaledImagesCompiles()
    {
        CompiledShader compiled = Compile($$"""
            import xanadu;

            [Scale(0.5)] image float4 albedo;
            [Scale(0.5)] image float4 normal;
            image float4 shown;

            {{Draw("gPass", "albedo, normal", "merge float4(f.uv, 0, 1) into albedo;\n        merge float4(0, 1, 0, 1) into normal;")}}

            system compose each pixel px in shown reads albedo, normal
            {
                float2 halfSize = ceil(px.canvas.size * 0.5);
                float2 at = (float2(px.at) + 0.5) * 0.5;
                px.value = sampled(albedo, at, halfSize) * 0.5 + sampled(normal, at, halfSize) * 0.5;
            }

            present(shown);
            """);

        CompiledBuild build = compiled.Build!;
        Assert.That(build.Shape.Images.Single(img => img.Name == "albedo").Size.Scale, Is.EqualTo(0.5f));
        Assert.That(build.Shape.Images.Single(img => img.Name == "normal").Size.Scale, Is.EqualTo(0.5f));
    }

    [Test]
    public void ADrawIntoImagesOfDifferentSizesIsRefused()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile($$"""
            import xanadu;

            [Scale(0.5)] image float4 half;
            image float4 fixedImg[256, 256];

            {{Draw("gPass", "half, fixedImg", "merge float4(1) into half;\n        merge float4(1) into fixedImg;")}}

            present(half);
            """));
        Assert.That(problem!.Message, Does.Contain("different sizes"));
    }
}
