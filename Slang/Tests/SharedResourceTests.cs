using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><c>[Shared]</c> lists and images: the frame's, whatever material declares them, writers before readers.</summary>
[TestFixture]
public sealed class SharedResourceTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("shared", ShaderStack.Compose("shared", [new StackFile("graph.xs", source)]));

    /// <summary>Writes the mask over its box and counts into the hits; reads neither back.</summary>
    private const string Writer = """
        import xanadu;

        [Shared] [Clear(0.5)] image float mask;
        [Shared] list uint hits[16];

        system paint each pixel px in mask writes hits
        {
            px.value = length(px.at - float2(64)) / 100;
            if (all(group.pixel == 0))
                InterlockedAdd(hits[0], 1);
        }
        """;

    /// <summary>Shows the mask under its own box, tinted by the hits.</summary>
    private const string Reader = """
        import xanadu;

        [Shared] [Clear(0.5)] image float mask;
        [Shared] list uint hits[16];
        image float4 shown;

        system look each pixel px in shown reads mask, hits
        {
            px.value = float4(mask[uint2(px.screenPixel)], float(hits[0] % 7) / 7, 0, 1);
        }

        present(shown);
        """;

    [Test]
    public void SharedDeclarationsAreTheFrames()
    {
        StackBuild build = Compile(Writer).Build!.Shape;

        Assert.That(build.Images.Single(image => image.Name == "mask").Shared, Is.True);
        Assert.That(build.Buffers.Single(buffer => buffer.Name == "hits").Shared, Is.True);
    }

    [Test]
    public void TheWriterWritesAndTheReaderReads()
    {
        SharedUse writer = Compile(Writer).Build!.Shared;
        SharedUse reader = Compile(Reader).Build!.Shared;

        Assert.That(writer.Writes, Is.EquivalentTo(new[] { "image mask r32f", "list hits uint" }));
        Assert.That(reader.Writes, Is.Empty);
        Assert.That(reader.Reads, Is.EquivalentTo(new[] { "image mask r32f", "list hits uint" }));
    }

    [Test]
    public void AStackWithNothingSharedUsesNothing() =>
        Assert.That(Compile(Reader.Replace("[Shared] ", "").Replace("[Clear(0.5)] image float mask;", "image float mask[64, 64];")).Build!.Shared.Any,
            Is.False);

    [Test]
    public void ASharedImageIsNotTheMaterials()
    {
        CompiledShader compiled = Compile(Writer);
        int mask = compiled.Build!.Shape.Images.ToList().FindIndex(image => image.Name == "mask");

        Assert.That(compiled.Build.MaterialImages[mask], Is.False);
        Assert.That(GraphPlan.Images(compiled).Single(image => image.Name == "mask").Shared, Is.True);
    }

    [Test]
    public void PresentingASharedImageReadsItAtThePixel()
    {
        string presented = Writer.Replace("[Shared] [Clear(0.5)] image float mask;", "[Shared] image float4 tint;\n[Shared] [Clear(0.5)] image float mask;")
            + "\npresent(tint);\n";

        Assert.That(Compile(presented).Build!.Passes.Any(pass => pass.Drawn is { CoversBox: true, Reads.Length: 1 }), Is.True);
    }
}
