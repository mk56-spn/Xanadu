using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><c>[View]</c> images: the canvas drawn again by the host from a subtree the material names, read only.</summary>
[TestFixture]
public sealed class ViewImageTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("view", ShaderStack.Compose("view", [new StackFile("graph.xs", source)]));

    /// <summary>Shows the view under its own box.</summary>
    private const string Reader = """
        import xanadu;

        [View] image float4 mirrored;
        image float4 shown;

        system look each pixel px in shown reads mirrored
        {
            px.value = mirrored[uint2(px.screenPixel)];
        }

        present(shown);
        """;

    [Test]
    public void AViewIsTheCanvasFormatAndTheScreens()
    {
        CompiledShader compiled = Compile(Reader);
        BuildImage view = compiled.Build!.Shape.Images.Single(image => image.Name == "mirrored");

        Assert.That(view.View, Is.True);
        Assert.That(view.Shared, Is.False);
        Assert.That(view.Format, Is.EqualTo("rgba8"));
        Assert.That(GraphPlan.Images(compiled).Single(image => image.Name == "mirrored").View, Is.True);
        Assert.That(compiled.Build.Shared.Any, Is.False);
    }

    [TestCase("[View] image float mirrored;")]
    [TestCase("[View] [Scale(0.5)] image float4 mirrored;")]
    [TestCase("[View] [Kept] image float4 mirrored;")]
    [TestCase("[View] [Shared] image float4 mirrored;")]
    public void AViewTakesNothingElse(string declaration) =>
        Assert.That(() => Compile(Reader.Replace("[View] image float4 mirrored;", declaration)), Throws.Exception);

    [Test]
    public void ASystemCantWriteAView() =>
        Assert.That(() => Compile(Reader.Replace("reads mirrored", "writes mirrored")), Throws.Exception);

    [Test]
    public void PresentingAViewReadsItAtThePixel() =>
        Assert.That(Compile(Reader.Replace("present(shown);", "present(mirrored);"))
            .Build!.Passes.Any(pass => pass.Drawn is { CoversBox: true, Reads.Length: 1 }), Is.True);
}
