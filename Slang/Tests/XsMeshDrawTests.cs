using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's mesh draws through the compile (Docs/xslang/migration.md §8, batch E): sizes, copies, the task.</summary>
[TestFixture]
public sealed class XsMeshDrawTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    private const string Stars = """
        import xanadu;

        uint some(Cell c) { return c.index % 2; }

        system star launch grid(4, 3) cell c count some(c) each meshlet m (mesh.Star<5>)
        {
            m = m.shaped(mesh.Star<5>(10 + m.nth, 0.4).moved(c.middle));
            raster m

            each fragment ItemInput f
            {
                merge f.colour into frame with blend add;
            }
        }
        """;

    [Test]
    public void AShapedMeshletTakesItsSizesAndLaunchesOverItsGrid()
    {
        StackBuild plan = Compile(Stars).Build!.Shape;
        BuildPass star = plan.Passes.Single();
        Assert.That(star.Mesh, Is.EqualTo((11, 10, (string?)null, (string?)"star_count")));
        Assert.That(star.Draw!.Value.Shade, Is.EqualTo("star_look"));
        Assert.That(star.Blend, Is.EqualTo(Xanadu.Core.Rendering.BlendMode.Add));
        Assert.That(star.Copies, Is.Not.Null);
        Assert.That(plan.Schedule.Single(), Is.TypeOf<BuildDraw>());
    }

    [Test]
    public void AMeshletWithoutRasterIsRefused()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Stars.Replace("    raster m\n", "")));
        Assert.That(problem!.Message, Does.Contain("star hands its meshlet to the rasterizer once: raster m"));
    }

    [Test]
    public void TooManyCornersAreRefused()
    {
        string many = Stars.Replace("(mesh.Star<5>)\n", "(300 corners, 2 triangles)\n");
        Assert.That(() => Compile(many), Throws.InvalidOperationException.With.Message.Contains("1 to 256 corners and triangles"));
    }

    [Test]
    public void TheCellIsKnownInTheFragmentToo()
    {
        string tinted = Stars.Replace("merge f.colour into frame", "merge f.colour * float(c.index % 3) into frame");
        Assert.That(Compile(tinted).Build!.Shape.Passes.Single().Draw!.Value.Shade, Is.EqualTo("star_look"));
    }
}
