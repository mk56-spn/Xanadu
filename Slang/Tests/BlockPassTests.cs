using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Library passes over blocks: several blocks a pass, both call forms, and generic ones taking the stack's type.</summary>
[TestFixture]
public sealed class BlockPassTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static StackBuild Build(string source) =>
        SlangShaders.CompileEffectBody("blocks", ShaderStack.Compose("blocks", [new StackFile("graph.slang", source)])).Build!.Shape;

    private const string Flushed = """
        import xanadu;

        [Size(48)] World w;
        [Size(16, 16)] Field wind;

        void graph()
        {
            w.flush();
            w.flushed();
            wind.spread(1, 0.5);
            field.spread(wind, 1, 0.5);
        }
        """;

    private static (StackBuild Build, List<StackBuild.Run> Runs) Walked(string source)
    {
        StackBuild build = Build(source);
        var runs = new List<StackBuild.Run>();
        build.Walk(_ => null, runs);
        return (build, runs);
    }

    [Test]
    public void APassOnABlockIsCalledOnItOrWithIt()
    {
        (StackBuild build, List<StackBuild.Run> runs) = Walked(Flushed);

        Assert.That(runs.Select(run => build.Passes[run.Pass].Called),
            Is.EqualTo(new[] { "w.flush", "w.flushed", "wind.spread", "wind.spread" }));
        // Both forms lend the same blocks, so they are one pass run twice.
        Assert.That(runs[2].Pass, Is.EqualTo(runs[3].Pass));
        Assert.That(build.Passes[runs[2].Pass].Blocks.Select(block => block.Name), Is.EqualTo(new[] { "wind" }));
    }

    [Test]
    public void OverReadsTheBlockArgumentsSizes()
    {
        (_, List<StackBuild.Run> runs) = Walked(Flushed);

        Assert.That(runs.Select(run => run.Over), Is.EqualTo(new uint[] { 48, 1, 256, 256 }));
    }

    [Test]
    public void ABlockOfTheWrongKindIsRefused()
    {
        string wrong = Flushed.Replace("field.spread(wind,", "world.flush(wind,");
        Assert.That(() => Build(wrong), Throws.Exception.With.Message.Contains("takes a World for w; wind is a Field"));
    }

    [Test]
    public void ABlockWithoutThePassSaysWhatItHas()
    {
        string wrong = Flushed.Replace("w.flushed();", "wind.flushed();");
        Assert.That(() => Build(wrong), Throws.Exception.With.Message.Contains("wind is a Field, which has no pass flushed: field gives it spread"));
    }

    private const string Rebuilt = """
        import xanadu;

        [Size(4)] Meshes pool;

        [Pass(over: 4)]
        void claim(uint o) { pool.place(o, pool.take(1)); }

        [Pass(128, over: 4 * 128)]
        void make(uint i) { pool.grid(Sphere(100), pool.page(i, 1), uint2(8)); }

        [MeshDraw(128, 128, shade: look, copies: pool)]
        MeshPart shown(MeshPart m) { return pool.pulled(m, Placement3(), Camera(900)); }

        float4 look(ItemInput i) { return float4(1); }

        void graph() { pool.rebuild(claim, make); shown(frame); }
        """;

    [Test]
    public void AScheduleRunsTheBlocksPassesAndTheStacksItWasLent()
    {
        (StackBuild build, List<StackBuild.Run> runs) = Walked(Rebuilt);

        Assert.That(runs.Select(run => build.Passes[run.Pass].Called).Take(4),
            Is.EqualTo(new[] { "pool.restart", "claim", "make", "pool.bounds" }));
    }

    [Test]
    public void AScheduleIsCalledByItsModuleToo()
    {
        (StackBuild build, List<StackBuild.Run> runs) = Walked(Rebuilt.Replace("pool.rebuild(claim, make);", "mesh.rebuild(pool, claim, make);"));

        Assert.That(runs.Select(run => build.Passes[run.Pass].Called).Take(4),
            Is.EqualTo(new[] { "pool.restart", "claim", "make", "pool.bounds" }));
    }

    [Test]
    public void APassArgumentIsOneOfTheStacksPasses()
    {
        Assert.That(() => Build(Rebuilt.Replace("pool.rebuild(claim, make);", "pool.rebuild(claim, shown);")),
            Throws.Exception.With.Message.Contains("takes a pass for make; shown isn't a [Pass] of the stack's"));
    }
}
