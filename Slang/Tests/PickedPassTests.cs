using System.Collections.Generic;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Passes the GPU picks: a <c>Commands</c> block a pass writes, run by <c>next.run(a, b)</c> in graph().</summary>
[TestFixture]
public sealed class PickedPassTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("picked", ShaderStack.Compose("picked", [new StackFile("graph.slang", source)]));

    private static string Graph(string run, string cool = "void cool(uint i)") => $$"""
        import xanadu;

        [Size(64)] List<float> bars;
        [Size(2)] Commands next;

        [Pass(1, groups: 1)]
        void pick(uint i) { next.set(0, 1, uint3(2, 1, 1)); next.use(1); }

        [Pass(32, groups: 2)]
        {{cool}} { bars[i] = 0.25; }

        [Pass(32, groups: 2)]
        void warm(uint i) { bars[i] = 0.75; }

        void graph()
        {
            pick();
            {{run}}
        }
        """;

    [Test]
    public void ARunIsOneRunOverItsCommandsAndPasses()
    {
        StackBuild build = Compile(Graph("next.run(cool, warm);")).Build!.Shape;
        var runs = new List<StackBuild.Run>();
        build.Walk(_ => null, runs);

        Assert.That(runs, Has.Count.EqualTo(2));
        StackBuild.Run picked = runs[1];
        Assert.That(picked.Picked, Is.True);
        Assert.That(build.Buffers[picked.Commands].Name, Is.EqualTo("next_words"));
        Assert.That(build.Buffers[picked.Commands].Count, Is.EqualTo(BuildPicked.Header + 2 * BuildPicked.Stride));
        Assert.That(picked.PickedCount, Is.EqualTo(2));
        Assert.That(build.Passes[picked.PickedPass(0)].Name, Is.EqualTo("cool"));
        Assert.That(build.Passes[picked.PickedPass(1)].Name, Is.EqualTo("warm"));
        Assert.That(build.PickedSets, Has.Count.EqualTo(1));
    }

    [Test]
    public void APassTakingArgumentsCantBePicked()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Graph("next.run(cool, warm);", "void cool(uint i, uint k)")));
        Assert.That(problem!.Message, Does.Contain("takes arguments"));
    }

    [Test]
    public void OnlyTheStacksOwnPassesArePicked()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Graph("next.run(cool, nothing);")));
        Assert.That(problem!.Message, Does.Contain("nothing isn't one"));
    }
}
