using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Library passes over blocks, used at the top level (<c>wind.spread(1, 0.5);</c>): what they run over, and what a wrong one says.</summary>
[TestFixture]
public sealed class BlockPassTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static StackBuild Build(string source) =>
        SlangShaders.CompileEffectBody("blocks", ShaderStack.Compose("blocks", [new StackFile("graph.xs", source)])).Build!.Shape;

    private const string Flushed = """
        import xanadu;

        block World w[48];
        block Field wind[16, 16];

        w.flush();
        wind.spread(1, 0.5);
        """;

    private static (StackBuild Build, List<StackBuild.Run> Runs) Walked(string source)
    {
        StackBuild build = Build(source);
        var runs = new List<StackBuild.Run>();
        build.Walk(_ => null, runs);
        return (build, runs);
    }

    [Test]
    public void APassOnABlockIsLentIt()
    {
        (StackBuild build, List<StackBuild.Run> runs) = Walked(Flushed);

        Assert.That(runs.Select(run => build.Passes[run.Pass].Called), Is.EquivalentTo(new[] { "w.flush", "wind.spread" }));
        StackBuild.Run spread = runs.Single(run => build.Passes[run.Pass].Called == "wind.spread");
        Assert.That(build.Passes[spread.Pass].Blocks.Select(block => block.Name), Is.EqualTo(new[] { "wind" }));
    }

    [Test]
    public void OverReadsTheBlocksSizes()
    {
        (StackBuild build, List<StackBuild.Run> runs) = Walked(Flushed);

        Assert.That(runs.ToDictionary(run => build.Passes[run.Pass].Called, run => run.Over),
            Is.EquivalentTo(new Dictionary<string, uint> { ["w.flush"] = 48, ["wind.spread"] = 256 }));
    }

    [Test]
    public void ABlockWithoutThePassListsItsPasses()
    {
        string wrong = Flushed.Replace("w.flush();", "wind.flushed();").Replace("wind.spread(1, 0.5);", "");
        Assert.That(() => Build(wrong), Throws.Exception.With.Message.Contains("wind is a Field, which has no pass flushed: field gives it spread"));
    }
}
