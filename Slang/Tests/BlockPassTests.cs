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

    private const string Pooled = """
        import xanadu;

        struct Spark : IPooled, IMoving
        {
            float2 position;
            float2 velocity;
            float age;
            float pad;

            static Spark born(inout Birth b)
            {
                Spark s = {};
                s.velocity = float2(b.random(1), b.random(2)) * 100;
                return s;
            }

            [mutating] bool lived()
            {
                age += dt;
                position += velocity * dt;
                return age < 1;
            }
        };

        [Size(48)] Pool<Spark> sparks;
        [Size(16, 16)] Field wind;

        void graph()
        {
            sparks.begin(30);
            sparks.bear();
            sparks.retire();
            sparks.blow(wind, 640, 360, 2);
            particles.blow(sparks, wind, 640, 360, 3);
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
        (StackBuild build, List<StackBuild.Run> runs) = Walked(Pooled);

        Assert.That(runs.Select(run => build.Passes[run.Pass].Called),
            Is.EqualTo(new[] { "sparks.begin", "sparks.bear", "sparks.retire", "sparks.blow", "sparks.blow" }));
        // Both forms lend the same blocks, so they are one pass run twice.
        Assert.That(runs[3].Pass, Is.EqualTo(runs[4].Pass));
        Assert.That(build.Passes[runs[3].Pass].Blocks.Select(block => block.Name), Is.EqualTo(new[] { "sparks", "wind" }));
    }

    [Test]
    public void OverReadsTheBlockArgumentsSizes()
    {
        (_, List<StackBuild.Run> runs) = Walked(Pooled);

        Assert.That(runs.Select(run => run.Over), Is.EqualTo(new uint[] { 1, 48, 48, 48, 48 }));
    }

    [Test]
    public void ABlockOfTheWrongKindIsRefused()
    {
        string wrong = Pooled.Replace("particles.blow(sparks, wind,", "particles.blow(wind, sparks,");
        Assert.That(() => Build(wrong), Throws.Exception.With.Message.Contains("takes a Pool for pool; wind is a Field"));
    }

    [Test]
    public void ABlockWithoutThePassSaysWhatItHas()
    {
        string wrong = Pooled.Replace("sparks.retire();", "wind.retire();");
        Assert.That(() => Build(wrong), Throws.Exception.With.Message.Contains("wind is a Field, which has no pass retire: field gives it spread"));
    }
}
