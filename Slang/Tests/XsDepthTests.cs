using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>A <c>[Depth]</c> image: the depth the draws that name it test against, kept by the one that writes it.</summary>
[TestFixture]
public sealed class XsDepthTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static StackBuild Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)])).Build!.Shape;

    /// <summary>The glints merge into an image of their own: only the depth orders them after the walls.</summary>
    private const string Walls = """
        import xanadu;

        image float4 colour;
        image float4 sparkle;
        [Depth] image float near;

        system walls once out colour, near
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                merge float4(f.uv, 0, 1) into colour;
            }
        }

        system glints once in near out sparkle
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                merge float4(1, 1, 1, 0.5) into sparkle with blend add;
            }
        }

        present(colour);
        """;

    private static BuildDraw Drawn(StackBuild plan, string name) =>
        plan.Schedule.OfType<BuildDraw>().Single(step => plan.Passes[step.Pass].Name == name);

    [Test]
    public void ADepthImageIsAHardwareDepthStartingFar()
    {
        BuildImage near = Compile(Walls).Images.Single(image => image.Name == "near");
        Assert.That((near.Format, near.Depth, near.Clear), Is.EqualTo(("d32f", true, 1f)));
    }

    [Test]
    public void EveryDrawNamingItDrawsAgainstIt()
    {
        StackBuild plan = Compile(Walls);
        int near = plan.Images.ToList().FindIndex(image => image.Name == "near");
        Assert.That((Drawn(plan, "walls").Depth, Drawn(plan, "glints").Depth), Is.EqualTo((near, near)));
        Assert.That(Drawn(plan, "walls").Targets.Select(image => plan.Images[image].Name), Is.EqualTo(new[] { "colour" }));
    }

    [Test]
    public void TheWriterDrawsBeforeTheReaders()
    {
        StackBuild plan = Compile(Walls);
        Assert.That(Drawn(plan, "walls").Index, Is.LessThan(Drawn(plan, "glints").Index));
    }

    [Test]
    public void ABlendedDrawOnlyReadsIt() =>
        Assert.That(() => Compile(Walls.Replace("system glints once in near out sparkle", "system glints after walls once out sparkle, near")),
            Throws.InvalidOperationException.With.Message.Contains("say in near"));

    [Test]
    public void ADrawWithoutABlendWritesIt() =>
        Assert.That(() => Compile(Walls.Replace("system walls once out colour, near", "system walls once in near out colour")),
            Throws.InvalidOperationException.With.Message.Contains("say out near"));

    [Test]
    public void ADepthHoldsOneFloat() =>
        Assert.That(() => Compile(Walls.Replace("[Depth] image float near;", "[Depth] image float4 near;")),
            Throws.InvalidOperationException.With.Message.Contains("one float"));
}
