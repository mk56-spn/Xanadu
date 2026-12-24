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

        void Frame() { Cool(); }
        void Cool(ref Heat heat)
        {
            for (uint i = 0; i < 8; i++)
                heat.h = halve(heat.h + float(i));
        }
        """;

    [Test]
    public void AGuardedPlanHasItsLoopsAndTheHitsOutbox()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("heat.xs", Src)], watch: true);
        Assert.That(plan.LoopSites, Is.EqualTo(new[] { new SpineSite("heat.xs", 3), new SpineSite("heat.xs", 8) }));
        Assert.That(plan.Outboxes.Single(o => o.Name == SpineLoopHits.Outbox).Capacity, Is.EqualTo(2));
    }

    [Test]
    public void APlainPlanHasNeither()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("heat.xs", Src)]);
        Assert.That(plan.LoopSites, Is.Empty);
        Assert.That(plan.Outboxes.Any(o => o.Name == SpineLoopHits.Outbox), Is.False);
    }
}
