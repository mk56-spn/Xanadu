using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Every shipped stack without a graph lowers to a 1-draw copy graph (<see cref="SlangCopies.Lower"/>) that compiles.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SlangCopiesTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [TestCaseSource(typeof(ShippedEffectsTests), nameof(ShippedEffectsTests.Stacks))]
    public void CopiedFormCompiles(string folder)
    {
        string source = ShaderStack.Compose(folder, ShaderStack.Read(folder));
        if (SlangCopies.SourceRefusal(folder, source) is { } early)
            Assert.Ignore(early);

        CompiledShader effect = SlangShaders.CompileEffectBody(folder, source);
        if (SlangCopies.Refusal(effect) is { } why)
            Assert.Ignore(why);

        string lowered = SlangCopies.Lower(folder, effect);
        CompiledShader compiled = SlangShaders.CompileEffectBody($"{folder} (copies)", lowered);

        Assert.That(compiled.Build, Is.Not.Null);
        Assert.That(compiled.Build!.Passes, Has.Length.EqualTo(1));
        Assert.That(compiled.Build.Passes[0].Drawn, Is.Not.Null);
        Assert.That(compiled.Build.Passes[0].Drawn!.Vertex.Spirv.Length, Is.GreaterThan(20));
        Assert.That(compiled.Build.Passes[0].Drawn!.Fragment.Spirv.Length, Is.GreaterThan(20));
    }
}
