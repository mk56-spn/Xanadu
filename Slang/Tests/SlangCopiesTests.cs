using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Plain effects lower to a 1-draw copy graph (<see cref="SlangCopies.Lower"/>) that compiles; graph stacks are refused.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SlangCopiesTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void PlainEffectLowersToOneDrawCopyGraphThatCompiles()
    {
        const string source = """
            import xanadu;
            [Default(0.3)] uniform float radius;
            [Colour] uniform colour tint;

            float4 shade(Canvas canvas)
            {
                return tint * Circle(radius * 100.0).filled();
            }
            """;

        string composed = ShaderStack.Compose("plain", [new StackFile("shade.xs", source)]);
        Assert.That(SlangCopies.SourceRefusal("plain", composed), Is.Null);
        CompiledShader effect = SlangShaders.CompileEffectBody("plain", composed);
        Assert.That(SlangCopies.Refusal(effect), Is.Null);

        string lowered = SlangCopies.Lower("plain", effect);
        CompiledShader compiled = SlangShaders.CompileEffectBody("plain (copies)", lowered);

        Assert.That(compiled.Build, Is.Not.Null);
        Assert.That(compiled.Build!.Passes, Has.Length.EqualTo(1));
        Assert.That(compiled.Build.Passes[0].Drawn, Is.Not.Null);
        Assert.That(compiled.Build.Passes[0].Drawn!.Vertex.Spirv.Length, Is.GreaterThan(20));
        Assert.That(compiled.Build.Passes[0].Drawn!.Fragment.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void GraphStackIsRefusedBySourceRefusal()
    {
        const string graph = """
            import xanadu;
            list float values[16];
            system fill each i < 16 out values { values[i] = float(i); }
            float4 shade(Canvas canvas) { return float4(values[0], 0, 0, 1); }
            """;

        string composed = ShaderStack.Compose("graph", [new StackFile("graph.xs", graph)]);
        Assert.That(SlangCopies.SourceRefusal("graph", composed), Is.Not.Null);
    }
}
