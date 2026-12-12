using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Slang.Tests;

/// <summary>A guarded build (the IDE's) compiles with its loops guarded, the hits outbox a word a loop.</summary>
[TestFixture]
public sealed class SpineLoopGuardTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Src = """
        component Heat { float h; }

        float halve(float x) { while (x > 1.0) x *= 0.5; return x; }

        system cool
            each entity e (inout Heat heat)
        {
            for (uint i = 0u; i < 8u; i++)
                heat.h = halve(heat.h + float(i));
        }
        """;

    [Test]
    public void AGuardedPlanHasItsLoopsAndTheHitsOutbox()
    {
        SpinePlan plan = SpineBackend.Compile([("heat.xs", Src)], guardLoops: true);
        Assert.That(plan.LoopSites, Is.EqualTo(new[] { new SpineLoopSite("heat.xs", 3), new SpineLoopSite("heat.xs", 8) }));
        Assert.That(plan.Outboxes.Single(o => o.Name == SpineLoopHits.Outbox).Capacity, Is.EqualTo(2));
    }

    [Test]
    public void APlainPlanHasNeither()
    {
        SpinePlan plan = SpineBackend.Compile([("heat.xs", Src)]);
        Assert.That(plan.LoopSites, Is.Empty);
        Assert.That(plan.Outboxes.Any(o => o.Name == SpineLoopHits.Outbox), Is.False);
    }
}
